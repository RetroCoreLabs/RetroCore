//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;
using RetroCore.Chips.Base;
using RetroCore.Common;

namespace RetroCore.Machines.TdvFamily
{
    /// <summary>
    /// Raised for every key code the keyboard sends up its serial line to the terminal.
    /// </summary>
    /// <param name="value">
    /// The key code byte.
    /// </param>
    public delegate void TdvKeyboardTransmit(byte value);

    /// <summary>
    /// The keyboard's sounder is asked for the bell.
    /// </summary>
    public delegate void TdvKeyboardBell();

    /// <summary>
    /// The keyboard clicks under a key.
    /// </summary>
    public delegate void TdvKeyboardClick();

    /// <summary>
    /// The terminal switches key clicking on or off.
    /// </summary>
    /// <param name="on">
    /// True to click under every key from now on.
    /// </param>
    public delegate void TdvKeyboardClickEnabled(bool on);

    /// <summary>
    /// What every TDV 2200 family keyboard does the same way: its serial line to the terminal, one
    /// byte per character time, the terminal's commands (LEDs, click, bell, self tests, layout ID)
    /// and the modifier keys. Each keyboard model adds its own key table.
    /// </summary>
    /// <remarks>
    /// <para><b>The command set</b></para>
    /// Both keyboard ROMs (961299 on the 4076, 965313 on the 4580) decode the terminal's bytes the
    /// same way: 01-08 LED on, 09-10 LED off, 11-18 LED in the RAM bitmap only, 20-2F operations 1
    /// to 16 ("Keyboards Technical Info.txt" in the Tandberg ROM archive, and the jump table at
    /// DoKeyboardAction in the 965313 listing). Operation 16 sends six bytes: the keyboard ROM's
    /// bytes at 680-682 and 780-782 (965313 listing, routine L03C3), which hold the layout number
    /// in ASCII: "129903" on the 4076 and "531300" on the 4580 (read in both dumps).
    /// </remarks>
    public abstract class TdvKeyboardBase : ChipBase
    {
        /// <summary>
        /// Bit rate of the keyboard's serial line to the terminal.
        /// </summary>
        /// <remarks>
        /// Both terminals' firmware set the keyboard MC6850 (port 10h) to control value 92h: divide by
        /// 64, 8 data bits, 2 stop bits (2215 U31 at 0834, 9 S U93 at 0936, bytes 3E 92 D3 10). On the
        /// 153.6 kHz receive clock of the 1980 drawings that is 2400 baud. The keyboard ROMs agree: the
        /// 8048 sends one bit per timer tick (965313 TimerInt, timer reload FB; the 4076 ROM does the
        /// same) and a 5.76 MHz crystal (1980 keyboard drawing) gives 2400 ticks a second. The
        /// direction to the keyboard runs at 600 baud (38.4 kHz clock, four ticks per bit in the
        /// keyboard ROM), which is not paced here. The 153.6 kHz clock and the crystal are read from
        /// the 1980 drawings of the 2215-era boards, not from a 9 S board.
        /// </remarks>
        public const double LineBaud = 2400.0;

        /// <summary>
        /// Bytes per second on the line: one start bit, eight data bits and one stop bit per byte.
        /// </summary>
        /// <remarks>
        /// The keyboard loads ten bits per byte (965313 asm line 520, r5 = 0Ah: start, eight data,
        /// stop) and sends one bit per tick.
        /// </remarks>
        public const double BytesPerSecond = LineBaud / 10.0;

        /// <summary>
        /// Size of the transmit queue; the longest burst is the six-character layout ID reply.
        /// </summary>
        public const int TransmitQueueSize = 64;

        private readonly byte[] _txQueue = new byte[TransmitQueueSize];
        private int _txHead;
        private int _txTail;
        private int _txCount;
        private bool _lineBusy;

        // The eight lamps the terminal switches with keyboard commands, bit n = lamp n, as the
        // 965313 ROM keeps them in its RAM 0F (lit) and 0E (blinking).
        private byte _lampsOn;
        private byte _lampsBlink;

