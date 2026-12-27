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
    // One clock is one step of the wire, 20 microseconds. The keyboard sleeps when it has nothing to send.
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
        // "About 20 microseconds" for each part of a bit.
        public const int StepHz = 50_000;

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

        // 143 milliseconds from the last clock pulse.
        private const int StepsToHandshake = StepHz * 143 / 1000;

        private enum Step : byte
        {
            None,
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
        private bool _pulseBegan;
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
        // the handshake; it is over when the line is let go (the manual does not say which edge counts).
        public void ComputerPullsData(bool low)
        {
            _wake?.Invoke();
            if (low)
            {
                _pulseBegan = _waiting;
                return;
            }
            if (!_pulseBegan) return;
            _pulseBegan = false;
            _waiting = false;
            SetData(true);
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
                case Step.PutBit:
                    // A low level is a 1.
                    SetData((_bits & 0x80) == 0);
                    _bits <<= 1;
                    Then(Step.ClockLow, 1);
                    break;
                case Step.ClockLow:
                    SetClock(false);
                    Then(Step.ClockHigh, 1);
                    break;
                case Step.ClockHigh:
                    _bitsLeft--;
                    Then(_bitsLeft > 0 ? Step.PutBit : Step.LetDataGo, 1);
                    _waiting = _bitsLeft == 0;
                    _pulseBegan = false;
                    SetClock(true);
                    break;
                case Step.LetDataGo:
                    SetData(true);
                    Then(Step.NoHandshake, StepsToHandshake - 1);
                    break;
                case Step.NoHandshake:
                    // The pulse has begun: its end goes on from here.
                    if (_pulseBegan)
                    {
                        _next = Step.None;
                        break;
                    }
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

        // Everything from the beginning, as when the keyboard gets its power. The self-test before it
        // takes no time here: how long it lasts is not known.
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
            GetInStep();
        }

        // One single 1 bit, again and again until the computer answers.
        private void GetInStep()
        {
            _gettingInStep = true;
            Begin(0x80, 1);
        }

        private void Send(byte code)
        {
            _code = code;
            // Bit 7, up or down, goes last.
            Begin((byte)((code << 1) | (code >> 7)), 8);
        }

        private void Begin(byte bits, int count)
        {
            _bits = bits;
            _bitsLeft = count;
            _waiting = false;
            _pulseBegan = false;
            Then(Step.PutBit, 1);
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
