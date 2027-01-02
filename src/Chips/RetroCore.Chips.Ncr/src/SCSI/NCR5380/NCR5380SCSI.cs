//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 5380-53C80 SCSI Interface Chip Design Manual (NCR Microelectronics, SP-1051, 3/86).
//   Page numbers in this file are the printed page numbers of that manual.
//   AMD Data Communication Products 1992, Am53C80A, pages 1-52 to 1-84 (named where used)
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Base;
using RetroCore.Common;

namespace RetroCore.Chips.Ncr.SCSI.NCR5380
{
    /// <summary>
    /// Tells a board that the IRQ pin of the chip changed.
    /// </summary>
    /// <param name="asserted">
    /// True: the chip asks for an interrupt. False: it has stopped asking.
    /// </param>
    public delegate void Ncr5380ScsiInterruptChanged(bool asserted);

    /// <summary>
    /// Tells a board that the DRQ pin of the chip changed.
    /// </summary>
    /// <param name="asserted">
    /// True: the chip asks for one DMA cycle. False: it has stopped asking.
    /// </param>
    public delegate void Ncr5380ScsiDmaRequestChanged(bool asserted);

    /// <summary>
    /// NCR 5380 SCSI interface chip on a SCSI bus: eight register addresses, a latch for every
    /// bus line, and hardware help for arbitration, selection, the DMA handshake, parity and
    /// bus monitoring (design manual, page 18).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The chip is made of small parts, each with one job: <c>Ncr5380LineDrivers</c> (which bus
    /// lines the chip pulls true), <c>Ncr5380Arbitration</c> (wait for a free bus, AIP and LA),
    /// <c>Ncr5380Dma</c> (the REQ/ACK handshake of DMA mode and the pins DRQ, DACK, EOP and
    /// READY), <c>Ncr5380Interrupts</c> (the interrupt latch) and <c>Ncr5380Parity</c>. This
    /// class holds the registers and lets the parts look at the bus.
    /// </para>
    /// <para>
    /// The chip works as its gates do: after every change of an input (a register write, a bus
    /// line, a DMA pin, a clock that ends a wait) it looks at all its conditions again and again
    /// until nothing changes any more.
    /// </para>
    /// <para>
    /// A board connects the pins: <see cref="OnInterrupt"/> is IRQ, <see cref="OnDataRequest"/>
    /// and <see cref="DrqAsserted"/> are DRQ, <see cref="ReadyAsserted"/> is READY,
    /// <see cref="DmaRead"/> and <see cref="DmaWrite"/> are a DMA cycle (DACK with the read or
    /// write strobe), <see cref="SetDack"/> holds DACK for block mode, <see cref="SetEop"/> is
    /// EOP and <see cref="Reset"/> is the RESET pin.
    /// </para>
    /// <para>
    /// The chip holds its place on the bus as a part (<c>ScsiChipConnection</c>). It is stepped by
    /// the bus it sits on, so it is not registered with the scheduler as well. With the waits at
    /// zero it never needs a clock by itself.
    /// </para>
    /// </remarks>
    [Chip(40_000_000,
        Name = "NCR 5380 (SCSI)",
        Description = "First-generation register-oriented SCSI controller on a SCSI bus, for Sun-3 / Mac / Apple II host adapters",
        Manufacturer = "NCR Corporation",
        PartNumber = "NCR5380",
        Year = 1981)]
    [ChipRegisterMap(typeof(Ncr5380Register))]
    public class NCR5380SCSI : ChipBase, IMemoryDevice, IScsiBusChip
    {
        /// <summary>
        /// Number of register addresses of the chip.
        /// </summary>
        public const uint Window = 8;

        // The three phase lines have the same bit numbers on the bus and in the Target Command
        // register: I/O is bit 0, C/D bit 1, MSG bit 2.
        private const uint PhaseLines = (uint)(SCSIControl.Input | SCSIControl.Control | SCSIControl.Message);

        // Bits of Initiator Command that are stored and read back as written: ASSERT RST and the
        // five line bits (page 11). Bit 6 and bit 5 read as AIP and LA.
        private const byte StoredInitiatorBits = 0x9F;

        // "the lower 6 bits of the Initiator Command Register are reset" at a loss of BSY
        // (page 13): what is left of the stored bits is ASSERT RST.
        private const byte KeptAtLossOfBusy = 0x80;

        // The four bits of Target Command that exist for writing (page 14).
        private const byte StoredTargetBits = 0x0F;

        // A look at the conditions that never comes to rest means the logic runs in a circle.
        private const int SettleLimit = 100_000;

        private readonly Ncr5380LineDrivers _drivers = new Ncr5380LineDrivers();
        private readonly Ncr5380Arbitration _arbitration = new Ncr5380Arbitration();
        private readonly Ncr5380Dma _dma = new Ncr5380Dma();
        private readonly Ncr5380Interrupts _interrupts = new Ncr5380Interrupts();
        private readonly Ncr5380Clock _clock = new Ncr5380Clock();
        private readonly Ncr5380VariantTraits _traits;

        // The place of the chip on its bus: its lines, and the calls of the bus.
        private readonly ScsiChipConnection _scsi;
        private Ncr5380Timing _timing;

        // The registers a program writes.
        private byte _outputData;
        private byte _initiatorCommand;
        private bool _testMode;
        private byte _mode;
        private byte _targetCommand;
        private byte _selectEnable;

