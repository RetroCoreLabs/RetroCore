//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Input;
using RetroCore.Chips.MOS.CIA.MOS6526;
using RetroCore.Machines.Amiga.Input;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.Amiga
{
    // Keyboard, mouse and joysticks: who is wired to which chip. A mouse and a joystick can be in port 1
    // together here; each pulls the same pins low.
    public abstract partial class AmigaMachineBase : IInputMachine, IKeyCodeMachine, IPointerInputMachine
    {
        private readonly AmigaKeyboard _keyboard = new AmigaKeyboard();
        private readonly AmigaMouse _mouse = new AmigaMouse();
        private AmigaTypist _typist = null!;
        private ControllerPort _port1 = null!;
        private ControllerPort _port2 = null!;
        private bool _leftMouseButton;
        private bool _rightMouseButton;
        private bool _middleMouseButton;

        /// <summary>
        /// True while the light in the Caps Lock key is on.
        /// </summary>
        public bool CapsLockLight => _keyboard.CapsLockLight;

        internal AmigaKeyboard Keyboard => _keyboard;

        // ── Keyboard ────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public void KeyDown(HostKey key)
        {
            if (AmigaKeyMap.TryGetCode(key, out byte code)) _typist.Press(code);
        }

        /// <inheritdoc/>
        public void KeyUp(HostKey key)
        {
            if (AmigaKeyMap.TryGetCode(key, out byte code)) _typist.Release(code);
        }

        /// <summary>
        /// Types one character: the key that carries it on the USA keyboard, with Shift when needed.
        /// </summary>
        /// <param name="c">
        /// The character. One that is not on the keyboard is left out.
        /// </param>
        public void TextInput(char c) => _typist.Type(c);

        /// <summary>
        /// Presses the key with this Amiga key code and lets it go again after one picture.
        /// </summary>
        /// <param name="code">
        /// The key code, <c>$00</c> to <c>$77</c>, without the up bit.
        /// </param>
        public void SendKeyCode(byte code) => _typist.Tap(code);

        /// <summary>
        /// Presses the key with this Amiga key code and holds it.
        /// </summary>
        /// <param name="code">
        /// The key code, <c>$00</c> to <c>$77</c>, without the up bit.
        /// </param>
        public void PressKey(byte code) => _typist.Press(code);

        /// <summary>
        /// Lets go of the key with this Amiga key code.
        /// </summary>
        /// <param name="code">
        /// The key code, <c>$00</c> to <c>$77</c>, without the up bit.
        /// </param>
        public void ReleaseKey(byte code) => _typist.Release(code);

        // ── Mouse ───────────────────────────────────────────────────────────

        /// <summary>
        /// Moves the mouse in port 1.
        /// </summary>
        /// <param name="deltaX">
        /// Counts to the right.
        /// </param>
        /// <param name="deltaY">
        /// Counts down.
        /// </param>
        /// <param name="button1">
        /// True while the left button is held.
        /// </param>
        /// <param name="button2">
        /// True while the right button is held.
        /// </param>
        public void MovePointer(int deltaX, int deltaY, bool button1, bool button2)
            => MoveThreeButtonPointer(deltaX, deltaY, button1, button2, false);

        /// <summary>
        /// Moves the mouse in port 1. The usual Amiga mouse has no middle button, but the port has a pin for it.
        /// </summary>
        /// <param name="deltaX">
        /// Counts to the right.
        /// </param>
        /// <param name="deltaY">
        /// Counts down.
        /// </param>
        /// <param name="button1">
        /// True while the left button is held.
        /// </param>
        /// <param name="button2">
        /// True while the right button is held.
        /// </param>
        /// <param name="button3">
        /// True while the middle button is held.
        /// </param>
        public void MoveThreeButtonPointer(int deltaX, int deltaY, bool button1, bool button2, bool button3)
        {
            _mouse.Move(deltaX, deltaY);
            _leftMouseButton = button1;
            _rightMouseButton = button2;
            _middleMouseButton = button3;
            DriveButtons();
        }

        // ── Wires ───────────────────────────────────────────────────────────

        private void ConnectInput()
        {
            _typist = new AmigaTypist(_keyboard);
            // KCLK is on the CNT pin of CIA-A, KDAT on SP (Hardware Reference Manual, chapter 8).
            _keyboard.OnClockLine += _board.CiaA.SetCntInput;
            _keyboard.OnDataLine += _board.CiaA.SetSpInput;
            _keyboard.OnResetKeys += HoldInReset;
            // A serial port that is an output and sends nothing pulls SP low: that is the handshake.
            _board.CiaA.OnSerialDirectionChanged += _keyboard.ComputerPullsData;

            // Joysticks belong in port 2, so that port gets the first pad.
            _port1 = AddControllerPort(ControllerPortInfo.SwitchPort(CommodoreControlPorts.Port1Id, "Control port 1 (mouse)", 3, padIndex: 1), DriveControlPorts);
            _port2 = AddControllerPort(ControllerPortInfo.SwitchPort(CommodoreControlPorts.Port2Id, "Control port 2", 3, padIndex: 0), DriveControlPorts);
            _mouse.OnPinsChanged += pins => DriveDirections();
        }

        private void RegisterInputClocks()
        {
            RegisterDeviceByFrequency(_keyboard, AmigaKeyboard.StepHz, "Keyboard");
            RegisterDeviceByFrequency(_typist, AmigaTypist.StepHz, "Typed keys");
            RegisterDeviceByFrequency(_mouse, AmigaMouse.StepHz, "Mouse");
        }

        // The RESET line of the board. The keyboard has its own processor, which is not on that line; it
        // finds out by the missing handshake. CIA-A lets go of KDAT, and sees the wires as they are.
        private void ResetInput()
        {
            _keyboard.ComputerPullsData(false);
            _keyboard.ShowLines();
            DriveButtons();
        }

        private void PowerOnInput()
        {
            _typist.Clear();
            _keyboard.Reset();
        }

        // The keyboard reset pulls the processor's HLT line together with RESET, for as long as the keys
        // are held (Hardware Reference Manual, appendix K, "System Control Signals", and appendix H,
        // DRESB). Time goes on meanwhile.
        private void HoldInReset(bool held)
        {
            if (!held)
            {
                Reset();
                AskForTheCardOn();
                return;
            }
            _resetHeldAt = DeviceScheduler!.CurrentTick;
            _typist.Clear();
            ResetChips();
            _cpu.PendingInterruptLevel = 0;
            _cpu.State.HaltedFlag = 1;
        }

        private void DriveControlPorts(ControllerPort port)
        {
            DriveDirections();
            DriveButtons();
        }

        private void DriveDirections()
        {
            _board.Denise.SetPortPins(0, _mouse.Pins & OpenSwitches(_port1));
            _board.Denise.SetPortPins(1, OpenSwitches(_port2));
        }

        // Pins 1 to 4 are up, down, left and right; a closed switch joins its pin to ground.
        private static int OpenSwitches(ControllerPort port) => 0xF & ~port.State.ToSwitchBits(1, 2, 4, 8, 0);

        // Pin 6 is the first button, on CIA-A port A: bit 6 for port 1, bit 7 for port 2. Pin 9 is the
        // second button and pin 5 the third, both on Paula.
        private void DriveButtons()
        {
            int low = 0;
            if (_leftMouseButton || _port1.State.IsFireDown(1)) low |= 0x40;
            if (_port2.State.IsFireDown(1)) low |= 0x80;
            _board.CiaA.SetPortAInputMask((byte)~low);
            _board.Paula.SetButtonPins(0, _middleMouseButton || _port1.State.IsFireDown(3), _rightMouseButton || _port1.State.IsFireDown(2));
            _board.Paula.SetButtonPins(1, _port2.State.IsFireDown(3), _port2.State.IsFireDown(2));
        }

        // Bits 7 and 6 of CIA-A port A with no button pressed. A pressed one pulls its pin low even when
        // the program has made it an output, so the buttons go in through the chip's pull-down mask.
        private static byte FireButtonLines() => 0xC0;

        // True when the option was for this part and the machine must start again.
        private bool TakeInputOption(string option) => false;
    }
}
