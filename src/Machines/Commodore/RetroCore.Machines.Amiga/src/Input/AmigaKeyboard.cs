//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;
using RetroCore.Chips.MOS.CIA.MOS6526;

namespace RetroCore.Machines.Amiga.Input
{
    // The processor in the Amiga 500's keyboard, seen from its two wires: KCLK and KDAT, both high at
    // rest. It sends one byte for each key that goes down or up and waits for the computer to pull KDAT
    // low after each. Source of all of it, unless a line says otherwise: Amiga Hardware Reference
    // Manual, appendix G.
    //
    // All times come from the program in the keyboard's own processor: the ROM of the 6570-036 (Commodore
    // 328191-02), read out by Jim Brain (cbm-hackers mailing list, 18 August 2014; CRC-32 4A3FC332). The
    // numbers in brackets are addresses in that ROM. One step here is one clock of that processor: a 3 MHz
    // resonator, divided by two in the chip (Rockwell R6500/1 data sheet, section 3.9). The keyboard sleeps
    // when it has nothing to send.
    //
    // The Amiga 1200 has another processor, a 68HC05C with the same 3 MHz resonator. No copy of its
    // program was found, so the times of the A500's keyboard stand for it here.
    //
    // Not here: the A500's keyboard also holds codes back while three keys on the corners of a rectangle
    // of its key grid are down.
    [Chip(StepHz,
        Name = "Amiga 500 keyboard",
        Description = "Keyboard processor: key codes on KCLK and KDAT, with handshake",
        Manufacturer = "Commodore",
        PartNumber = "6570-036",
        Year = 1987)]
    internal sealed class AmigaKeyboard : ChipBase, IWakeableDevice
    {
        public const int StepHz = 1_500_000;

        // One bit: the level on KDAT, 19.3 microseconds later KCLK goes low, 19.3 later it goes high, and
        // 36.7 after that comes the next bit ($F1A-$F4B). The manual says "about 20" for each of the three.
        private const int ClocksToClockLow = 29;
        private const int ClocksClockIsLow = 29;
        private const int ClocksToNextBit = 55;

        // From the last rise of KCLK until KDAT is let go ($F41-$F4F).
        private const int ClocksToLetDataGo = 36;

        // From the end of the handshake to the first bit of the next code: the interrupt ($CB6, $E95-$F27).
        // This is the shortest time, 97 microseconds. It is up to 65 longer when the processor is looking
        // at the keys with interrupts off.
        private const int ClocksFromHandshakeToBit = 145;

        // Power-up until the keyboard listens, 116 milliseconds. 60.6 of them are the test of the RAM, the sum
        // of the ROM and the test of the counter ($802-$8FB). Then the program stops feeding its watchdog, to
        // see that it works: 54 milliseconds later (74LS123 with 120 kilohm and 1 microfarad, 0.45 x R x C),
        // it resets the processor for 0.45 (10 kilohm, 0.1 microfarad), which then takes 0.9 to get ready.
        // The same circuit lets the computer and the keyboard out of reset (schematic by Martin Korth, 2016).
        private const int ClocksOfSelfTest = 90_909 + 81_000 + 675 + 1_346;

        public const byte CapsLock = 0x62;
        private const byte Ctrl = 0x63;
        private const byte LeftAmiga = 0x66;
        private const byte RightAmiga = 0x67;

        private const byte UpBit = 0x80;
        private const byte LastCodeWasBad = 0xF9;
        private const byte BufferOverflow = 0xFA;
        private const byte KeysAtPowerUp = 0xFD;
        private const byte EndOfKeysAtPowerUp = 0xFE;

        // Codes with bit 7 clear. $78 and up are not keys.
        private const int KeyCodes = 0x78;
        private const int BufferSize = 10;

        // 143 milliseconds: 13 rounds of a counter that is loaded with $4074 ($F59-$F63, $CDB). It starts at
        // the end of the self-test. After a code the processor does not start the counter again, so its first
        // wait is up to 11 milliseconds shorter than this.
        private const int ClocksToHandshake = 13 * (0x4074 + 1);

        private enum Step : byte
        {
            None,
            SelfTest,
            PutBit,
            ClockLow,
            ClockHigh,
            LetDataGo,
            NoHandshake,
        }

        private enum Stage : byte
        {
            PowerUp,
            KeyList,
            Ready,
        }