        // Status latches.
        private bool _parityError;
        private bool _busyError;

        // The control lines of the bus as last seen, and the edges not yet acted on.
        private uint _bus;
        private bool _resetSeen;
        private bool _mismatchSeen;

        // The selection condition held at the last look, so that it interrupts once.
        private bool _selectionSeen;

        private Ncr5380Wait _busyWait;
        private Ncr5380Wait _selectionWait;
        private Ncr5380Wait _resetReleaseWait;

        // The inputs of the line drivers at the last look; see Drive. No real set of inputs has
        // all bits set.
        private ulong _driverInputs = ulong.MaxValue;

        // The chip has changed a control line and has not looked at the bus since.
        private bool _sampleDue;

        // Looks since the last call from outside began, or since the last byte went over the
        // bus. A board that answers DRQ inside the chip's event and a target that answers ACK at
        // once can move a whole block inside one call; every byte of it that the other device
        // took or gave starts the count again, so only a circle that moves nothing runs into
        // the limit.
        private int _looks;

        private bool _settling;
        private bool _settleAgain;

        // Clock calls until the soonest running wait is over; the largest number when none runs.
        // Waits start and stop only while the chip looks at its conditions, so the number is
        // worked out at the end of every look and counted down by the clocks between.
        private long _untilStep = Ncr5380Clock.Never;

        private uint _startAddress;
        private uint _endAddress;
        private NCR5380Trace _trace;

        /// <summary>
        /// Raised when the IRQ pin changes. True means the chip asks for an interrupt.
        /// </summary>
        public event Ncr5380ScsiInterruptChanged? OnInterrupt;

        /// <summary>
        /// Raised when the DRQ pin changes. True means the chip asks for one DMA cycle.
        /// </summary>
        public event Ncr5380ScsiDmaRequestChanged? OnDataRequest;

        /// <summary>
        /// Makes the chip and puts it on a SCSI bus.
        /// </summary>
        /// <param name="bus">
        /// The bus.
        /// </param>
        /// <param name="controllerId">
        /// SCSI ID of the board, 0 to 7. The chip does not use it: a program writes its own ID
        /// bit to Output Data and to Select Enable (pages 13 and 15).
        /// </param>
        /// <param name="clockSpeed">
        /// Clocks per second at which the board steps the bus; 0 when the board has no fixed
        /// rate. Used only to turn the times of the manual into clocks.
        /// </param>
        /// <param name="variant">
        /// The part. The NCR 5380 when left out.
        /// </param>
        /// <param name="startAddress">
        /// Address of register 0 when the chip is mapped into memory by itself.
        /// </param>
        public NCR5380SCSI(SCSIBus bus, byte controllerId, int clockSpeed, Ncr5380Variant variant = Ncr5380Variant.Ncr5380, uint startAddress = 0)
        {
            _scsi = new ScsiChipConnection(bus ?? throw new ArgumentNullException(nameof(bus)), controllerId, clockSpeed, this);
            Name = "NCR5380";
            Variant = variant;
            _traits = Ncr5380VariantTraits.Of(variant);
            _timing = Ncr5380Timing.ForChip(clockSpeed);
            _startAddress = startAddress;
            _endAddress = startAddress + Window - 1;
            WatchBus();
        }

        /// <summary>
        /// Gets the part this chip is.
        /// </summary>
        public Ncr5380Variant Variant { get; }

        /// <summary>
        /// Gets or sets the waits of the chip. Set it before the machine runs.
        /// </summary>
        public Ncr5380Timing Timing
        {
            get => _timing;
            set => _timing = value ?? throw new ArgumentNullException(nameof(value));
        }

        /// <summary>
        /// Gets or sets the parity line of the bus. Without one the chip reads DBP as false,
        /// drives no parity and checks none.
        /// </summary>
        public INcr5380ParityLine? ParityLine { get; set; }

        /// <summary>
        /// Gets or sets the kinds of log lines the chip writes.
        /// </summary>
        public NCR5380Trace Trace
        {
            get => _trace;
            set
            {
                _trace = value;

                // The bus package writes a line only for the kinds its filter lets through.
                SCSIDevice.LogMask filter = 0;
                if ((value & NCR5380Trace.Registers) != 0) filter |= SCSIDevice.LogMask.Register;
                if ((value & NCR5380Trace.DmaData) != 0) filter |= SCSIDevice.LogMask.Data;
                if ((value & NCR5380Trace.Interrupts) != 0) filter |= SCSIDevice.LogMask.Interrupt;
                if ((value & (NCR5380Trace.BusSignals | NCR5380Trace.Phases | NCR5380Trace.Errors)) != 0) filter |= SCSIDevice.LogMask.Control;
                _scsi.SetLogFilter(filter);
            }
        }

        /// <inheritdoc />
        public uint StartAddress => _startAddress;

        /// <inheritdoc />
        public uint EndAddress => _endAddress;

        /// <inheritdoc />
        public uint Size => _endAddress - _startAddress + 1;

        /// <inheritdoc />
        public ushort MemoryType { get; set; }

        /// <summary>
        /// Gets a value indicating whether the DMA MODE bit of the Mode register is set.
        /// </summary>
        public bool IsDmaModeActive => (_mode & (byte)Ncr5380ModeBits.DmaMode) != 0;

