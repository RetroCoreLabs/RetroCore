//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 53C90 Enhanced SCSI Processor data sheet, NCR Standard Products Data Book (04/88), pages 23 to 57
//   NCR 53C90A, 53C90B Advanced SCSI Controller data manual (1991), pages 7 to 31
//   NCR 53C94, 53C95, 53C96 Advanced SCSI Controller data sheet (02/90), pages 13 to 35
//

using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Ncr.SCSI.NCR53C90
{
    /// <summary>
    /// Tells a listener that the interrupt output of the chip changed.
    /// </summary>
    /// <param name="asserted">
    /// True when the chip now asks for an interrupt.
    /// </param>
    public delegate void Ncr53C90InterruptChanged(bool asserted);

    /// <summary>
    /// Tells a listener that the DMA request output of the chip changed.
    /// </summary>
    /// <param name="asserted">
    /// True when the chip now asks for a DMA cycle.
    /// </param>
    public delegate void Ncr53C90DmaRequestChanged(bool asserted);

    /// <summary>
    /// NCR 53C90 SCSI controller family: the 53C90, the 53C90A/B and the 53C94/95/96.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The chip is built from the parts the data sheet draws: the FIFO
    /// (<see cref="Ncr53C90Fifo"/>), the transfer counter (<see cref="Ncr53C90TransferCounter"/>),
    /// the two-place command register (<see cref="Ncr53C90CommandRegister"/>), the interrupt and
    /// status logic (<see cref="Ncr53C90InterruptLogic"/>) and the sequencer, whose steps
    /// (<see cref="Ncr53C90Step"/>) follow the flow charts on pages 49 to 57 of the 53C90 data
    /// sheet. What one model has and another has not is in <see cref="Ncr53C90ModelTraits"/>;
    /// every count of clocks is in <see cref="Ncr53C90Timing"/>.
    /// </para>
    /// <para>
    /// The chip sits on a <see cref="SCSIBus"/>, through a connection it holds as a part
    /// (<c>ScsiChipConnection</c>), and is clocked by it: one bus clock is one input clock of the chip. A command that needs no bus step is carried out inside the register
    /// write. Every step on the bus is made on a clock; a change of a bus line is acted on at
    /// the next clock (this one-clock reaction is in no document).
    /// </para>
    /// <para>
    /// Not built, because the bus of this program has no way to show it: parity (no parity
    /// line), synchronous transfer (no target agrees on it), the 16-bit DMA bus of the 53C94,
    /// the RESETO output that resets the host when a reset interrupt is not served, and the
    /// test register bit that switches the outputs off. The register bits of all of these are
    /// stored and read back.
    /// </para>
    /// </remarks>
    [Chip(25_000_000,
        Name = "NCR 53C90",
        Description = "NCR 53C90 family SCSI controller (53C90, 53C90A/B, 53C94/95/96; Emulex ESP100, ESP100A): initiator and target role, 16-byte FIFO, two-place command register",
        Manufacturer = "NCR",
        PartNumber = "53C90",
        Year = 1988)]
    [ChipRegisterMap(typeof(Ncr53C90Register))]
    public partial class NCR53C90 : ChipBase, IMemoryDevice, IScsiBusChip
    {
        // The place of the chip on its bus: its lines, and the calls of the bus.
        private readonly ScsiChipConnection _bus;
        private readonly Ncr53C90ModelTraits _traits;
        private readonly Ncr53C90Fifo _fifo = new Ncr53C90Fifo();
        private readonly Ncr53C90TransferCounter _counter = new Ncr53C90TransferCounter();
        private readonly Ncr53C90CommandRegister _commands = new Ncr53C90CommandRegister();
        private readonly Ncr53C90InterruptLogic _interrupts = new Ncr53C90InterruptLogic();

        private uint _startAddress;
        private uint _endAddress;

        private byte _configuration1;
        private byte _configuration2;
        private byte _configuration3;
        private byte _clockConversion;
        private byte _destinationId;
        private byte _selectTimeout;
        private byte _synchronousPeriod;
        private byte _synchronousOffset;
        private byte _testRegister;
        private byte _fifoBottomWrite;
        private int _factor;

        private bool _heldInReset;
        private bool _writeLock;
        private bool _phaseLatched;
        private byte _latchedPhase;

        private bool _dmaEnabled;
        private bool _dmaOneAtATime;
        private bool _dmaDataPhase;
        private DmaDirection _dmaDirection;
        private bool _dreq;

        /// <summary>
        /// Number of register addresses the chip decodes.
        /// </summary>
        public const uint Window = 16;

        private const byte RegisterConfiguration2 = 0x0B;
        private const byte RegisterConfiguration3 = 0x0C;
        private const byte RegisterFifoBottom = 0x0F;

        /// <summary>
        /// Raised when the interrupt output changes.
        /// </summary>
        public event Ncr53C90InterruptChanged? OnInterruptChanged;

        /// <summary>
        /// Raised when the DMA request output changes.
        /// </summary>
        public event Ncr53C90DmaRequestChanged? OnDmaRequestChanged;

        /// <summary>
        /// Makes a first NCR 53C90 and attaches it to a bus.
        /// </summary>
        /// <param name="bus">
        /// The SCSI bus.
        /// </param>
        /// <param name="id">
        /// The place of the chip on the bus. The bus ID the chip uses on the bus lines is the
        /// one the host writes into configuration register 1.
        /// </param>
        /// <param name="clockSpeed">
        /// The input clock in hertz.
        /// </param>
        /// <param name="baseAddress">
        /// The address of register 0.
        /// </param>
        public NCR53C90(SCSIBus bus, byte id, int clockSpeed, uint baseAddress = 0)
            : this(bus, id, clockSpeed, baseAddress, Ncr53C90Model.Ncr53C90)
        {
        }

        /// <summary>
        /// Makes a chip of the given model and attaches it to a bus.
        /// </summary>
        /// <param name="bus">
        /// The SCSI bus.
        /// </param>
        /// <param name="id">
        /// The place of the chip on the bus. The bus ID the chip uses on the bus lines is the
        /// one the host writes into configuration register 1.
        /// </param>
        /// <param name="clockSpeed">
        /// The input clock in hertz.
        /// </param>
        /// <param name="baseAddress">
        /// The address of register 0.
        /// </param>
        /// <param name="model">
        /// The member of the family.
        /// </param>
        public NCR53C90(SCSIBus bus, byte id, int clockSpeed, uint baseAddress, Ncr53C90Model model)
        {
            _bus = new ScsiChipConnection(bus, id, clockSpeed, this);
            Name = "NCR53C90";
            _traits = Ncr53C90ModelTraits.For(model);
            _startAddress = baseAddress;
            _endAddress = baseAddress + Window - 1;
            _bus.ControlWait(SCSIControl.All, SCSIControl.All);
            HardReset();
        }

        /// <summary>
        /// Kind of chip.
        /// </summary>
        public override string ChipType => "NCR" + _traits.PartNumber;

        /// <summary>
        /// Address of register 0.
        /// </summary>
        public uint StartAddress => _startAddress;

        /// <summary>
        /// Address of the last register.
        /// </summary>
        public uint EndAddress => _endAddress;

        /// <summary>
        /// Number of addresses.
        /// </summary>
        public uint Size => _endAddress - _startAddress + 1;

        /// <summary>
        /// Kind of memory for the system bus.
        /// </summary>
        public ushort MemoryType { get; set; }

        /// <summary>
        /// The member of the family this chip is.
        /// </summary>
        public Ncr53C90Model Model => _traits.Model;

        /// <summary>
        /// State on the bus: disconnected, initiator or target.
        /// </summary>
        public ChipMode Mode => _mode;

        /// <summary>
        /// The step the sequencer is in.
        /// </summary>
        public Ncr53C90Step SequencerStep => _step;

        /// <summary>
        /// True while the interrupt output is driven.
        /// </summary>
        public bool InterruptPending => _interrupts.Pin;

        /// <summary>
        /// True while the DMA request output is driven.
        /// </summary>
        public bool DmaRequest => _dreq;

        /// <summary>
        /// The interrupt register, without the effects of a read.
        /// </summary>
        public byte InterruptStatus => _interrupts.Interrupt;

        /// <summary>
        /// The status register.
        /// </summary>
        public byte Status => ReadStatus();

        /// <summary>
        /// The sequence step register.
        /// </summary>
        public byte SequenceStep => VisibleSequenceStep();

        /// <summary>
        /// Number of bytes in the FIFO.
        /// </summary>
        public int FifoCount => _fifo.Count;

        /// <summary>
        /// The transfer count as the host wrote it. Zero stands for 65536.
        /// </summary>
        public ushort TransferCount => _counter.Count;

        /// <summary>
        /// The running transfer counter.
        /// </summary>
        public ushort TransferCounter => _counter.Counter;

        /// <summary>
        /// Configuration register 1.
        /// </summary>
        public byte Configuration1 => _configuration1;

        /// <summary>
        /// Configuration register 2. Always zero on the first 53C90.
        /// </summary>
        public byte Configuration2 => _configuration2;

        /// <summary>
        /// Configuration register 3. Always zero on the 53C90 and the 53C90A.
        /// </summary>
        public byte Configuration3 => _configuration3;

        /// <summary>
        /// The clock conversion register, three bits.
        /// </summary>
        public byte ClockConversion => _clockConversion;

        /// <summary>
        /// The select/reselect time-out register.
        /// </summary>
        public byte SelectTimeout => _selectTimeout;

        /// <summary>
        /// The destination bus ID register, three bits.
        /// </summary>
        public byte DestinationId => _destinationId;

        /// <summary>
        /// Moves the registers to another address range.
        /// </summary>
        /// <param name="start">
        /// Address of register 0.
        /// </param>
        /// <param name="end">
        /// Address of the last register.
        /// </param>
        public void SetAddressRange(uint start, uint end)
        {
            _startAddress = start;
            _endAddress = end;
            OnAddressesChanged();
        }

        /// <summary>
        /// Tells whether an address belongs to the chip.
        /// </summary>
        /// <param name="address">
        /// The address.
        /// </param>
        /// <returns>
        /// True when the address is inside the range.
        /// </returns>
        public bool IsMappedAddress(uint address)
        {
            return address >= _startAddress && address <= _endAddress;
        }

        /// <summary>
        /// Called once after the chip was made. The constructor already left the chip in its
        /// power-on state, so nothing is done here.
        /// </summary>
        public void DeviceStart()
        {
        }

        /// <summary>
        /// The hardware reset input.
        /// </summary>
        /// <remarks>
        /// 53C90 data sheet page 37, reset level H.
        /// </remarks>
        public void DeviceReset()
        {
            HardReset();
        }

        /// <summary>
        /// The hardware reset input.
        /// </summary>
        public override void Reset()
        {
            HardReset();
        }

        /// <summary>
        /// The bus tells the chip that a control line changed. The chip looks at the lines at
        /// its next clock.
        /// </summary>
        void IScsiBusChip.LinesChanged()
        {
            _busEvent = true;
        }

        /// <summary>
        /// One input clock, for a host that clocks the chip itself instead of through the bus. Nothing
        /// happens while <see cref="ChipBase.IsEnabled"/> is false.
        /// </summary>
        public override void Tick()
        {
            if (IsEnabled)
            {
                Clock();
            }
        }

        /// <summary>
        /// A number of input clocks, for a host that clocks the chip itself instead of through the bus.
        /// Nothing happens while <see cref="ChipBase.IsEnabled"/> is false.
        /// </summary>
        /// <param name="tick">
        /// The clocks that went by.
        /// </param>
        public override void Clock(in SchedulerTick tick)
        {
            if (!IsEnabled)
            {
                return;
            }

            long left = tick.Clocks;
            while (left > 0)
            {
                long until = ClocksUntilStep();
                if (until > left)
                {
                    SkipClocks(left);
                    return;
                }

                if (until > 1)
                {
                    SkipClocks(until - 1);
                    left -= until - 1;
                }

                Clock();
                left--;
            }
        }

        /// <summary>
        /// Reads a register by address.
        /// </summary>
        /// <param name="address">
        /// The address.
        /// </param>
        /// <returns>
        /// The register, or FF outside the range.
        /// </returns>
        public byte ReadByte(uint address)
        {
            uint offset = address - _startAddress;
            return offset < Window ? ReadRegister((int)offset, false) : (byte)0xFF;
        }

        /// <summary>
        /// Reads a register by address without any effect on the chip.
        /// </summary>
        /// <param name="address">
        /// The address.
        /// </param>
        /// <returns>
        /// The register, or FF outside the range.
        /// </returns>
        public override byte PeekByte(uint address)
        {
            uint offset = address - _startAddress;
            return offset < Window ? ReadRegister((int)offset, true) : (byte)0xFF;
        }

        /// <summary>
        /// Writes a register by address.
        /// </summary>
        /// <param name="address">
        /// The address.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void WriteByte(uint address, byte value)
        {
            uint offset = address - _startAddress;
            if (offset < Window)
            {
                Write((byte)offset, value);
            }
        }

        /// <summary>
        /// Reads a register by number.
        /// </summary>
        /// <param name="offset">
        /// The register number; the low four bits count.
        /// </param>
        /// <returns>
        /// The register.
        /// </returns>
        public byte Read(byte offset)
        {
            return ReadRegister(offset & 0x0F, false);
        }

        /// <summary>
        /// Writes a register by number.
        /// </summary>
        /// <param name="offset">
        /// The register number; the low four bits count.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void Write(byte offset, byte value)
        {
            switch (offset & 0x0F)
            {
                case (int)Ncr53C90Register.TransferCountLSB:
                    _counter.WriteCountLow(value);
                    break;

                case (int)Ncr53C90Register.TransferCountMSB:
                    _counter.WriteCountHigh(value);
                    break;

                case (int)Ncr53C90Register.FIFO:
                    WriteFifo(value);
                    break;

                case (int)Ncr53C90Register.Command:
                    WriteCommand(value);
                    break;

                case (int)Ncr53C90Register.StatusOrDestBusID:
                    // Write address 04: destination bus ID, three bits.
                    _destinationId = (byte)(value & 0x07);
                    break;

                case (int)Ncr53C90Register.InterruptOrTimeout:
                    // Write address 05: select/reselect time-out.
                    _selectTimeout = value;
                    break;

                case (int)Ncr53C90Register.SequenceStepOrSyncPeriod:
                    // Write address 06: synchronous period, five bits.
                    if (!_heldInReset)
                    {
                        _synchronousPeriod = (byte)(value & 0x1F);
                    }

                    break;

                case (int)Ncr53C90Register.FIFOFlagsOrSyncOffset:
                    // Write address 07: synchronous offset, four bits.
                    if (!_heldInReset)
                    {
                        _synchronousOffset = (byte)(value & 0x0F);
                    }

                    break;

                case (int)Ncr53C90Register.Configuration1:
                    // While the reset chip command holds the chip, the bits a hard reset clears
                    // stay cleared; the bus ID is not among them (53C90 data sheet pages 37, 44).
                    _configuration1 = _heldInReset
                        ? (byte)((_configuration1 & ~(int)Config1Flags.BusIdMask) | (value & (int)Config1Flags.BusIdMask))
                        : value;
                    break;

                case (int)Ncr53C90Register.ClockConversionFactor:
                    if (!_heldInReset)
                    {
                        _clockConversion = (byte)(value & 0x07);
                        _factor = Ncr53C90Timing.Factor(_clockConversion);
                    }

                    break;

                case (int)Ncr53C90Register.TestMode:
                    // 53C90 data sheet page 34: the test register works only in chip test mode.
                    if ((_configuration1 & (byte)Config1Flags.ChipTestEnable) != 0)
                    {
                        _testRegister = (byte)(value & 0x07);
                    }

                    break;

                case RegisterConfiguration2:
                    if (!_heldInReset)
                    {
                        _configuration2 = (byte)(value & _traits.Configuration2Mask);
                        UpdateDmaRequest();
                    }

                    break;

                case RegisterConfiguration3:
                    if (!_heldInReset)
                    {
                        _configuration3 = (byte)(value & _traits.Configuration3Mask);
                        UpdateDmaRequest();
                    }

                    break;

                case RegisterFifoBottom:
                    // 53C94 data sheet page 27: used only for synchronous data in, which this
                    // bus does not have. The byte is kept and has no effect.
                    if (_traits.HasFifoBottomRegister)
                    {
                        _fifoBottomWrite = value;
                    }

                    break;

                default:
                    break;
            }
        }

        /// <summary>
        /// One DMA read cycle: the bottom byte of the FIFO goes to the host.
        /// </summary>
        /// <returns>
        /// The byte.
        /// </returns>
        /// <remarks>
        /// 53C94 data sheet page 14: the FIFO is reached by DACK "and the address bits are ignored".
        /// </remarks>
        public byte DmaRead()
        {
            if (_dmaEnabled && _dmaDirection == DmaDirection.Out)
            {
                // "Direction of DMA transfer is opposite to the direction of the SCSI transfer"
                // (53C94 data sheet page 15, gross error cause 3).
                _interrupts.SetStatus(StatusFlags.GrossError);

                // When the chip sends, the transfer counter counts the DMA cycles: "Data out
                // ... DACK" (53C94 data sheet page 13). That a cycle in the wrong direction is
                // counted as well is in no document; it follows from the counter being clocked
                // by DACK and not by the write strobe.
                _counter.Decrement();
            }

            byte value = _fifo.Pop();
            _busEvent = true;
            UpdateDmaRequest();
            return value;
        }

        /// <summary>
        /// One DMA write cycle: a byte from the host goes on top of the FIFO.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        /// <remarks>
        /// When the chip sends to the bus the transfer counter counts here: "Data out ... DACK"
        /// (53C94 data sheet page 13).
        /// </remarks>
        public void DmaWrite(byte value)
        {
            if (_dmaEnabled)
            {
                if (_dmaDirection == DmaDirection.In)
                {
                    _interrupts.SetStatus(StatusFlags.GrossError);
                }
                else
                {
                    _counter.Decrement();
                }
            }

            if (!_fifo.Push(value))
            {
                _interrupts.SetStatus(StatusFlags.GrossError);
            }

            _busEvent = true;
            UpdateDmaRequest();
        }

        /// <summary>
        /// Tells whether the chip would take a command code in its present state.
        /// </summary>
        /// <param name="command">
        /// The command byte; the DMA bit is ignored.
        /// </param>
        /// <returns>
        /// True when the code exists on this model and its group fits the state of the chip.
        /// </returns>
        public virtual bool CheckValidCommand(byte command)
        {
            return IsLegalCommand((byte)(command & (byte)CommandFlags.CommandMask));
        }

        private byte ReadRegister(int offset, bool peek)
        {
            switch (offset)
            {
                case (int)Ncr53C90Register.TransferCountLSB:
                    return (byte)_counter.Counter;

                case (int)Ncr53C90Register.TransferCountMSB:
                    return (byte)(_counter.Counter >> 8);

                case (int)Ncr53C90Register.FIFO:
                    if (peek)
                    {
                        return _fifo.Bottom;
                    }

                    byte data = _fifo.Pop();
                    _busEvent = true;
                    UpdateDmaRequest();
                    return data;

                case (int)Ncr53C90Register.Command:
                    return _commands.Bottom;

                case (int)Ncr53C90Register.StatusOrDestBusID:
                    return ReadStatus();

                case (int)Ncr53C90Register.InterruptOrTimeout:
                    return peek ? _interrupts.Interrupt : ReadInterrupt();

                case (int)Ncr53C90Register.SequenceStepOrSyncPeriod:
                    return VisibleSequenceStep();

                case (int)Ncr53C90Register.FIFOFlagsOrSyncOffset:
                    return _traits.FifoFlagsShowSequenceStep
                        ? (byte)(_fifo.Count | (VisibleSequenceStep() << 5))
                        : (byte)_fifo.Count;

                case (int)Ncr53C90Register.Configuration1:
                    return _configuration1;

                case RegisterConfiguration2:
                    return _configuration2;

                case RegisterConfiguration3:
                    return _configuration3;

                default:
                    // Reserved addresses. No document says what a read gives; zero here.
                    return 0;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private byte VisibleSequenceStep()
        {
            return _interrupts.Pin ? _interrupts.SequenceStep : _sequenceStep;
        }

        private byte ReadStatus()
        {
            // Bits 2 to 0 follow the MSG, C/D and I/O lines (53C90 data sheet page 31). The
            // 53C94 can hold them from the end of a command until the interrupt register is
            // read (53C94 data sheet page 25, configuration 2 bit 6).
            int value = _phaseLatched ? _latchedPhase : (int)(_bus.ControlRead() & 0x07u);
            value |= _interrupts.StatusLatch;
            if (_counter.TerminalCount)
            {
                value |= (int)StatusFlags.TransferCountZero;
            }

            if (_traits.HasInterruptStatusBit && _interrupts.Pin)
            {
                value |= (int)StatusFlags.InterruptPending;
            }

            return (byte)value;
        }

        private byte ReadInterrupt()
        {
            byte value = _interrupts.Read(out bool wasActive, out bool again);
            if (!wasActive)
            {
                return value;
            }

            _phaseLatched = false;
            _writeLock = false;
            if (_step == Ncr53C90Step.Idle)
            {
                _sequenceStep = 0;
            }

            OnInterruptChanged?.Invoke(false);
            if (again)
            {
                LatchPhase();
                OnInterruptChanged?.Invoke(true);
            }
            else if ((_bus.ControlRead() & (uint)SCSIControl.Reset) != 0 && _resetSeen)
            {
                // 53C90 data sheet page 38: "If the SCSI bus reset is still active when the
                // microprocessor clears the interrupt, a new interrupt will be generated".
                ReportBusReset();
            }

            return value;
        }

        private void WriteFifo(byte value)
        {
            if (_heldInReset || _writeLock)
            {
                return;
            }

            if (!_fifo.Push(value))
            {
                _interrupts.SetStatus(StatusFlags.GrossError);
            }

            _busEvent = true;
            UpdateDmaRequest();
        }

        /// <summary>
        /// Reset level H of the 53C90 data sheet, page 37: the reset input and the reset chip command.
        /// </summary>
        private void HardReset()
        {
            // "Set clock conversion factor to 2"; chip test, parity enable, parity test, SCSI
            // reset interrupt disable and slow cable mode = 0.
            _clockConversion = 2;
            _factor = 2;
            _configuration1 = _traits.ChipResetClearsOwnId ? (byte)0 : (byte)(_configuration1 & (byte)Config1Flags.BusIdMask);

            // 53C90A manual page 22 and 53C94 data sheet pages 25, 26: configuration 2 and 3
            // are all zero after a hardware reset or the reset chip command.
            _configuration2 = 0;
            _configuration3 = 0;
            _testRegister = 0;

            // "Initialize FIFO to empty", "Set synchronous period to 5", "offset to 0".
            _fifo.Flush();
            _synchronousPeriod = 5;
            _synchronousOffset = 0;

            // "Release SCSI RSTO signal".
            _resetPulse = 0;
            _resetSeen = false;

            // "Clear status register bits: transfer complete, parity error, gross error,
            // transfer count zero". The transfer count itself is not touched.
            _counter.ClearTerminalCount();

            // Levels R and D: DMA interface, sequencer, mode bits, command register, SCSI lines.
            _heldInReset = false;
            _writeLock = false;
            _phaseLatched = false;
            _selectionEnabled = false;
            ResetSequencer();
            _commands.Reset();
            _driven = 0;
            _bus.ControlWrite(0, SCSIControl.All);
            _bus.DataWrite(0);

            // "Release interrupt pin", "Clear interrupt register to 0".
            if (_interrupts.Reset())
            {
                OnInterruptChanged?.Invoke(false);
            }

            UpdateDmaRequest();
        }

        /// <summary>
        /// Works out the DMA request output and tells the listener when it changed.
        /// </summary>
        private void UpdateDmaRequest()
        {
            bool want = false;
            if (_dmaEnabled && (_configuration2 & (byte)Config2Flags.TriStateDMARequest) == 0)
            {
                bool burst = _dmaDataPhase && (_configuration3 & (byte)Config3Flags.BurstSize8) != 0;
                if (_dmaDirection == DmaDirection.Out)
                {
                    // The host still owes bytes and the FIFO can take one. In the message out and
                    // command phases of a transfer information command only one byte is asked
                    // for at a time (53C90 data sheet page 43).
                    // 53C94 data sheet page 27, threshold 8: "DREQ is true whenever the top
                    // eight bytes of the FIFO are empty."
                    if (!_counter.TerminalCount)
                    {
                        want = _dmaOneAtATime ? _fifo.IsEmpty
                            : burst ? _fifo.Count <= Ncr53C90Fifo.Depth - 8
                            : !_fifo.IsFull;
                    }
                }
                else if (_dmaDirection == DmaDirection.In)
                {
                    // 53C94 data sheet page 27, threshold 8: the bottom eight bytes are full, or
                    // the transfer has ended (counter zero, or the command is over).
                    want = burst && !_counter.TerminalCount && _step != Ncr53C90Step.Idle
                        ? _fifo.Count >= 8
                        : !_fifo.IsEmpty;
                }
            }

            if (want != _dreq)
            {
                _dreq = want;
                OnDmaRequestChanged?.Invoke(want);
            }
        }

        private void DmaOff()
        {
            _dmaEnabled = false;
            _dmaDirection = DmaDirection.None;
            UpdateDmaRequest();
        }

        private void LatchPhase()
        {
            if ((_configuration2 & (byte)Config2Flags.LatchSCSIPhase) != 0)
            {
                _latchedPhase = (byte)(_bus.ControlRead() & 0x07u);
                _phaseLatched = true;
            }
        }

        /// <summary>
        /// Reports an interrupt with the present sequence step.
        /// </summary>
        /// <param name="bits">
        /// The bits of the interrupt register to set.
        /// </param>
        private void RaiseInterrupt(InterruptFlags bits)
        {
            if (_interrupts.Raise(bits, _sequenceStep))
            {
                LatchPhase();
                OnInterruptChanged?.Invoke(true);
            }
        }
    }
}