        private readonly bool[] _down = new bool[KeyCodes];
        private readonly byte[] _buffer = new byte[BufferSize];
        private int _first;
        private int _count;
        private bool _overflow;

        private Step _next;
        private long _stepsLeft;
        private int _bits;        // what is still to send, next bit in bit 7
        private int _bitsLeft;
        private byte _code;       // the code on the wire, or the last one
        private int _lostCode;    // the code to send again after $F9, -1 for none

        private Stage _stage;
        private int _listAt;
        private bool _gettingInStep;
        private bool _waiting;
        private bool _pulledLow;   // the computer holds KDAT low
        private bool _heldInReset;

        private bool _clock = true;
        private bool _data = true;
        private DeviceWake? _wake;

        public AmigaKeyboard()
        {
            Name = "Amiga 500 keyboard";
            PowerUp();
        }

        // Levels of the two wires.
        public event CiaLineOutput? OnClockLine;

        public event CiaLineOutput? OnDataLine;

        // True while Ctrl and both Amiga keys are down. On the A500 the three keys are wired to the
        // reset circuit (A500/A2000 Technical Reference Manual, section 1).
        public event CiaLineOutput? OnResetKeys;

        public bool CapsLockLight { get; private set; }

        // Nothing waits to be sent and the computer has answered the last code.
        public bool IsAtRest => _stage == Stage.Ready && _next == Step.None && !_waiting;

        public bool IsDown(byte code) => code < KeyCodes && _down[code];

        // ── Keys ────────────────────────────────────────────────────────────

        public void Press(byte code)
        {
            // The keyboard does not repeat: a key that is down and "pressed" again sends nothing.
            if (code >= KeyCodes || _down[code]) return;
            _down[code] = true;
            if (CheckResetKeys()) return;
            // The list sent at power-up shows the keys that are held by then.
            if (InListToCome(code)) return;
            if (code == CapsLock)
            {
                CapsLockLight = !CapsLockLight;
                Queue(CapsLockLight ? CapsLock : (byte)(CapsLock | UpBit));
                return;
            }
            Queue(code);
        }

        public void Release(byte code)
        {
            if (code >= KeyCodes || !_down[code]) return;
            _down[code] = false;
            if (CheckResetKeys()) return;
            // Caps Lock sends nothing when it goes up: its up bit tells the state of the light.
            if (code == CapsLock || InListToCome(code)) return;
            Queue((byte)(code | UpBit));
        }

        // True while the keyboard is in reset, or has just left it: the key needs no code then.
        private bool CheckResetKeys()
        {
            bool held = _down[Ctrl] && _down[LeftAmiga] && _down[RightAmiga];
            if (held == _heldInReset) return held;
            _heldInReset = held;
            _wake?.Invoke();
            // Appendix G, "Hard Reset": the keyboard starts from the beginning after it.
            PowerUp();
            if (held) _next = Step.None;
            OnResetKeys?.Invoke(held);
            return true;
        }

        private bool InListToCome(byte code) => _stage == Stage.PowerUp || (_stage == Stage.KeyList && code >= _listAt);

        private void Queue(byte code)
        {
            _wake?.Invoke();
            if (_count == BufferSize)
            {
                // The manual does not say where $FA comes among the waiting codes. Here: after them.
                _overflow = true;
                return;
            }
            _buffer[(_first + _count) % BufferSize] = code;
            _count++;
            if (_next == Step.None && !_waiting) SendNext();
        }

        // ── Wires ───────────────────────────────────────────────────────────

        // KDAT from the computer's side: true while CIA-A pulls it low. The low pulse after a byte is
        // the handshake. Its end counts: the processor has a latch for the rise of KDAT (data sheet, section
        // 3.15.3). It clears the latch when it has sent something, and once at the end of its self-test, so a
        // pulse that comes before the first sync bit is an answer too.
        public void ComputerPullsData(bool low)
        {
            _wake?.Invoke();
            if (low)
            {
                _pulledLow = true;
                return;
            }
            if (!_pulledLow) return;
            _pulledLow = false;
            if (!_waiting) return;
            _waiting = false;
            if (_gettingInStep)
            {
                _gettingInStep = false;
                if (_stage != Stage.PowerUp)
                {
                    Send(LastCodeWasBad);
                    return;
                }
                _stage = Stage.KeyList;
                _listAt = 0;
                Send(KeysAtPowerUp);
                return;
            }
            SendNext();
        }