        /// <summary>
        /// Gets the level of the DRQ pin: true while the chip asks for a DMA cycle.
        /// </summary>
        public bool DrqAsserted => _dma.DataRequest;

        /// <summary>
        /// Gets the level of the READY pin: true while the chip is ready for the next byte of a
        /// block mode transfer (pages 7 and 24).
        /// </summary>
        public bool ReadyAsserted => _dma.Ready;

        /// <summary>
        /// Gets or sets the call that wakes a sleeping board. The chip makes it first in every
        /// register access, DMA cycle, pin change and reset.
        /// </summary>
        public DeviceWake? HostWake { get; set; }

        /// <summary>
        /// Moves the chip's eight addresses.
        /// </summary>
        /// <param name="startAddress">
        /// Address of register 0.
        /// </param>
        /// <param name="endAddress">
        /// Last address of the chip.
        /// </param>
        public void SetAddressRange(uint startAddress, uint endAddress)
        {
            _startAddress = startAddress;
            _endAddress = endAddress;
            OnAddressesChanged();
        }

        /// <inheritdoc />
        public bool IsMappedAddress(uint address)
        {
            return address >= _startAddress && address <= _endAddress;
        }

        /// <inheritdoc />
        public byte ReadByte(uint address)
        {
            return ReadRegister((byte)((address - _startAddress) & (Window - 1)), false);
        }

        /// <inheritdoc />
        public override byte PeekByte(uint address)
        {
            return ReadRegister((byte)((address - _startAddress) & (Window - 1)), true);
        }

        /// <inheritdoc />
        public void WriteByte(uint address, byte value)
        {
            WriteRegister((byte)((address - _startAddress) & (Window - 1)), value);
        }

        /// <summary>
        /// The RESET pin: "all internal logic and control registers are cleared. This is a chip reset only
        /// and does not create an SCSI bus reset condition" (page 23).
        /// </summary>
        /// <remarks>
        /// The interrupt latch is cleared too (page 19).
        /// </remarks>
        public override void Reset()
        {
            HostWake?.Invoke();
            ClearLogic();
            _initiatorCommand = 0;
            _testMode = false;
            _resetSeen = false;
            _resetReleaseWait.Running = false;
            SetInterrupt(false);
            Settle();
        }

        /// <summary>
        /// One clock of a scheduler. A board that steps the bus does not call this as well.
        /// </summary>
        public override void Tick()
        {
            Advance(1);
        }

        /// <summary>
        /// Clocks of a scheduler. A board that steps the bus does not call this as well.
        /// </summary>
        /// <param name="tick">
        /// The tick. Its clock count is the number of clocks to run; a tick that carries none
        /// counts as one clock.
        /// </param>
        public override void Clock(in SchedulerTick tick)
        {
            Advance(tick.Clocks < 1 ? 1 : tick.Clocks);
        }

        /// <summary>
        /// Reads a register as a program does.
        /// </summary>
        /// <param name="reg">
        /// Register address, 0 to 7.
        /// </param>
        /// <returns>
        /// The byte read.
        /// </returns>
        public byte ReadRegister(byte reg)
        {
            return ReadRegister(reg, false);
        }

        /// <summary>
        /// Reads a register.
        /// </summary>
        /// <param name="reg">
        /// Register address, 0 to 7.
        /// </param>
        /// <param name="peek">
        /// True for a look that changes nothing: no interrupt is cleared and no parity is
        /// checked.
        /// </param>
        /// <returns>
        /// The byte read.
        /// </returns>
        public byte ReadRegister(byte reg, bool peek)
        {
            if (!peek) HostWake?.Invoke();
            byte value;
            switch (reg & 7)
            {
                case 0:
                    value = ReadCurrentData(peek);
                    break;
                case 1:
                    value = ReadInitiatorCommand();
                    break;
                case 2:
                    value = _mode;
                    break;
                case 3:
                    value = ReadTargetCommand();
                    break;
                case 4:
                    value = ReadBusStatus();
                    break;
                case 5:
                    value = ReadBusAndStatus();
                    break;
                case 6:
                    value = _dma.InputData;
                    break;
                default:
                    value = ReadResetParityInterrupts(peek);
                    break;
            }
            if (!peek && Traces(NCR5380Trace.Registers))
            {
                _scsi.LogMasked(SCSIDevice.LogMask.Register, $"NCR5380 read register {reg & 7} = {value:X2}h");
            }
            return value;
        }

        /// <summary>
        /// Writes a register as a program does.
        /// </summary>
        /// <param name="reg">
        /// Register address, 0 to 7.
        /// </param>
        /// <param name="data">
        /// The byte written.
        /// </param>
        public void WriteRegister(byte reg, byte data)
        {
            HostWake?.Invoke();
            if (Traces(NCR5380Trace.Registers))
            {
                _scsi.LogMasked(SCSIDevice.LogMask.Register, $"NCR5380 write register {reg & 7} = {data:X2}h");
            }
            switch (reg & 7)
            {
                case 0:
                    _outputData = data;
                    break;
                case 1:
                    WriteInitiatorCommand(data);
                    break;
                case 2:
                    WriteMode(data);
                    break;
                case 3:
                    _targetCommand = (byte)(data & StoredTargetBits);
                    break;
                case 4:
                    _selectEnable = data;
                    break;
                case 5:
                    StartDma(Ncr5380DmaDirection.Send);
                    break;
                case 6:
                    StartDma(Ncr5380DmaDirection.TargetReceive);
                    break;
                default:
                    StartDma(Ncr5380DmaDirection.InitiatorReceive);
                    break;
            }
            Settle();
        }

