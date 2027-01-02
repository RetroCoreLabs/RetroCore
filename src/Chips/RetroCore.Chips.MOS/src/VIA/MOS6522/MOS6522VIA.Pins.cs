//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.VIA.MOS6522
{
    /// <summary>
    /// The pins: what the board gives to them, and what the chip tells the board.
    /// </summary>
    /// <remarks>
    /// Notices come on the thread of the call that caused them. Every register already has its new
    /// value then, and the board may give pins new levels from inside a notice.
    /// </remarks>
    public partial class MOS6522VIA
    {
        private bool _interruptShown;

        /// <summary>
        /// The interrupt output changes. It is the last notice of an access.
        /// </summary>
        public event Mos6522InterruptChanged? OnInterruptChanged;

        /// <summary>
        /// Output register A gets another byte, through register 1 or 15.
        /// </summary>
        public event Mos6522PortOutput? OnPortAOutput;

        /// <summary>
        /// The processor writes register 1, also with the same byte again.
        /// </summary>
        public event Mos6522PortOutput? OnPortAWrite;

        /// <summary>
        /// The processor writes direction register A.
        /// </summary>
        public event Mos6522PortOutput? OnPortADirection;

        /// <summary>
        /// The processor reads port A, through register 1 or 15.
        /// </summary>
        public event Mos6522PortReadNotify? OnPortARead;

        /// <summary>
        /// The processor writes register 0, also with the same byte again.
        /// </summary>
        public event Mos6522PortOutput? OnPortBOutput;

        /// <summary>
        /// The processor writes direction register B.
        /// </summary>
        public event Mos6522PortOutput? OnPortBDirection;

        /// <summary>
        /// The processor reads port B.
        /// </summary>
        public event Mos6522PortReadNotify? OnPortBRead;

        /// <summary>
        /// The level the chip gives on CA2 changes. A line the chip lets go of is told as high.
        /// </summary>
        public event Mos6522ControlOutput? OnCa2Output;

        /// <summary>
        /// The level the chip gives on CB1 changes: the clock of the shift register in modes 1, 2, 4,
        /// 5 and 6. A line the chip lets go of is told as high.
        /// </summary>
        public event Mos6522ControlOutput? OnCb1Output;

        /// <summary>
        /// The level the chip gives on CB2 changes: handshake, pulse, steady level, or a bit of the
        /// shift register. A line the chip lets go of is told as high.
        /// </summary>
        public event Mos6522ControlOutput? OnCb2Output;

        /// <summary>
        /// The chip takes the next bit from CB2 now, with a clock it makes itself (modes 1 and 2): eight
        /// times for a byte, just before CB1 rises. A sender that only answers can give its bit here with
        /// <see cref="SetCb2Input"/>; one that has a clock input of its own uses <see cref="OnCb1Output"/>.
        /// </summary>
        public event Mos6522ShiftInClock? OnShiftInClock;

        /// <summary>
        /// Output register A.
        /// </summary>
        public byte PortAOutputRegister => _portA.Output;

        /// <summary>
        /// Direction register A: 1 = output.
        /// </summary>
        public byte PortADirection => _portA.Direction;

        /// <summary>
        /// Output register B.
        /// </summary>
        public byte PortBOutputRegister => _portB.Output;

        /// <summary>
        /// Direction register B: 1 = output.
        /// </summary>
        public byte PortBDirection => _portB.Direction;

        /// <summary>
        /// The level on PB7: timer 1, the output register, or the outside. It never changes in a clock
        /// the chip sleeps through, so asking does not wake the chip.
        /// </summary>
        public bool PortBPin7 =>
            _timer1.DrivesPin ? _timer1.PinLevel : ((byte)ViaPortBits.P7 & _portB.Pins) != 0;

        /// <summary>
        /// The level the chip gives on CA2; high while the line is an input.
        /// </summary>
        public bool Ca2OutputLevel => _portA.Line2.Output;

        /// <summary>
        /// The level the chip gives on CB1; high while the line is an input.
        /// </summary>
        public bool Cb1OutputLevel => _portB.Line1.Output;

        /// <summary>
        /// The level the chip gives on CB2; high while the line is an input.
        /// </summary>
        public bool Cb2OutputLevel => _portB.Line2.Output;

        /// <summary>
        /// True while the shift register sends with a clock from outside (mode 7).
        /// </summary>
        public bool SrModeIsShiftOut => _shift.Mode == (int)ACRFlags.ShiftOutExternalClock >> ShiftModeShift;

        private bool Pin6 => (_portB.Pins & (byte)ViaPortBits.P6) != 0;

        /// <summary>
        /// Gives the levels the board puts on the pins of port A.
        /// </summary>
        /// <param name="data">
        /// 1 for every pin the board does not pull low, outputs of the chip too.
        /// </param>
        public void SetPortAInput(byte data)
        {
            _portA.SetOutside(data);
        }

        /// <summary>
        /// Gives the levels the board puts on the pins of port B. Timer 2 can count the low pulses
        /// on PB6; the pin is looked at once in every clock.
        /// </summary>
        /// <param name="data">
        /// 1 for every pin the board does not pull low.
        /// </param>
        public void SetPortBInput(byte data)
        {
            _portB.SetOutside(data);
            Pin6Changed();
        }

        /// <summary>
        /// One whole low pulse on PB6, for a board that only knows that there was one. Timer 2 counts
        /// it at once, when it counts pulses.
        /// </summary>
        public void PulsePb6Negative()
        {
            Wake();
            if (_timer2.CountPulse())
            {
                Raise(IrqFlags.Timer2);
            }
        }

        /// <summary>
        /// Gives CA1 a level.
        /// </summary>
        /// <param name="state">
        /// The level.
        /// </param>
        public void SetCa1(bool state)
        {
            if (_portA.Line1.SetOutside(state))
            {
                Ca1Edge();
            }
        }

        /// <summary>
        /// Gives CA2 a level.
        /// </summary>
        /// <param name="state">
        /// The level.
        /// </param>
        public void SetCa2Input(bool state)
        {
            if (_portA.Line2.SetOutside(state))
            {
                Raise(IrqFlags.CA2);
            }
        }

        /// <summary>
        /// Gives CB1 a level. The shift register looks at the line once in every clock, so a level
        /// must stand for one clock to shift.
        /// </summary>
        /// <param name="state">
        /// The level.
        /// </param>
        public void SetCb1(bool state)
        {
            Wake();
            bool wasHigh = _portB.Line1.Level;
            bool isEdge = _portB.Line1.SetOutside(state);
            if (!wasHigh && _portB.Line1.Level)
            {
                _shift.TakeBit(_portB.Line2.WireLevel);
            }

            SettleLines();
            if (isEdge)
            {
                Cb1Edge();
            }
        }

        /// <summary>
        /// Gives CB2 a level.
        /// </summary>
        /// <param name="state">
        /// The level.
        /// </param>
        public void SetCb2Input(bool state)
        {
            if (_portB.Line2.SetOutside(state))
            {
                Raise(IrqFlags.CB2);
            }
        }

        /// <summary>
        /// Sets flags without any line or timer, for tests.
        /// </summary>
        /// <param name="flags">
        /// The flags.
        /// </param>
        public void TriggerIrq(IrqFlags flags)
        {
            Raise(flags);
        }

        /// <summary>
        /// Tells whether the interrupt output is active. The chip has no input for an answer of the
        /// processor, so nothing changes.
        /// </summary>
        /// <param name="interruptId">
        /// Not used.
        /// </param>
        /// <returns>
        /// True while the chip pulls the interrupt line low.
        /// </returns>
        public bool InterruptAck(byte interruptId)
        {
            return _interrupts.Active;
        }

        private void Pin6Changed()
        {
            if (_timer2.CountsPulses)
            {
                Wake();
            }

            _timer2.SetPin(Pin6);
        }

        // The active edge of CA1 also answers the handshake on CA2.
        private void Ca1Edge()
        {
            bool before = _portA.Line2.Output;
            _portA.Line2.Answered();
            Raise(IrqFlags.CA1);
            TellCa2(before);
        }

        private void Cb1Edge()
        {
            bool before = _portB.Line2.Output;
            _portB.Line2.Answered();
            Raise(IrqFlags.CB1);
            TellCb2(before);
        }

        private void HandshakeA()
        {
            bool before = _portA.Line2.Output;
            Access(_portA.Line2);
            TellCa2(before);
        }

        private void HandshakeB()
        {
            bool before = _portB.Line2.Output;
            Access(_portB.Line2);
            TellCb2(before);
        }

        // A handshake waits for its answer; a pulse ends by itself and so needs the next clock.
        private void Access(ViaControlLine line)
        {
            if (line.GivesPulse)
            {
                Wake();
                _linesMove = true;
            }

            line.PortAccessed();
        }

        private void DriveCb1ByShift()
        {
            ViaControlLine line = _portB.Line1;
            bool before = line.Output;
            if (before == _shift.ClockLevel)
            {
                return;
            }

            if (!before && _shift.IsTakingBits)
            {
                OnShiftInClock?.Invoke();
            }

            bool isEdge = line.DriveByShift(_shift.ClockLevel);
            if (!before)
            {
                _shift.TakeBit(_portB.Line2.WireLevel);
            }

            TellCb1(before);

            if (isEdge)
            {
                Cb1Edge();
            }
        }

        private void DriveCb2ByShift()
        {
            ViaControlLine line = _portB.Line2;
            bool before = line.Output;
            if (before == _shift.LastOut)
            {
                return;
            }

            bool isEdge = line.DriveByShift(_shift.LastOut);
            TellCb2(before);
            if (isEdge)
            {
                Raise(IrqFlags.CB2);
            }
        }

        private void Raise(IrqFlags flags)
        {
            _interrupts.Set(flags);
            FollowFlags();
            ShowInterrupt();
        }

        // The input latches hold while the flag of CA1 or CB1 is set.
        private void FollowFlags()
        {
            _portA.FollowFlag(_interrupts.IsSet(IrqFlags.CA1));
            _portB.FollowFlag(_interrupts.IsSet(IrqFlags.CB1));
        }

        private void ShowInterrupt()
        {
            bool isActive = _interrupts.Active;
            if (isActive != _interruptShown)
            {
                _interruptShown = isActive;
                OnInterruptChanged?.Invoke(isActive);
            }
        }

        private void TellLines(bool ca2Before, bool cb1Before, bool cb2Before)
        {
            TellCa2(ca2Before);
            TellCb1(cb1Before);
            TellCb2(cb2Before);
        }

        private void TellCa2(bool before)
        {
            bool now = _portA.Line2.Output;
            if (now != before)
            {
                OnCa2Output?.Invoke(now);
            }
        }

        private void TellCb1(bool before)
        {
            bool now = _portB.Line1.Output;
            if (now != before)
            {
                OnCb1Output?.Invoke(now);
            }
        }

        private void TellCb2(bool before)
        {
            bool now = _portB.Line2.Output;
            if (now != before)
            {
                OnCb2Output?.Invoke(now);
            }
        }
    }
}
