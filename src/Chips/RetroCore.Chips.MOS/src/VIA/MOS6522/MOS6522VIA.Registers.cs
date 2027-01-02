//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.VIA.MOS6522
{
    /// <summary>
    /// The sixteen registers as the processor sees them.
    /// </summary>
    public partial class MOS6522VIA
    {
        private const uint RegisterMask = 0x0F;

        // Bits of register 11 (auxiliary control).
        private const byte LatchPortA = (byte)ACRFlags.LatchPortA;
        private const byte LatchPortB = (byte)ACRFlags.LatchPortB;
        private const int ShiftModeShift = 2;
        private const byte Timer2CountsPulses = (byte)ACRFlags.Timer2CountsPulses;
        private const byte Timer1FreeRuns = 0x40;
        private const byte Timer1DrivesPin7 = 0x80;

        private uint _startAddress;
        private uint _endAddress;
        private byte _auxiliaryControl;
        private byte _peripheralControl;

        /// <summary>
        /// How many times the processor has read or written a register; looks by a debugger do not count.
        /// </summary>
        public ulong AccessCount;

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _endAddress;

        /// <inheritdoc/>
        public uint Size => _endAddress - _startAddress + 1;

        /// <summary>
        /// The kind of memory a machine files this chip under.
        /// </summary>
        public ushort MemoryType { get; set; }

        /// <summary>
        /// Puts the chip at a range of addresses. The low four address bits choose the register, so
        /// a longer range repeats the sixteen registers.
        /// </summary>
        /// <param name="startAddress">
        /// First address.
        /// </param>
        /// <param name="endAddress">
        /// Last address.
        /// </param>
        public void SetAddressRange(uint startAddress, uint endAddress)
        {
            _startAddress = startAddress;
            _endAddress = endAddress;
            OnAddressesChanged();
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address)
        {
            return address >= _startAddress && address <= _endAddress;
        }

        /// <summary>
        /// Shows what a read would give, and changes nothing: no flag, no line, no shift, no notice.
        /// </summary>
        /// <param name="address">
        /// Any address of the chip.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        public override byte PeekByte(uint address)
        {
            Register register = (Register)(address & RegisterMask);
            WakeFor(register);
            return RegisterValue(register);
        }

        /// <summary>
        /// The processor reads a register.
        /// </summary>
        /// <param name="address">
        /// Any address of the chip.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        public byte ReadByte(uint address)
        {
            AccessCount++;
            Register register = (Register)(address & RegisterMask);
            WakeFor(register);

            // The byte is that of this clock. What the read clears or starts comes after it.
            byte value = RegisterValue(register);
            switch (register)
            {
                case Register.RB:
                    ClearPortFlags(_portB, IrqFlags.CB1, IrqFlags.CB2);
                    OnPortBRead?.Invoke(value);
                    ShowInterrupt();
                    break;

                case Register.RA:
                    ClearPortFlags(_portA, IrqFlags.CA1, IrqFlags.CA2);
                    HandshakeA();
                    OnPortARead?.Invoke(value);
                    ShowInterrupt();
                    break;

                case Register.RANoHandshake:
                    OnPortARead?.Invoke(value);
                    break;

                case Register.T1CL:
                    ClearFlags(IrqFlags.Timer1);
                    break;

                case Register.T2CL:
                    ClearFlags(IrqFlags.Timer2);
                    break;

                case Register.SR:
                    StartShift();
                    break;
            }

            return value;
        }

        /// <summary>
        /// The processor writes a register.
        /// </summary>
        /// <param name="address">
        /// Any address of the chip.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void WriteByte(uint address, byte value)
        {
            AccessCount++;
            Register register = (Register)(address & RegisterMask);
            WakeFor(register);
            switch (register)
            {
                case Register.RB:
                    WritePortB(value);
                    break;

                case Register.RA:
                    WritePortA(value);
                    break;

                case Register.RANoHandshake:
                    SetOutputA(value);
                    break;

                case Register.DDRB:
                    _portB.Direction = value;
                    Pin6Changed();
                    OnPortBDirection?.Invoke(_portB.Output, value);
                    break;

                case Register.DDRA:
                    _portA.Direction = value;
                    OnPortADirection?.Invoke(_portA.Output, value);
                    break;

                case Register.T1CL:
                case Register.T1LL:
                    _timer1.WriteLatchLow(value);
                    break;

                case Register.T1CH:
                    _timer1.Start(value);
                    ClearFlags(IrqFlags.Timer1);
                    break;

                // The Synertek note says this write leaves the flag alone. The MOS and WDC data
                // sheets say it clears it, and so do MOS and Synertek chips that were measured.
                case Register.T1LH:
                    _timer1.WriteLatchHigh(value);
                    ClearFlags(IrqFlags.Timer1);
                    break;

                case Register.T2CL:
                    _timer2.WriteLatchLow(value);
                    break;

                case Register.T2CH:
                    _timer2.Start(value);
                    ClearFlags(IrqFlags.Timer2);
                    break;

                case Register.SR:
                    _shift.Write(value);
                    StartShift();
                    break;

                case Register.ACR:
                    WriteAuxiliaryControl(value);
                    break;

                case Register.PCR:
                    WritePeripheralControl(value);
                    break;

                case Register.IFR:
                    ClearFlags((IrqFlags)value);
                    break;

                case Register.IER:
                    _interrupts.WriteEnables(value);
                    ShowInterrupt();
                    break;
            }
        }

        // Registers 4-12 belong to the parts that go with the clock: timers and shift register. The
        // clocks slept through do nothing to the others, so those do not wake the chip.
        private void WakeFor(Register register)
        {
            if (register is >= Register.T1CL and <= Register.PCR)
            {
                Wake();
            }
        }

        private byte RegisterValue(Register register)
        {
            return register switch
            {
                Register.RB => ReadPortB(),
                Register.RA or Register.RANoHandshake => _portA.Read(),
                Register.DDRB => _portB.Direction,
                Register.DDRA => _portA.Direction,
                Register.T1CL => (byte)_timer1.Counter,
                Register.T1CH => (byte)(_timer1.Counter >> 8),
                Register.T1LL => (byte)_timer1.Latch,
                Register.T1LH => (byte)(_timer1.Latch >> 8),
                Register.T2CL => (byte)_timer2.Counter,
                Register.T2CH => (byte)(_timer2.Counter >> 8),
                Register.SR => _shift.Data,
                Register.ACR => _auxiliaryControl,
                Register.PCR => _peripheralControl,
                Register.IFR => _interrupts.FlagRegister,
                _ => _interrupts.EnableRegister,
            };
        }

        private byte ReadPortB()
        {
            byte value = _portB.Read();
            return _timer1.DrivesPin ? WithTimerLevel(value) : value;
        }

        // Bit 7 of register 11 alone gives the pin to timer 1. Rockwell and Synertek ask for direction
        // bit 7 as well; the MOS data sheet and measured chips do not.
        private byte WithTimerLevel(byte port)
        {
            return (byte)(_timer1.PinLevel ? port | (byte)ViaPortBits.P7 : port & ~(byte)ViaPortBits.P7);
        }

        // Order of the notices: the new byte, then the control line, then the interrupt output.
        private void WritePortA(byte value)
        {
            ClearPortFlags(_portA, IrqFlags.CA1, IrqFlags.CA2);
            SetOutputA(value);
            OnPortAWrite?.Invoke(value, _portA.Direction);
            HandshakeA();
            ShowInterrupt();
        }

        private void SetOutputA(byte value)
        {
            if (value == _portA.Output)
            {
                return;
            }

            _portA.Output = value;
            OnPortAOutput?.Invoke(value, _portA.Direction);
        }

        private void WritePortB(byte value)
        {
            ClearPortFlags(_portB, IrqFlags.CB1, IrqFlags.CB2);
            _portB.Output = value;
            Pin6Changed();
            OnPortBOutput?.Invoke(value, _portB.Direction);
            HandshakeB();
            ShowInterrupt();
        }

        // An access to a port clears the flags of its two control lines. The flag of the second one
        // stays when register 12 makes it an "independent" input.
        private void ClearPortFlags(ViaPort port, IrqFlags line1, IrqFlags line2)
        {
            _interrupts.Clear(port.Line2.KeepsFlag ? line1 : line1 | line2);
            FollowFlags();
        }

        private void ClearFlags(IrqFlags flags)
        {
            _interrupts.Clear(flags);
            FollowFlags();
            ShowInterrupt();
        }

        private void StartShift()
        {
            _shift.Start(_portB.Line1.Level);
            SettleLines();
            ClearFlags(IrqFlags.ShiftRegister);
        }

        private void WriteAuxiliaryControl(byte value)
        {
            _auxiliaryControl = value;
            _portA.EnableLatch((value & LatchPortA) != 0, _interrupts.IsSet(IrqFlags.CA1));
            _portB.EnableLatch((value & LatchPortB) != 0, _interrupts.IsSet(IrqFlags.CB1));
            _timer1.SetMode((value & Timer1FreeRuns) != 0, (value & Timer1DrivesPin7) != 0);
            SetShiftMode((value & (byte)ACRFlags.ShiftModeMask) >> ShiftModeShift);
            _timer2.SetMode((value & Timer2CountsPulses) != 0, _shift.IsClockedByTimer2);
            SettleLines();
            ShowInterrupt();
        }

        // The mode decides who drives CB1 and CB2.
        private void SetShiftMode(int mode)
        {
            if (mode == _shift.Mode)
            {
                return;
            }

            ViaControlLine clock = _portB.Line1;
            ViaControlLine data = _portB.Line2;
            bool clockBefore = clock.Output;
            bool dataBefore = data.Output;
            clock.ReleaseByShift();
            _shift.SetMode(mode, clock.Level);
            if (_shift.DrivesClock && clock.DriveByShift(_shift.ClockLevel))
            {
                Raise(IrqFlags.CB1);
            }

            if (!_shift.ShiftsOut)
            {
                data.ReleaseByShift();
            }
            else if (data.DriveByShift(_shift.LastOut))
            {
                Raise(IrqFlags.CB2);
            }

            if (mode == 0)
            {
                // The data sheets say the flag is held at 0 in this mode.
                _interrupts.Clear(IrqFlags.ShiftRegister);
            }

            TellCb1(clockBefore);
            TellCb2(dataBefore);
        }

        private void WritePeripheralControl(byte value)
        {
            bool ca2 = _portA.Line2.Output;
            bool cb1 = _portB.Line1.Output;
            bool cb2 = _portB.Line2.Output;
            _peripheralControl = value;

            // Bit 0 (4) is the edge of CA1 (CB1); bits 1-3 (5-7) are the mode of CA2 (CB2).
            _portA.Line1.SetMode((value & 0x01) << 1);
            _portA.Line2.SetMode((value >> 1) & 0x07);
            _portB.Line1.SetMode((value & 0x10) >> 3);
            _portB.Line2.SetMode(value >> 5);
            SettleLines();
            TellLines(ca2, cb1, cb2);
        }
    }
}