        /// <summary>
        /// One DMA read cycle: DACK with the read strobe. It gives the Input Data register,
        /// whatever the address lines say (page 6).
        /// </summary>
        /// <remarks>
        /// When DACK is not already held by <see cref="SetDack"/>, the call is the whole cycle:
        /// DACK true, strobe, DACK false.
        /// </remarks>
        /// <returns>
        /// The byte in Input Data.
        /// </returns>
        public byte DmaRead()
        {
            HostWake?.Invoke();
            bool held = _dma.Dack;
            if (!held) SetDataRequestPin(_dma.AssertDack());
            RecogniseEop(_dma.Strobe(false, (_mode & (byte)Ncr5380ModeBits.DmaMode) != 0, in _traits));
            byte value = _dma.InputData;
            _dma.EndStrobe((_mode & (byte)Ncr5380ModeBits.BlockModeDma) != 0);
            if (!held) _dma.ReleaseDack();
            if (_trace != 0 && Traces(NCR5380Trace.DmaData))
            {
                _scsi.LogMasked(SCSIDevice.LogMask.Data, $"NCR5380 DMA read {value:X2}h");
            }
            Settle();
            return value;
        }

        /// <summary>
        /// One DMA write cycle: DACK with the write strobe. It loads the Output Data register,
        /// whatever the address lines say (page 6).
        /// </summary>
        /// <remarks>
        /// When DACK is not already held by <see cref="SetDack"/>, the call is the whole cycle:
        /// DACK true, strobe, DACK false.
        /// </remarks>
        /// <param name="value">
        /// The byte for Output Data.
        /// </param>
        public void DmaWrite(byte value)
        {
            HostWake?.Invoke();
            if (_trace != 0 && Traces(NCR5380Trace.DmaData))
            {
                _scsi.LogMasked(SCSIDevice.LogMask.Data, $"NCR5380 DMA write {value:X2}h");
            }
            bool held = _dma.Dack;
            if (!held) SetDataRequestPin(_dma.AssertDack());
            _outputData = value;
            RecogniseEop(_dma.Strobe(true, (_mode & (byte)Ncr5380ModeBits.DmaMode) != 0, in _traits));
            _dma.EndStrobe((_mode & (byte)Ncr5380ModeBits.BlockModeDma) != 0);
            if (!held) _dma.ReleaseDack();
            Settle();
        }

        /// <summary>
        /// The DACK pin, for a DMA controller that holds it over many bytes (block mode,
        /// page 24). A board that gives one cycle per byte needs only <see cref="DmaRead"/> and
        /// <see cref="DmaWrite"/>.
        /// </summary>
        /// <param name="asserted">
        /// True: DACK goes true, which takes DRQ away. False: DACK goes false.
        /// </param>
        public void SetDack(bool asserted)
        {
            HostWake?.Invoke();
            if (asserted == _dma.Dack) return;
            if (asserted)
            {
                SetDataRequestPin(_dma.AssertDack());
                EopWithoutStrobe();
            }
            else
            {
                _dma.ReleaseDack();
            }
            Settle();
        }

        /// <summary>
        /// The EOP pin. It counts only while it is true together with DACK and a strobe, so a
        /// board sets it true before the DMA cycle of the last byte and false after it (page 20).
        /// </summary>
        /// <param name="asserted">
        /// True: EOP is true. False: EOP is false.
        /// </param>
        public void SetEop(bool asserted)
        {
            HostWake?.Invoke();
            _dma.Eop = asserted;
            if (asserted) EopWithoutStrobe();
            Settle();
        }

        /// <summary>
        /// Sets the chip back as the RESET pin does. Boards call it when the machine is reset.
        /// </summary>
        public void DeviceReset()
        {
            Reset();
        }

        /// <summary>
        /// Called once after the chip is made: the chip starts to watch the bus.
        /// </summary>
        public void DeviceStart()
        {
            WatchBus();
            Sample();
        }

        /// <summary>
        /// Called by the bus when another device has changed a control line.
        /// </summary>
        void IScsiBusChip.LinesChanged()
        {
            Sample();
            Settle();
        }

        /// <summary>
        /// Gives the clock calls until the chip does something by itself: the soonest of its
        /// running waits, or never.
        /// </summary>
        /// <returns>
        /// The number of clock calls, counting the one that does the work; the largest number
        /// when no wait runs.
        /// </returns>
        long IScsiBusChip.ClocksUntilStep()
        {
            return _untilStep;
        }

        /// <inheritdoc />
        void IScsiBusChip.SkipClocks(long clocks) => SkipClocks(clocks);

        /// <inheritdoc />
        void IScsiBusChip.Clock() => Clock();

        /// <summary>
        /// Lets clocks go by in which no wait ends.
        /// </summary>
        /// <param name="clocks">
        /// Number of clocks, less than <see cref="IScsiBusChip.ClocksUntilStep"/> gives.
        /// </param>
        private void SkipClocks(long clocks)
        {
            if (_untilStep == Ncr5380Clock.Never) return;
            _clock.Now += clocks;
            _untilStep -= clocks;
        }