        // Tells the levels again, for a CIA that has just been reset.
        public void ShowLines()
        {
            OnDataLine?.Invoke(_data);
            OnClockLine?.Invoke(_clock);
        }

        private void SetClock(bool level)
        {
            if (level == _clock) return;
            _clock = level;
            OnClockLine?.Invoke(level);
        }

        private void SetData(bool level)
        {
            if (level == _data) return;
            _data = level;
            OnDataLine?.Invoke(level);
        }

        // ── Clock ───────────────────────────────────────────────────────────

        public void AttachWake(DeviceWake wake, double clockHz) => _wake = wake;

        public long ClocksUntilWork() => _next == Step.None ? IWakeableDevice.NoWorkUntilWoken : _stepsLeft - 1;

        public override void Clock(in SchedulerTick tick)
        {
            if (_next == Step.None) return;
            _stepsLeft -= tick.Clocks;
            if (_stepsLeft <= 0) TakeStep();
        }

        private void TakeStep()
        {
            switch (_next)
            {
                case Step.SelfTest:
                    _waiting = true;
                    Then(Step.NoHandshake, ClocksToHandshake);
                    break;
                case Step.PutBit:
                    // A low level is a 1.
                    SetData((_bits & 0x80) == 0);
                    _bits <<= 1;
                    Then(Step.ClockLow, ClocksToClockLow);
                    break;
                case Step.ClockLow:
                    SetClock(false);
                    Then(Step.ClockHigh, ClocksClockIsLow);
                    break;
                case Step.ClockHigh:
                    _bitsLeft--;
                    if (_bitsLeft > 0) Then(Step.PutBit, ClocksToNextBit);
                    else Then(Step.LetDataGo, ClocksToLetDataGo);
                    SetClock(true);
                    break;
                case Step.LetDataGo:
                    SetData(true);
                    _waiting = true;
                    // From one sync bit to the next it is the whole time.
                    Then(Step.NoHandshake, ClocksToHandshake - ClocksToClockLow - ClocksClockIsLow - ClocksToLetDataGo - 1);
                    break;
                case Step.NoHandshake:
                    if (!_gettingInStep && _lostCode < 0) _lostCode = _code;
                    GetInStep();
                    break;
            }
        }

        private void Then(Step step, int steps)
        {
            _next = step;
            _stepsLeft = steps;
        }

        // ── What to send ────────────────────────────────────────────────────

        // Everything from the beginning, as when the keyboard gets its power.
        private void PowerUp()
        {
            _first = 0;
            _count = 0;
            _overflow = false;
            _lostCode = -1;
            _stage = Stage.PowerUp;
            CapsLockLight = false;
            SetClock(true);
            SetData(true);
            _gettingInStep = true;
            _waiting = false;
            Then(Step.SelfTest, ClocksOfSelfTest);
        }

        // One single 1 bit, again and again until the computer answers.
        private void GetInStep()
        {
            _gettingInStep = true;
            Begin(0x80, 1, 1);
        }

        private void Send(byte code)
        {
            _code = code;
            // Bit 7, up or down, goes last.
            Begin((byte)((code << 1) | (code >> 7)), 8, ClocksFromHandshakeToBit);
        }

        private void Begin(byte bits, int count, int clocks)
        {
            _bits = bits;
            _bitsLeft = count;
            _waiting = false;
            Then(Step.PutBit, clocks);
        }

        private void SendNext()
        {
            if (_lostCode >= 0)
            {
                byte again = (byte)_lostCode;
                _lostCode = -1;
                Send(again);
                return;
            }
            if (_stage == Stage.KeyList)
            {
                SendNextOfList();
                return;
            }
            if (_count > 0)
            {
                byte code = _buffer[_first];
                _first = (_first + 1) % BufferSize;
                _count--;
                Send(code);
                return;
            }
            if (_overflow)
            {
                _overflow = false;
                Send(BufferOverflow);
                return;
            }
            _next = Step.None;
        }

        private void SendNextOfList()
        {
            while (_listAt < KeyCodes)
            {
                byte code = (byte)_listAt++;
                if (!_down[code]) continue;
                Send(code);
                return;
            }
            _stage = Stage.Ready;
            CapsLockLight = false;
            Send(EndOfKeysAtPowerUp);
        }

        // Power off and on. Keys that are held stay held.
        public override void Reset()
        {
            _wake?.Invoke();
            _heldInReset = false;
            PowerUp();
        }
    }
}