        // True while the keyboard clicks under each key. Set by the terminal's operations 2 and 3.
        private bool _clicking;
        private bool _leftShift;
        private bool _rightShift;
        private bool _leftCtrl;
        private bool _rightCtrl;
        private bool _leftAlt;
        private bool _rightAlt;

        /// <summary>
        /// Raised for every byte the keyboard sends to the terminal.
        /// </summary>
        public event TdvKeyboardTransmit? OnTransmit;

        /// <summary>
        /// Raised when the terminal asks for the bell (keyboard operation 5).
        /// </summary>
        public event TdvKeyboardBell? OnBell;

        /// <summary>
        /// Raised for each key the keyboard sends while clicking is switched on.
        /// </summary>
        public event TdvKeyboardClick? OnClick;

        /// <summary>
        /// Raised when the terminal switches clicking (keyboard operations 2 and 3).
        /// </summary>
        public event TdvKeyboardClickEnabled? OnClickEnabled;

        /// <summary>
        /// Bytes waiting in the transmit queue behind the byte on the line.
        /// </summary>
        public int PendingTransmitCount => _txCount;

        /// <summary>
        /// The six ASCII digits the keyboard sends for operation 16.
        /// </summary>
        protected abstract string LayoutId { get; }

        /// <summary>
        /// True while either Shift key is down.
        /// </summary>
        protected bool IsShiftDown => _leftShift || _rightShift;

        /// <summary>
        /// True while either Ctrl key is down.
        /// </summary>
        protected bool IsCtrlDown => _leftCtrl || _rightCtrl;

        /// <summary>
        /// True while either Alt key is down.
        /// </summary>
        protected bool IsAltDown => _leftAlt || _rightAlt;

        /// <summary>
        /// A host key went down.
        /// </summary>
        /// <param name="key">
        /// The host key.
        /// </param>
        public void KeyDown(HostKey key)
        {
            if (UpdateModifier(key, true))
            {
                OnModifierDown(key);
                return;
            }
            OnKeyDown(key);
        }

        /// <summary>
        /// A host key went up. Only the modifiers care.
        /// </summary>
        /// <param name="key">
        /// The host key.
        /// </param>
        public void KeyUp(HostKey key)
        {
            if (UpdateModifier(key, false))
            {
                return;
            }
            OnKeyUp(key);
        }

        /// <summary>
        /// A layout-correct character from the host (live text input or a paste).
        /// </summary>
        /// <param name="c">
        /// The character.
        /// </param>
        public abstract void TextInput(char c);

        /// <summary>
        /// Gets the lamps lit steady, bit n = lamp n (keyboard commands 01-08 on, 09-10 off).
        /// </summary>
        /// <value>
        /// The lamp bits.
        /// </value>
        public byte LampsOn => _lampsOn;

        /// <summary>
        /// Gets the lamps set to blink, bit n = lamp n (keyboard commands 11-18).
        /// </summary>
        /// <value>
        /// The blink bits.
        /// </value>
        public byte LampsBlinking => _lampsBlink;

        /// <summary>
        /// Sends one key code up the line exactly as pressing the key that carries it would,
        /// clicking under it when clicking is on.
        /// </summary>
        /// <param name="code">
        /// The key code from the layout table.
        /// </param>
        public void SendKeyCode(byte code)
        {
            TransmitKey(code);
        }