        /// <summary>
        /// One clock of the bus. The chip acts when a wait is over; a chip with no running wait
        /// has nothing to do in a clock.
        /// </summary>
        private void Clock()
        {
            if (_untilStep == Ncr5380Clock.Never) return;
            _clock.Now++;
            if (--_untilStep > 0) return;
            Settle();
        }

        // Runs a number of clocks: sleeps over those in which no wait ends.
        private void Advance(long clocks)
        {
            while (clocks > 0)
            {
                long until = _untilStep;
                if (until > clocks)
                {
                    SkipClocks(clocks);
                    return;
                }
                if (until > 1) SkipClocks(until - 1);
                Clock();
                clocks -= until;
            }
        }

        // Tells whether a line of this kind is to be written: its kind is switched on and the log
        // goes somewhere. The text of a line is built only after this says yes.
        private bool Traces(NCR5380Trace kind)
        {
            return (_trace & kind) != 0 && Logger.GetDestination() != Logger.LogDestination.Disabled;
        }

        // The chip watches every control line: each of them feeds a status bit or a condition.
        private void WatchBus()
        {
            _scsi.ControlWait(SCSIControl.All, SCSIControl.All);
        }

        // Address 0, read: "allows the microprocessor to read the active SCSI data bus ... If
        // parity checking is enabled, the SCSI bus parity is checked at the beginning of the read
        // cycle" (page 10).
        private byte ReadCurrentData(bool peek)
        {
            byte data = _scsi.DataRead();
            if (!peek && CheckParity(data)) Settle();
            return data;
        }

        // Address 1, read (page 11): the stored bits, AIP in bit 6, LA in bit 5.
        private byte ReadInitiatorCommand()
        {
            int value = _initiatorCommand;
            if (_arbitration.InProgress) value |= (int)Ncr5380InitiatorCommandBits.ArbitrationOrTest;
            if (_arbitration.Lost) value |= (int)Ncr5380InitiatorCommandBits.LostArbitration;
            return (byte)value;
        }

        // Address 3, read (page 14): the four stored bits; bit 7 is LAST BYTE SENT on the parts
        // that have it (page 54).
        private byte ReadTargetCommand()
        {
            int value = _targetCommand;
            if (_traits.HasLastByteSent && _dma.LastByteSent) value |= (int)Ncr5380TargetCommandBits.LastByteSent;
            return (byte)value;
        }

        // Address 4, read (page 15): the control lines as they are now, not latched.
        private byte ReadBusStatus()
        {
            uint bus = _scsi.ControlRead();
            int value = 0;
            if ((bus & (uint)SCSIControl.Reset) != 0) value |= (int)Ncr5380BusStatusBits.Reset;
            if ((bus & (uint)SCSIControl.Busy) != 0) value |= (int)Ncr5380BusStatusBits.Busy;
            if ((bus & (uint)SCSIControl.Request) != 0) value |= (int)Ncr5380BusStatusBits.Request;
            if ((bus & (uint)SCSIControl.Message) != 0) value |= (int)Ncr5380BusStatusBits.Message;
            if ((bus & (uint)SCSIControl.Control) != 0) value |= (int)Ncr5380BusStatusBits.ControlData;
            if ((bus & (uint)SCSIControl.Input) != 0) value |= (int)Ncr5380BusStatusBits.InputOutput;
            if ((bus & (uint)SCSIControl.Select) != 0) value |= (int)Ncr5380BusStatusBits.Select;
            INcr5380ParityLine? parity = ParityLine;
            if (parity != null && parity.Asserted) value |= (int)Ncr5380BusStatusBits.Parity;
            return (byte)value;
        }

        // Address 5, read (pages 15 and 16).
        private byte ReadBusAndStatus()
        {
            uint bus = _scsi.ControlRead();
            int value = 0;
            if (_dma.EndOfDma) value |= (int)Ncr5380BusAndStatusBits.EndOfDma;
            if (_dma.DataRequest) value |= (int)Ncr5380BusAndStatusBits.DmaRequest;
            if (_parityError) value |= (int)Ncr5380BusAndStatusBits.ParityError;
            if (_interrupts.Active) value |= (int)Ncr5380BusAndStatusBits.InterruptRequest;
            if (Ncr5380LineDrivers.PhaseMatches(bus, _targetCommand)) value |= (int)Ncr5380BusAndStatusBits.PhaseMatch;
            if (_busyError) value |= (int)Ncr5380BusAndStatusBits.BusyError;
            if ((bus & (uint)SCSIControl.Attention) != 0) value |= (int)Ncr5380BusAndStatusBits.Attention;
            if ((bus & (uint)SCSIControl.Acknowledge) != 0) value |= (int)Ncr5380BusAndStatusBits.Acknowledge;
            return (byte)value;
        }

        // Address 7, read: "resets the PARITY ERROR bit, the INTERRUPT REQUEST bit and the BUSY
        // ERROR bit" (page 17). The manual gives the byte read no meaning; it is 0 here.
        private byte ReadResetParityInterrupts(bool peek)
        {
            if (peek) return 0;
            _parityError = false;
            _busyError = false;
            SetInterrupt(false);
            Settle();
            return 0;
        }

        // Address 1, write (pages 11 and 12).
        private void WriteInitiatorCommand(byte data)
        {
            _testMode = (data & (byte)Ncr5380InitiatorCommandBits.ArbitrationOrTest) != 0;
            if ((data & (byte)Ncr5380InitiatorCommandBits.AssertRst) != 0)
            {
                // "After this bit is set (1), IRQ goes active and all internal logic and control
                // registers are reset (except for the interrupt latch and the ASSERT RST bit)"
                // (page 12). The other bits of the same byte go with the registers.
                ClearLogic();
                _testMode = false;
                _initiatorCommand = (byte)Ncr5380InitiatorCommandBits.AssertRst;
                RaiseInterrupt(Ncr5380InterruptCause.BusReset);
                return;
            }
            _initiatorCommand = (byte)(data & StoredInitiatorBits);
        }

        // Address 2, write (pages 13 and 14).
        private void WriteMode(byte data)
        {
            byte before = _mode;
            const byte DmaMode = (byte)Ncr5380ModeBits.DmaMode;

            // "Note: BSY must be active in order to set the DMA Mode bit" (page 14).
            if ((data & DmaMode) != 0 && (before & DmaMode) == 0 && (_scsi.ControlRead() & (uint)SCSIControl.Busy) == 0)
            {
                data &= unchecked((byte)~DmaMode);
            }
            _mode = data;

            // "Any DMA transfer may be stopped by writing a zero into this bit location"
            // (page 14).
            if ((before & DmaMode) != 0 && (data & DmaMode) == 0) StopDma();
        }

        // Addresses 5, 6 and 7, write (pages 16 and 17). "The DMA MODE bit must be set prior to
        // writing this register." What a write without DMA MODE does is in no document; it does
        // nothing here.
        private void StartDma(Ncr5380DmaDirection direction)
        {
            if (!IsDmaModeActive) return;
            _dma.Start(direction);
            if (Traces(NCR5380Trace.Phases))
            {
                _scsi.LogMasked(SCSIDevice.LogMask.Control, $"NCR5380 start DMA {direction}");
            }
        }

        private void StopDma()
        {
            SetDataRequestPin(_dma.Stop());
        }

        // EOP was recognised in a DMA cycle: "will optionally generate an interrupt if ENABLE EOP
        // INTERRUPT bit is true" (page 20).
        private void RecogniseEop(bool recognised)
        {
            if (!recognised) return;
            if ((_mode & (byte)Ncr5380ModeBits.EopInterrupt) != 0) RaiseInterrupt(Ncr5380InterruptCause.EndOfDma);
        }

        // EOP and DACK true without a strobe: "if IOR or IOW is not active an interrupt will be
        // generated, but the DMA activity will continue" (page 25). END OF DMA is not set
        // (page 20). The manual does not say whether this interrupt needs ENABLE EOP INTERRUPT;
        // it is asked for here, as for the recognised EOP.
        private void EopWithoutStrobe()
        {
            if (!_dma.Eop || !_dma.Dack || !IsDmaModeActive) return;
            if ((_mode & (byte)Ncr5380ModeBits.EopInterrupt) != 0) RaiseInterrupt(Ncr5380InterruptCause.EndOfDma);
        }

        // Clears "all internal logic and control registers" (page 23). The caller keeps what its
        // kind of reset keeps: the ASSERT RST bit and the interrupt latch.
        private void ClearLogic()
        {
            _outputData = 0;
            _mode = 0;
            _targetCommand = 0;
            _selectEnable = 0;
            _parityError = false;
            _busyError = false;
            _mismatchSeen = false;
            _selectionSeen = false;
            _busyWait.Running = false;
            _selectionWait.Running = false;
            _arbitration.Clear();
            StopDma();
            _dma.InputData = 0;
        }

        // Reads the control lines and keeps the edges the chip acts on.
        private void Sample()
        {
            _sampleDue = false;
            uint now = _scsi.ControlRead();
            uint rose = now & ~_bus;
            _bus = now;

            // "The NCR 5380 generates an interrupt when the RST signal transitions to true"
            // (page 21). RST from the chip's own ASSERT RST bit is dealt with at the write.
            if ((rose & (uint)SCSIControl.Reset) != 0 && (_drivers.Control & (uint)SCSIControl.Reset) == 0) _resetSeen = true;

            // "If the DMA MODE bit is active and a phase mismatch occurs when REQ transitions
            // from false to true, an interrupt (IRQ) is generated" (page 22).
            if ((rose & (uint)SCSIControl.Request) != 0 && (_mode & (byte)Ncr5380ModeBits.DmaMode) != 0 && (now & PhaseLines) != (_targetCommand & PhaseLines)) _mismatchSeen = true;
        }

        // Looks at every condition until nothing changes any more. A call that comes in while a
        // look is running (the bus tells the chip of an answer to its own line change, or a
        // board moves a byte from inside a pin event) only asks for one more look.
        private void Settle()
        {
            if (_settling)
            {
                _settleAgain = true;
                return;
            }
            _settling = true;
            Sample();
            _looks = 0;
            do
            {
                if (++_looks > SettleLimit)
                {
                    _settling = false;
                    throw new InvalidOperationException("NCR 5380: the chip logic does not come to rest.");
                }
                _settleAgain = false;
                _clock.NextDue = Ncr5380Clock.Never;

                // The lines are read again only after the chip changed one itself: the bus tells
                // the chip of every change another device makes, but not of its own.
                if (_sampleDue) Sample();
                bool changed = Step();
                Drive();
                if (changed) _settleAgain = true;
            }
            while (_settleAgain);

            // Every wait that still runs was asked in the last look and has put its end in.
            _untilStep = _clock.NextDue == Ncr5380Clock.Never ? Ncr5380Clock.Never : _clock.NextDue - _clock.Now;
            _settling = false;
        }