        /// <summary>
        /// A command byte from the terminal (the keyboard ACIA transmit side): LED control, click,
        /// self tests and the layout ID query.
        /// </summary>
        /// <param name="value">
        /// The command byte.
        /// </param>
        public void ProcessCommand(byte value)
        {
            byte group = (byte)(value >> 4);
            byte detail = (byte)(value & 0x0F);
            switch (group)
            {
                case 0x00:
                    // 965313 listing 0287-02BC: the ROM does DEC A, then JB3. Commands 01-08
                    // light lamp n-1 steady (set in RAM 0F, cleared from the blink byte 0E);
                    // 09-10 put lamp n-9 out (cleared in both).
                    if (value > 0)
                    {
                        int lamp = (value - 1) & 0x07;
                        byte bit = (byte)(1 << lamp);
                        if (((value - 1) & 0x08) == 0)
                        {
                            _lampsOn |= bit;
                        }
                        else
                        {
                            _lampsOn &= (byte)~bit;
                        }
                        _lampsBlink &= (byte)~bit;
                    }
                    break;
                case 0x01:
                    // 965313 listing L02BD: commands 11-18 set lamp n-11 in the blink byte (RAM
                    // 0E), which the timer loop at 0210-022F ORs into the lamps and masks out of
                    // them in turn; 19-20 do nothing.
                    if (detail >= 1 && detail <= 8)
                    {
                        _lampsBlink |= (byte)(1 << (detail - 1));
                    }
                    break;
                case 0x02:
                    ExecuteOperation((byte)(detail + 1));
                    break;
                default:
                    Logger.Log($"[TDV keyboard] unknown command 0x{value:X2}", Logger.LogLevel.Device);
                    break;
            }
        }

        /// <summary>
        /// One character time on the serial line: the byte on the line is done, and the next queued
        /// byte, if any, goes out. The scheduler calls this at <see cref="BytesPerSecond"/>.
        /// </summary>
        /// <remarks>
        /// The terminal's keyboard ACIA holds one received byte. Handing it a burst in one go, as the
        /// six-character layout ID reply is, loses every byte after the first as an overrun, and the
        /// firmware then waits forever in its setup screen for characters that never arrive. A real
        /// keyboard cannot do that: its UART shifts one byte per character time, which is what this
        /// tick models.
        /// </remarks>
        public override void Tick()
        {
            if (_txCount == 0)
            {
                _lineBusy = false;
                return;
            }
            byte value = _txQueue[_txHead];
            _txHead = (_txHead + 1) & (TransmitQueueSize - 1);
            _txCount--;
            _lineBusy = true;
            OnTransmit?.Invoke(value);
        }

        /// <summary>
        /// Releases every modifier and empties the transmit queue.
        /// </summary>
        public override void Reset()
        {
            // The ROM's power-on path writes FF to the lamp port (965313 listing 1223): all out.
            _lampsOn = 0;
            _lampsBlink = 0;
            _leftShift = false;
            _rightShift = false;
            _leftCtrl = false;
            _rightCtrl = false;
            _leftAlt = false;
            _rightAlt = false;
            _txHead = 0;
            _txTail = 0;
            _txCount = 0;
            _lineBusy = false;
        }

        /// <summary>
        /// A host key that is not a modifier went down; the model sends what its table says.
        /// </summary>
        /// <param name="key">
        /// The host key.
        /// </param>
        protected abstract void OnKeyDown(HostKey key);

        /// <summary>
        /// A modifier key (Shift, Ctrl or Alt) went down. Nothing happens by default; a keyboard
        /// whose ROM reacts to the press itself (the 4580's Shift releasing LOCK) overrides it.
        /// </summary>
        /// <param name="key">
        /// The modifier host key.
        /// </param>
        protected virtual void OnModifierDown(HostKey key)
        {
        }

        /// <summary>
        /// A host key that is not a modifier went up. Nothing happens by default; a keyboard that
        /// repeats a held key (the 4580) overrides it to stop the repeat.
        /// </summary>
        /// <param name="key">
        /// The host key.
        /// </param>
        protected virtual void OnKeyUp(HostKey key)
        {
        }

        /// <summary>
        /// The terminal switched key repeat on or off (keyboard operations 9 and 10). Nothing happens
        /// by default; a keyboard that models its own repeat overrides it.
        /// </summary>
        /// <param name="enabled">
        /// True for operation 9 (repeat on), false for operation 10 (repeat off).
        /// </param>
        protected virtual void OnKeyRepeatCommand(bool enabled)
        {
        }