        // One look at all conditions. Returns true when a latch changed.
        private bool Step()
        {
            bool changed = false;

            // SCSI bus reset received (page 23): "an IRQ interrupt is generated and a chip reset
            // is performed. All internal logic and registers are cleared, except for the IRQ
            // interrupt latch and the ASSERT RST bit".
            if (_resetSeen)
            {
                _resetSeen = false;
                byte keptReset = (byte)(_initiatorCommand & (byte)Ncr5380InitiatorCommandBits.AssertRst);
                bool wasDriving = _drivers.Control != 0 || _drivers.DataOn;
                ClearLogic();
                _initiatorCommand = keptReset;
                _testMode = false;

                // "The device releases all bus signals within a bus clear delay (800 nsec)"
                // (page 21).
                if (wasDriving && _timing.BusClearFromRst > 0)
                {
                    _resetReleaseWait.Running = true;
                    _resetReleaseWait.DueAt = _clock.Now + _timing.BusClearFromRst;
                }
                RaiseInterrupt(Ncr5380InterruptCause.BusReset);
                changed = true;
            }

            if (_mismatchSeen)
            {
                _mismatchSeen = false;
                RaiseInterrupt(Ncr5380InterruptCause.PhaseMismatch);
            }

            uint bus = _bus;
            bool busy = (bus & (uint)SCSIControl.Busy) != 0;
            bool select = (bus & (uint)SCSIControl.Select) != 0;

            // Loss of BSY (pages 13, 16 and 22): "This level-sensitive latch is set whenever the
            // MONITOR BUSY bit is true and BSY is false", after a bus settle delay.
            bool monitorBusy = (_mode & (byte)Ncr5380ModeBits.MonitorBusy) != 0;
            if ((monitorBusy || _busyWait.Running) && _busyWait.Due(monitorBusy && !busy && !_busyError, _timing.BusSettle, _clock))
            {
                _busyError = true;
                _initiatorCommand &= KeptAtLossOfBusy;
                _mode &= unchecked((byte)~(byte)Ncr5380ModeBits.DmaMode);
                StopDma();
                if (Traces(NCR5380Trace.Errors))
                {
                    _scsi.LogMasked(SCSIDevice.LogMask.Control, $"NCR5380 loss of BSY");
                }
                RaiseInterrupt(Ncr5380InterruptCause.LossOfBusy);
                changed = true;
            }

            // Selection or reselection (pages 15 and 19): SEL true, BSY false for a bus settle
            // delay, and a data line that is set in Select Enable. The chip also sees its own
            // SEL and data lines here, as its pins do.
            bool selection = select && !busy && _selectEnable != 0 && (_scsi.DataRead() & _selectEnable) != 0;
            if (!selection) _selectionSeen = false;
            if ((selection || _selectionWait.Running) && _selectionWait.Due(selection && !_selectionSeen, _timing.BusSettle, _clock))
            {
                _selectionSeen = true;

                // "If the ENABLE PARITY CHECKING bit is active, parity will be checked during
                // selection" (page 15).
                CheckParity(_scsi.DataRead());
                if (Traces(NCR5380Trace.Phases))
                {
                    _scsi.LogMasked(SCSIDevice.LogMask.Control, $"NCR5380 selected");
                }
                RaiseInterrupt(Ncr5380InterruptCause.Selection);
                changed = true;
            }

            // The bus-free filter of the arbitration logic (page 18) sees BSY and SEL all the
            // time, whatever the ARBITRATE bit says.
            _arbitration.Filter(!busy && !select, _timing, _clock);

            // The arbitration logic is looked at only while ARBITRATE is set or something of an
            // arbitration is left to clear.
            bool arbitrate = (_mode & (byte)Ncr5380ModeBits.Arbitrate) != 0;
            if (arbitrate || _arbitration.Active)
            {
                bool ownSelect = (_drivers.Control & (uint)SCSIControl.Select) != 0;
                if (_arbitration.Step(arbitrate, select, ownSelect, _timing, _clock)) changed = true;
            }

            if (_dma.Direction != Ncr5380DmaDirection.None)
            {
                Ncr5380DmaResult result = _dma.Step(
                    (_mode & (byte)Ncr5380ModeBits.Target) != 0,
                    (_mode & (byte)Ncr5380ModeBits.BlockModeDma) != 0,
                    (bus & (uint)SCSIControl.Request) != 0,
                    (bus & (uint)SCSIControl.Acknowledge) != 0,
                    (bus & PhaseLines) == (_targetCommand & PhaseLines),
                    _timing,
                    _clock,
                    in _traits);

                // The handshake took a byte: Input Data is loaded from the data lines at that
                // moment (page 11), and the parity of the byte is checked.
                if ((result & Ncr5380DmaResult.Latched) != 0)
                {
                    _dma.InputData = _scsi.DataRead();
                    if ((_mode & (byte)Ncr5380ModeBits.CheckParity) != 0) CheckParity(_dma.InputData);
                }
                if ((result & (Ncr5380DmaResult.Latched | Ncr5380DmaResult.Sent)) != 0) _looks = 0;
                if ((result & Ncr5380DmaResult.Changed) != 0) changed = true;

                // The lines go out before the board hears of the request: a board that answers
                // DRQ at once must find ACK or REQ already on the bus.
                if ((result & Ncr5380DmaResult.RequestRaised) != 0)
                {
                    Drive();
                    OnDataRequest?.Invoke(true);
                }
            }
            return changed;
        }

        // Puts the lines the registers and the automatic signals ask for on the bus.
        private void Drive()
        {
            // After RST the chip may hold its lines for the bus clear delay (page 21).
            if (_resetReleaseWait.Running)
            {
                if (_clock.Now < _resetReleaseWait.DueAt)
                {
                    if (_resetReleaseWait.DueAt < _clock.NextDue) _clock.NextDue = _resetReleaseWait.DueAt;
                    return;
                }
                _resetReleaseWait.Running = false;
            }

            bool targetMode = (_mode & (byte)Ncr5380ModeBits.Target) != 0;

            // "An unexpected loss of BSY will disable any SCSI outputs" (page 16).
            bool outputsOff = _testMode || _busyError;

            // Everything the drivers depend on, in one number. While it is the same as at the
            // last look, the drivers are the same too and need not be worked out again.
            ulong inputs = _initiatorCommand
                | ((ulong)_targetCommand << 8)
                | ((ulong)_outputData << 16)
                | ((ulong)(_bus & PhaseLines) << 24)
                | (targetMode ? 1UL << 32 : 0)
                | (outputsOff ? 1UL << 33 : 0)
                | (_arbitration.DrivesBus ? 1UL << 34 : 0)
                | (_dma.Acknowledge ? 1UL << 35 : 0)
                | (_dma.Request ? 1UL << 36 : 0);
            if (inputs == _driverInputs) return;
            _driverInputs = inputs;
            uint control = Ncr5380LineDrivers.ControlLines(
                _initiatorCommand,
                _targetCommand,
                targetMode,
                _arbitration.DrivesBus,
                _dma.Acknowledge,
                _dma.Request,
                outputsOff);
            bool dataOn = Ncr5380LineDrivers.DataDriversOn(_initiatorCommand, _targetCommand, targetMode, _arbitration.DrivesBus, _bus, outputsOff);
            byte data = dataOn ? _outputData : (byte)0;

            // Data first: a device that is told of ACK or REQ reads the data lines in that call.
            if (dataOn != _drivers.DataOn || data != _drivers.Data)
            {
                _drivers.DataOn = dataOn;
                _drivers.Data = data;
                _scsi.DataWrite(data);

                // "Parity is also generated and asserted on DBP" (page 12).
                ParityLine?.Drive(dataOn && Ncr5380Parity.Generate(data));
            }
            if (control != _drivers.Control)
            {
                if (_trace != 0 && Traces(NCR5380Trace.BusSignals))
                {
                    _scsi.LogMasked(SCSIDevice.LogMask.Control, $"NCR5380 drives lines {control:X3}h");
                }
                _drivers.Control = control;
                _scsi.ControlWrite((SCSIControl)control, SCSIControl.All);
                _sampleDue = true;
                _settleAgain = true;
            }
        }

        // Checks a received byte when ENABLE PARITY CHECKING is set (pages 13 and 21). Returns
        // true when the error latch was set. Without a parity line nothing is checked.
        private bool CheckParity(byte data)
        {
            if ((_mode & (byte)Ncr5380ModeBits.CheckParity) == 0) return false;
            INcr5380ParityLine? parity = ParityLine;
            if (parity == null) return false;
            if (!Ncr5380Parity.IsError(data, parity.Asserted)) return false;
            _parityError = true;
            if (Traces(NCR5380Trace.Errors))
            {
                _scsi.LogMasked(SCSIDevice.LogMask.Control, $"NCR5380 parity error on {data:X2}h");
            }

            // "A parity interrupt will only be generated if the ENABLE PARITY CHECKING bit is
            // also enabled" (page 13).
            if ((_mode & (byte)Ncr5380ModeBits.ParityInterrupt) != 0) RaiseInterrupt(Ncr5380InterruptCause.ParityError);
            return true;
        }

        private void RaiseInterrupt(Ncr5380InterruptCause cause)
        {
            if (Traces(NCR5380Trace.Interrupts))
            {
                _scsi.LogMasked(SCSIDevice.LogMask.Interrupt, $"NCR5380 interrupt cause {cause}");
            }
            if (_interrupts.Raise()) OnInterrupt?.Invoke(true);
        }

        private void SetInterrupt(bool asserted)
        {
            if (asserted)
            {
                if (_interrupts.Raise()) OnInterrupt?.Invoke(true);
            }
            else if (_interrupts.Clear())
            {
                OnInterrupt?.Invoke(false);
            }
        }

        // Tells the board that DRQ went false.
        private void SetDataRequestPin(bool fell)
        {
            if (fell) OnDataRequest?.Invoke(false);
        }
    }
}