        /// <summary>
        /// Sends a key's code. The keyboard clicks under the key first when clicking is on; the
        /// replies it makes to the terminal's own commands go through <see cref="Transmit"/> and
        /// never click.
        /// </summary>
        /// <param name="value">
        /// The key code.
        /// </param>
        protected void TransmitKey(byte value)
        {
            if (_clicking)
            {
                OnClick?.Invoke();
            }
            Transmit(value);
        }

        /// <summary>
        /// Puts a byte on the serial line: at once when the line is idle, else queued behind the
        /// byte in flight so that a burst leaves one byte per character time (see <see cref="Tick"/>).
        /// </summary>
        /// <param name="value">
        /// The byte for the terminal.
        /// </param>
        protected void Transmit(byte value)
        {
            if (!_lineBusy && _txCount == 0)
            {
                _lineBusy = true;
                OnTransmit?.Invoke(value);
                return;
            }
            if (_txCount >= TransmitQueueSize)
            {
                Logger.Log($"[TDV keyboard] transmit queue full, dropped 0x{value:X2}", Logger.LogLevel.Device);
                return;
            }
            _txQueue[_txTail] = value;
            _txTail = (_txTail + 1) & (TransmitQueueSize - 1);
            _txCount++;
        }

        private bool UpdateModifier(HostKey key, bool down)
        {
            switch (key)
            {
                case HostKey.LeftShift:
                    _leftShift = down;
                    return true;
                case HostKey.RightShift:
                    _rightShift = down;
                    return true;
                case HostKey.LeftCtrl:
                    _leftCtrl = down;
                    return true;
                case HostKey.RightCtrl:
                    _rightCtrl = down;
                    return true;
                case HostKey.LeftAlt:
                    _leftAlt = down;
                    return true;
                case HostKey.RightAlt:
                    _rightAlt = down;
                    return true;
                default:
                    return false;
            }
        }

        private void ExecuteOperation(byte operation)
        {
            switch (operation)
            {
                case 8:
                    // Keyboard expansion busy state.
                    Transmit(0xEF);
                    break;
                case 11:
                    // Read locks: DC = AL1 on, AL2 on; DD = AL1 off, AL2 on; DE = AL1 on, AL2 off; DF = both off.
                    Transmit(0xDC);
                    break;
                case 14:
                    // ROM check: AA = ok.
                    Transmit(0xAA);
                    break;
                case 15:
                    // RAM check: AA = ok, EE = fail.
                    Transmit(0xAA);
                    break;
                case 16:
                    // Selected layout ID, six characters.
                    string id = LayoutId;
                    for (int i = 0; i < id.Length; i++)
                    {
                        Transmit((byte)id[i]);
                    }
                    break;
                case 2:
                    // Click on. The keyboard clicks by itself under every key from now on; the
                    // terminal is not told again.
                    _clicking = true;
                    OnClickEnabled?.Invoke(true);
                    break;
                case 3:
                    // Click off.
                    _clicking = false;
                    OnClickEnabled?.Invoke(false);
                    break;
                case 5:
                    // The bell, which is what the terminal asks for when the host sends BEL.
                    OnBell?.Invoke();
                    break;
                case 6:
                    // Command 25, 965313 TurnOffAllLEDs: every lamp out, none blinking.
                    _lampsOn = 0;
                    _lampsBlink = 0;
                    break;
                case 7:
                    // Command 26, 965313 TurnOffHalfTheLEDs: lamps 0-3 out and not blinking.
                    _lampsOn &= 0xF0;
                    _lampsBlink &= 0xF0;
                    break;
                case 9:
                    // Key repeat on (965313 EnableKeyRepeat).
                    OnKeyRepeatCommand(true);
                    break;
                case 10:
                    // Key repeat off (965313 DisableKeyRepeat).
                    OnKeyRepeatCommand(false);
                    break;
                default:
                    // 1 nothing, 4 caps on, 6/7 LEDs off, 12/13 READY to expansion.
                    Logger.Log($"[TDV keyboard] operation {operation}", Logger.LogLevel.Device);
                    break;
            }
        }
    }
}
