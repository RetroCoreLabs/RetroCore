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

namespace RetroCore.Chips.Intel.Floppy
{
    /// <summary>
    /// The 8272A-compatible command core shared by the Intel 82072 and the 82077AA: the main
    /// status register, the FIFO, the command and result phases, seeks, polling and the INT pin.
    /// </summary>
    /// <remarks>
    /// <para><b>Sources</b></para>
    /// Section numbers "77 n.n" are from the 82077AA data sheet (Intel 290166-007, May 1994).
    /// The NCR82077 core chapter of the SBus I/O Chipset Data Manual (NCR89C105, Rev. 1.0,
    /// in the SPARCclassic OEM Technical Manual part three) describes the same commands.
    /// <para><b>What a front end adds</b></para>
    /// A front end decodes its own register addresses and calls the protected register
    /// methods here. It also says which commands beyond the shared set its chip has
    /// (<see cref="VariantCommandLength"/> and <see cref="ExecuteVariantCommand"/>), what
    /// DUMPREG result byte 7 holds, and what a software reset does to CONFIGURE.
    /// <para><b>Not modelled yet (throws)</b></para>
    /// Not modelled yet, so these fail loudly:
    ///  - every data command (READ / WRITE DATA, READ ID, FORMAT, VERIFY, SCAN, READ TRACK):
    ///    there is no data path to a drive yet.
    ///  - power-down (DSR bit 6).
    /// <para><b>Drives</b></para>
    /// The controller sees a drive only through its lines: TRK0, WP and the step pulses
    /// it sends. <see cref="DriveResolver"/> returns the drive a unit number reaches, or
    /// null when nothing answers; with no drive every input line reads inactive.
    /// <para><b>Time</b></para>
    /// Step pulses and the polling interrupt run on emulated time from
    /// <see cref="Clock"/>. A command byte is taken as soon as it is written; the data
    /// sheet gives no figure for the time RQM stays low after a write (77 4.1).
    /// <para><b>Sleeping between events</b></para>
    /// Those two timers are the only things in the core that move with time, so the core
    /// tells the scheduler when the next one runs out (<see cref="ClocksUntilWork"/>) and is
    /// not clocked in between; with neither armed it is not clocked at all. Every register
    /// write and every arming of a timer first wakes it (<see cref="CatchUp"/>): the scheduler
    /// clocks it up to now, so a timer armed now does not count time that passed before it.
    /// </remarks>
    public abstract class FloppyControllerCore : ChipBase, IMemoryDevice, IWakeableDevice
    {
        // ── Main status register bits (77 2.1.6) ──────────────────────────

        /// <summary>
        /// MSR bit 7 RQM: the host may transfer a byte.
        /// </summary>
        public const byte MSR_RQM = 0x80;

        /// <summary>
        /// MSR bit 6 DIO: 1 = the host reads, 0 = the host writes.
        /// </summary>
        public const byte MSR_DIO = 0x40;

        /// <summary>
        /// MSR bit 5 NON-DMA: set during the execution phase of a non-DMA transfer.
        /// </summary>
        public const byte MSR_NON_DMA = 0x20;

        /// <summary>
        /// MSR bit 4 CB: a command is in progress.
        /// </summary>
        public const byte MSR_CB = 0x10;

        // ── Data rate select register bits (77 2.1.5) ─────────────────────

        /// <summary>
        /// DSR bit 7: software reset, self-clearing.
        /// </summary>
        public const byte DSR_RESET = 0x80;

        /// <summary>
        /// DSR bit 6: power down.
        /// </summary>
        public const byte DSR_POWER_DOWN = 0x40;

        // ── Status register 0 (77 6.1) ────────────────────────────────────

        /// <summary>
        /// ST0 IC = 01: abnormal termination.
        /// </summary>
        public const byte ST0_ABNORMAL = 0x40;

        /// <summary>
        /// ST0 IC = 10: invalid command.
        /// </summary>
        public const byte ST0_INVALID = 0x80;

        /// <summary>
        /// ST0 IC = 11: abnormal termination caused by polling.
        /// </summary>
        public const byte ST0_POLLING = 0xC0;

        /// <summary>
        /// ST0 bit 5 SE: seek end.
        /// </summary>
        public const byte ST0_SEEK_END = 0x20;

        /// <summary>
        /// ST0 bit 4 EC: equipment check (TRK0 never came after a RECALIBRATE).
        /// </summary>
        public const byte ST0_EQUIPMENT_CHECK = 0x10;

        // ── Status register 3 (77 6.4) ────────────────────────────────────

        /// <summary>
        /// ST3 bit 6 WP: the WP pin.
        /// </summary>
        public const byte ST3_WRITE_PROTECT = 0x40;

        /// <summary>
        /// ST3 bit 4 T0: the TRK0 pin.
        /// </summary>
        public const byte ST3_TRACK0 = 0x10;

        /// <summary>
        /// ST3 bits 5 and 3: unused, always 1.
        /// </summary>
        public const byte ST3_ALWAYS_ONE = 0x28;

        // ── Commands of the shared set (77 Table 5-1) ─────────────────────

        private const byte CmdSpecify = 0x03;
        private const byte CmdSenseDriveStatus = 0x04;
        private const byte CmdRecalibrate = 0x07;
        private const byte CmdSenseInterruptStatus = 0x08;
        private const byte CmdDumpreg = 0x0E;
        private const byte CmdSeek = 0x0F;
        private const byte CmdConfigure = 0x13;

        /// <summary>
        /// RECALIBRATE gives up after this many step pulses without TRK0 (77 5.2.2). Section
        /// 6.1 says 80; the command description says "after 79 step pulses", used here.
        /// </summary>
        private const int RecalibrateMaxSteps = 79;

        /// <summary>
        /// Length of one polling loop at 250 Kbps, in ns. The data sheet gives "up to 250 us
        /// (at 250 Kbps)" as the delay a polling loop can add (77 8.1); it gives no exact
        /// figure, so this model takes 250 us at 250 Kbps and scales it with the data rate.
        /// </summary>
        private const long PollingLoopNsAt250K = 250_000;

        private readonly uint _startAddress;
        private readonly uint _size;
        private readonly string _label;
        private ushort _memoryType;

        // Registers.
        private byte _dsr;
        private byte _srtHut;
        private byte _hltNd;
        private byte _scEot;

        /// <summary>
        /// CONFIGURE parameter byte 1, as written.
        /// </summary>
        protected byte ConfigureByte1;

        /// <summary>
        /// CONFIGURE parameter byte 2: EIS, EFIFO, POLL and FIFOTHR (77 5.2.7).
        /// </summary>
        protected byte ConfigureByte2;

        /// <summary>
        /// CONFIGURE parameter byte 3: PRETRK.
        /// </summary>
        protected byte Pretrk;

        // Command and result phases.
        private readonly byte[] _command = new byte[9];
        private int _commandCount;
        private int _commandLength;
        private readonly byte[] _result = new byte[10];
        private int _resultCount;
        private int _resultIndex;

        // Per unit: present cylinder number, seek state.
        private readonly byte[] _pcn = new byte[4];
        private readonly bool[] _seeking = new bool[4];
        private readonly bool[] _recalibrating = new bool[4];
        private readonly byte[] _seekTarget = new byte[4];
        private readonly int[] _stepsIssued = new int[4];
        private readonly long[] _stepRemainingNs = new long[4];
        private readonly bool[] _driveBusy = new bool[4];

        // Interrupt status waiting for SENSE INTERRUPT STATUS, oldest first.
        private readonly byte[] _pendingSt0 = new byte[8];
        private readonly byte[] _pendingPcn = new byte[8];
        private int _pendingCount;
        private bool _pendingFromPolling;

        // Polling after reset.
        private long _pollRemainingNs;
        private bool _pollArmed;

        private bool _interrupt;
        private bool _output;
        private long _lastNs;
        private bool _haveLastNs;

        // The scheduler's wake and the rate it clocks the core at; null and 0 when nothing
        // schedules the core (a test clocking it by hand).
        private DeviceWake? _wake;
        private double _clockHz;

        /// <summary>
        /// Returns the drive that a unit number (DS1, DS0 of a command) reaches, or null.
        /// </summary>
        /// <param name="unit">
        /// Unit 0-3 from the command's DS1, DS0 bits.
        /// </param>
        /// <returns>
        /// The drive, or null when nothing answers on that unit.
        /// </returns>
        public delegate IDrive? DriveResolverHandler(int unit);

        /// <summary>
        /// Raised when the INT output pin changes level.
        /// </summary>
        /// <param name="asserted">
        /// <c>true</c> when INT is now active.
        /// </param>
        public delegate void InterruptChangedHandler(bool asserted);

        /// <summary>
        /// Fires when the INT output pin changes.
        /// </summary>
        public event InterruptChangedHandler? OnInterruptChanged;

        /// <summary>
        /// Builds the core for a front end.
        /// </summary>
        /// <param name="baseAddress">
        /// The first byte address of the front end's registers.
        /// </param>
        /// <param name="size">
        /// The number of byte addresses the front end decodes.
        /// </param>
        /// <param name="label">
        /// The chip name used at the start of error messages.
        /// </param>
        protected FloppyControllerCore(uint baseAddress, uint size, string label)
        {
            _startAddress = baseAddress;
            _size = size;
            _label = label;
        }

        /// <summary>
        /// Maps a unit number to a drive. Null means no drive on any unit.
        /// </summary>
        public DriveResolverHandler? DriveResolver { get; set; }

        /// <summary>
        /// Level of the INT output pin: the core's interrupt, passed or blocked by the front
        /// end's gate (<see cref="InterruptOutputEnabled"/>).
        /// </summary>
        public bool InterruptAsserted => _output;

        /// <summary>
        /// The core's own interrupt request, before the front end's gate.
        /// </summary>
        public bool InterruptRequested => _interrupt;

        /// <summary>
        /// The data rate select register as last written (bit 7 is self-clearing and reads 0 here).
        /// </summary>
        public byte DataRateSelect => _dsr;

        /// <summary>
        /// A register inside the controller that no port gives back, for the chip tools. Changes nothing.
        /// </summary>
        /// <param name="index">
        /// The number of the register: <see cref="Intel82072InternalRegister"/> and
        /// <see cref="Intel82077AAInternalRegister"/> have the same numbers.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        protected byte PeekInternalRegister(int index)
        {
            switch ((Intel82072InternalRegister)index)
            {
                case Intel82072InternalRegister.DataRateSelect: return _dsr;
                case Intel82072InternalRegister.StepRateHeadUnload: return _srtHut;
                case Intel82072InternalRegister.HeadLoadNonDma: return _hltNd;
                case Intel82072InternalRegister.Configure1: return ConfigureByte1;
                case Intel82072InternalRegister.Configure2: return ConfigureByte2;
                case Intel82072InternalRegister.Precompensation: return Pretrk;
                case Intel82072InternalRegister.PresentCylinder0: return _pcn[0];
                case Intel82072InternalRegister.PresentCylinder1: return _pcn[1];
                case Intel82072InternalRegister.PresentCylinder2: return _pcn[2];
                case Intel82072InternalRegister.PresentCylinder3: return _pcn[3];
                case Intel82072InternalRegister.InterruptLine: return _output ? (byte)1 : (byte)0;
                case Intel82072InternalRegister.WaitingInterrupts: return (byte)_pendingCount;
                default: return 0;
            }
        }

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _startAddress + _size - 1;

        /// <inheritdoc/>
        public uint Size => _size;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// The chip name used at the start of error messages.
        /// </summary>
        protected string Label => _label;

        /// <summary>
        /// The present cylinder number the controller holds for a unit.
        /// </summary>
        /// <param name="unit">
        /// Unit 0-3.
        /// </param>
        /// <returns>
        /// The PCN.
        /// </returns>
        public byte PresentCylinder(int unit) => _pcn[unit & 3];

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address - _startAddress < _size;

        /// <summary>
        /// A CPU read of one of the front end's registers.
        /// </summary>
        /// <param name="address">
        /// Byte address.
        /// </param>
        /// <returns>
        /// The byte read.
        /// </returns>
        public abstract byte ReadByte(uint address);

        /// <summary>
        /// A debugger read: the same byte, nothing consumed.
        /// </summary>
        /// <param name="address">
        /// Byte address.
        /// </param>
        /// <returns>
        /// The byte read.
        /// </returns>
        public abstract override byte PeekByte(uint address);

        /// <summary>
        /// A CPU write to one of the front end's registers.
        /// </summary>
        /// <param name="address">
        /// Byte address.
        /// </param>
        /// <param name="value">
        /// The byte written.
        /// </param>
        public abstract void WriteByte(uint address, byte value);

        /// <summary>
        /// Advance step pulses and the polling timer by the emulated time since the last tick.
        /// </summary>
        /// <param name="tick">
        /// The scheduler's tick; only its emulated time is used.
        /// </param>
        public override void Clock(in SchedulerTick tick) => RunTo(tick.EmulatedNanoseconds);

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
            _clockHz = clockHz;
        }

        /// <summary>
        /// The clocks before the first armed timer runs out: the polling loop or a unit's next
        /// step pulse.
        /// </summary>
        /// <remarks>
        /// The timers count the scheduler's emulated nanoseconds; the answer is the last clock
        /// before the first one that reaches the earliest timer's end. Should the clock that
        /// ends the sleep come a little before the timer's end, the core answers again from
        /// what is left.
        /// </remarks>
        /// <returns>
        /// The clocks to skip, or <see cref="IWakeableDevice.NoWorkUntilWoken"/> when no timer
        /// is armed or the front end holds the core in reset.
        /// </returns>
        public long ClocksUntilWork()
        {
            if (!IsRunning()) return IWakeableDevice.NoWorkUntilWoken;
            long next = IWakeableDevice.NoWorkUntilWoken;
            if (_pollArmed && _pollRemainingNs < next) next = _pollRemainingNs;
            for (int unit = 0; unit < 4; unit++)
            {
                if (_seeking[unit] && _stepRemainingNs[unit] < next) next = _stepRemainingNs[unit];
            }
            if (next == IWakeableDevice.NoWorkUntilWoken) return next;
            if (next <= 0 || _clockHz <= 0) return 0;
            double clocksToEnd = Math.Ceiling(next * _clockHz / 1e9);
            return clocksToEnd > 1e15 ? IWakeableDevice.NoWorkUntilWoken : (long)clocksToEnd - 1;
        }

        /// <summary>
        /// Brings the armed timers up to the scheduler's time now (the wake hands over the
        /// clocks slept through) and asks to be clocked on the next clock. A front end calls it
        /// before it handles a register write.
        /// </summary>
        protected void CatchUp() => _wake?.Invoke();

        // The body of a clock: advance the armed timers by the emulated time since the last one.
        private void RunTo(long now)
        {
            long delta = _haveLastNs && now > _lastNs ? now - _lastNs : 0;
            _lastNs = now;
            _haveLastNs = true;
            if (delta == 0 || !IsRunning()) return;

            if (_pollArmed)
            {
                _pollRemainingNs -= delta;
                if (_pollRemainingNs <= 0)
                {
                    _pollArmed = false;
                    PollingLoopDone();
                }
            }

            for (int unit = 0; unit < 4; unit++)
            {
                if (!_seeking[unit]) continue;
                _stepRemainingNs[unit] -= delta;
                while (_seeking[unit] && _stepRemainingNs[unit] <= 0)
                {
                    _stepRemainingNs[unit] += StepTimeNs();
                    SeekStep(unit);
                }
            }
        }

        /// <summary>
        /// The RESET pin: every register except the SPECIFY values is cleared, the data rate
        /// goes to 250 Kbps and precompensation to its default (77 2.2.1, 8.2), then polling
        /// starts.
        /// </summary>
        protected void HardwareResetCore()
        {
            _dsr = 0x02;          // DRATE 10 = 250 Kbps, PRECOMP 000 = default (77 8.2)
            for (int i = 0; i < 4; i++) _pcn[i] = 0;
            _scEot = 0;
            ConfigureByte1 = 0;
            ConfigureByte2 = 0x20;   // EIS 0, EFIFO 1 (FIFO disabled), POLL 0 (enabled), FIFOTHR 0
            Pretrk = 0;
            SoftwareReset();
        }

        /// <summary>
        /// False while a front end holds the core in reset; time does not run then.
        /// </summary>
        /// <returns>
        /// <c>true</c> when the core runs.
        /// </returns>
        protected virtual bool IsRunning() => true;

        /// <summary>
        /// Whether the front end lets the core's interrupt reach the INT pin.
        /// </summary>
        /// <returns>
        /// <c>true</c> when it does.
        /// </returns>
        protected virtual bool InterruptOutputEnabled() => true;

        /// <summary>
        /// The command length of a command the shared set does not have.
        /// </summary>
        /// <param name="first">
        /// The command byte.
        /// </param>
        /// <returns>
        /// The length in bytes, or 0 when the chip has no such command (an invalid command).
        /// </returns>
        protected abstract int VariantCommandLength(byte first);

        /// <summary>
        /// Runs a complete command of the front end's own set.
        /// </summary>
        /// <param name="command">
        /// The command and parameter bytes.
        /// </param>
        protected abstract void ExecuteVariantCommand(ReadOnlySpan<byte> command);

        /// <summary>
        /// DUMPREG result byte 7, which differs between the chips.
        /// </summary>
        /// <returns>
        /// The byte.
        /// </returns>
        protected abstract byte DumpregByte7();

        /// <summary>
        /// What a software reset does to the CONFIGURE values.
        /// </summary>
        protected abstract void SoftwareResetConfigure();

        /// <summary>
        /// The main status register (77 2.1.6).
        /// </summary>
        /// <returns>
        /// RQM, DIO, CB and the DRV x BUSY bits.
        /// </returns>
        protected byte MainStatus()
        {
            byte msr = MSR_RQM;
            if (_resultCount > 0) msr |= MSR_DIO | MSR_CB;
            else if (_commandCount > 0) msr |= MSR_CB;
            for (int unit = 0; unit < 4; unit++)
            {
                if (_driveBusy[unit]) msr |= (byte)(1 << unit);
            }
            return msr;
        }

        /// <summary>
        /// DSR write (77 2.1.5): bit 7 resets the controller core and clears itself; DRATE,
        /// PRECOMP and bit 5 are kept by a software reset.
        /// </summary>
        /// <param name="value">
        /// The byte written.
        /// </param>
        protected void WriteDataRateSelect(byte value)
        {
            if ((value & DSR_POWER_DOWN) != 0)
            {
                throw new NotSupportedException(
                    $"{_label}: power-down (DSR bit 6) is not modelled. The data sheet stops the clocks and holds the drive lines; nothing here does that yet.");
            }
            _dsr = (byte)(value & 0x3F);
            if ((value & DSR_RESET) != 0) SoftwareReset();
        }

        /// <summary>
        /// Sets the data rate bits 1-0 alone, as a CCR write does on the 82077 (77 2.1.8).
        /// </summary>
        /// <param name="rate">
        /// The DRATE value 0-3.
        /// </param>
        protected void SetDataRate(int rate)
        {
            _dsr = (byte)((_dsr & 0xFC) | (rate & 3));
        }

        /// <summary>
        /// A software reset: the 8272 core and the CONFIGURE values the chip does not keep
        /// return to their defaults, the command and result phases end, pending interrupts
        /// are dropped and polling starts again (77 2.2, 5.2.7). SPECIFY values are kept
        /// (77 2.2.1). Whether a software reset clears the PCN is not stated; this model
        /// keeps it.
        /// </summary>
        protected void SoftwareReset()
        {
            _commandCount = 0;
            _commandLength = 0;
            _resultCount = 0;
            _resultIndex = 0;
            SoftwareResetConfigure();
            for (int i = 0; i < 4; i++)
            {
                _seeking[i] = false;
                _recalibrating[i] = false;
                _driveBusy[i] = false;
            }
            _pendingCount = 0;
            _pendingFromPolling = false;
            SetInterrupt(false);
            ArmPolling();
        }

        /// <summary>
        /// Read the FIFO: the next result byte.
        /// </summary>
        /// <param name="consume">
        /// <c>false</c> for a debugger peek.
        /// </param>
        /// <returns>
        /// The result byte.
        /// </returns>
        protected byte ReadFifo(bool consume)
        {
            if (_resultCount == 0)
            {
                if (!consume) return 0;
                throw new InvalidOperationException(
                    $"{_label}: FIFO read with no result byte waiting (MSR DIO = 0). What the chip returns here is not in the data sheet.");
            }
            byte value = _result[_resultIndex];
            if (!consume) return value;
            _resultIndex++;
            if (_resultIndex >= _resultCount)
            {
                _resultCount = 0;
                _resultIndex = 0;
            }
            return value;
        }

        /// <summary>
        /// Write the FIFO: a command byte or the next parameter byte.
        /// </summary>
        /// <param name="value">
        /// The byte written.
        /// </param>
        protected void WriteFifo(byte value)
        {
            if (_resultCount > 0)
            {
                throw new InvalidOperationException(
                    $"{_label}: FIFO write while result bytes are waiting (MSR DIO = 1). What the chip does with it is not in the data sheet.");
            }

            if (_commandCount == 0)
            {
                _commandLength = CommandLength(value);
                if (_commandLength == 0)
                {
                    // Invalid command: one result byte 0x80, no interrupt (82077AA data sheet, invalid command).
                    _result[0] = ST0_INVALID;
                    _resultCount = 1;
                    _resultIndex = 0;
                    return;
                }
            }

            _command[_commandCount++] = value;
            if (_commandCount == _commandLength)
            {
                _commandCount = 0;
                Execute();
            }
        }

        /// <summary>
        /// One result byte.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        protected void SetResult1(byte value)
        {
            _result[0] = value;
            _resultCount = 1;
            _resultIndex = 0;
        }

        /// <summary>
        /// Drive the INT pin.
        /// </summary>
        /// <param name="asserted">
        /// The new level.
        /// </param>
        protected void SetInterrupt(bool asserted)
        {
            _interrupt = asserted;
            RefreshInterruptOutput();
        }

        /// <summary>
        /// Recomputes the INT pin from the core's request and the front end's gate, and
        /// raises <see cref="OnInterruptChanged"/> when it changes.
        /// </summary>
        protected void RefreshInterruptOutput()
        {
            bool output = _interrupt && InterruptOutputEnabled();
            if (_output == output) return;
            _output = output;
            OnInterruptChanged?.Invoke(output);
        }

        /// <summary>
        /// Start a polling loop if CONFIGURE has not turned polling off (POLL = 0 enables it).
        /// </summary>
        private void ArmPolling()
        {
            // The chip's own Reset() arms polling without a register write: settle time first.
            CatchUp();
            if ((ConfigureByte2 & 0x10) != 0)
            {
                _pollArmed = false;
                return;
            }
            _pollArmed = true;
            _pollRemainingNs = PollingLoopNsAt250K * 250_000 / DataRateBps();
        }

        /// <summary>
        /// End of the first polling loop after a reset: READY is tied true inside the chip
        /// and every unit starts "not ready", so each of the four reports a change (77 7.4).
        /// The four statuses wait for four SENSE INTERRUPT STATUS commands (77 8.2).
        /// </summary>
        private void PollingLoopDone()
        {
            for (int unit = 0; unit < 4; unit++)
            {
                QueueInterruptStatus((byte)(ST0_POLLING | unit), _pcn[unit]);
            }
            _pendingFromPolling = true;
            SetInterrupt(true);
        }

        /// <summary>
        /// Number of bytes a command takes, 0 for an invalid command; throws for a command
        /// this model does not run.
        /// </summary>
        /// <param name="first">
        /// The command byte.
        /// </param>
        /// <returns>
        /// The command length in bytes, the command byte included.
        /// </returns>
        private int CommandLength(byte first)
        {
            if (first == CmdSpecify) return 3;
            if (first == CmdSenseDriveStatus) return 2;
            if (first == CmdRecalibrate) return 2;
            if (first == CmdSenseInterruptStatus) return 1;
            if (first == CmdDumpreg) return 1;
            if (first == CmdSeek) return 3;
            if (first == CmdConfigure) return 4;

            int low = first & 0x1F;
            if (low == 0x06 || low == 0x0C || low == 0x05 || low == 0x09 || low == 0x02
                || low == 0x16 || low == 0x0A || low == 0x0D || low == 0x11 || low == 0x19 || low == 0x1D)
            {
                throw new NotSupportedException(
                    $"{_label}: data command 0x{first:X2} (read / write / read ID / format / verify / scan) is not modelled yet; there is no data path to a drive.");
            }
            return VariantCommandLength(first);
        }

        /// <summary>
        /// Run a complete command.
        /// </summary>
        private void Execute()
        {
            byte cmd = _command[0];
            if (cmd == CmdSpecify)
            {
                // 77 5.2.6: SRT/HUT, then HLT/ND. No result, no interrupt.
                _srtHut = _command[1];
                _hltNd = _command[2];
                return;
            }
            if (cmd == CmdSenseDriveStatus)
            {
                int unit = _command[1] & 3;
                IDrive? drive = ResolveDrive(unit);
                byte st3 = (byte)(ST3_ALWAYS_ONE | (_command[1] & 0x07));
                if (drive != null && drive.Track0) st3 |= ST3_TRACK0;
                if (drive != null && drive.WriteProtect) st3 |= ST3_WRITE_PROTECT;
                SetResult1(st3);
                return;
            }
            if (cmd == CmdRecalibrate)
            {
                // 77 5.2.2: PCN cleared, step out until TRK0.
                int unit = _command[1] & 3;
                _pcn[unit] = 0;
                _recalibrating[unit] = true;
                _stepsIssued[unit] = 0;
                StartSeek(unit);
                return;
            }
            if (cmd == CmdSeek)
            {
                // 77 5.2.3: step until PCN = NCN.
                int unit = _command[1] & 3;
                _recalibrating[unit] = false;
                _seekTarget[unit] = _command[2];
                StartSeek(unit);
                return;
            }
            if (cmd == CmdSenseInterruptStatus)
            {
                SenseInterruptStatus();
                return;
            }
            if (cmd == CmdConfigure)
            {
                // 77 5.2.7.
                ConfigureByte1 = _command[1];
                ConfigureByte2 = _command[2];
                Pretrk = _command[3];
                if ((ConfigureByte2 & 0x10) != 0) _pollArmed = false;
                return;
            }
            if (cmd == CmdDumpreg)
            {
                // 77 5.2.10 / 5.3.3 result layout; byte 7 belongs to the chip.
                _result[0] = _pcn[0];
                _result[1] = _pcn[1];
                _result[2] = _pcn[2];
                _result[3] = _pcn[3];
                _result[4] = _srtHut;
                _result[5] = _hltNd;
                _result[6] = _scEot;
                _result[7] = DumpregByte7();
                _result[8] = (byte)(ConfigureByte2 & 0x7F);
                _result[9] = Pretrk;
                _resultCount = 10;
                _resultIndex = 0;
                return;
            }
            ExecuteVariantCommand(new ReadOnlySpan<byte>(_command, 0, _commandLength));
        }

        /// <summary>
        /// SENSE INTERRUPT STATUS (77 5.2.4): ST0 and PCN of the oldest pending status, or
        /// 0x80 alone when nothing is pending. INT drops; after polling it stays low even
        /// while more polling statuses wait (77 8.2).
        /// </summary>
        private void SenseInterruptStatus()
        {
            if (_pendingCount == 0)
            {
                SetResult1(ST0_INVALID);
                return;
            }
            byte st0 = _pendingSt0[0];
            byte pcn = _pendingPcn[0];
            for (int i = 1; i < _pendingCount; i++)
            {
                _pendingSt0[i - 1] = _pendingSt0[i];
                _pendingPcn[i - 1] = _pendingPcn[i];
            }
            _pendingCount--;
            _driveBusy[st0 & 3] = false;
            _result[0] = st0;
            _result[1] = pcn;
            _resultCount = 2;
            _resultIndex = 0;

            bool seekStatusLeft = _pendingCount > 0 && !_pendingFromPolling;
            if (_pendingCount == 0) _pendingFromPolling = false;
            SetInterrupt(seekStatusLeft);
        }

        /// <summary>
        /// Begin the execution phase of a SEEK or RECALIBRATE. The command phase ends at once
        /// (CB clear); the unit is busy until its status is sensed (77 2.1.6, 5.2.4).
        /// </summary>
        /// <param name="unit">
        /// Unit 0-3.
        /// </param>
        private void StartSeek(int unit)
        {
            CatchUp();
            _seeking[unit] = true;
            _driveBusy[unit] = true;
            // The first check happens now; step pulses follow at the SPECIFY step rate.
            _stepRemainingNs[unit] = 0;
            SeekStep(unit);
            if (_seeking[unit]) _stepRemainingNs[unit] = StepTimeNs();
        }

        /// <summary>
        /// One step of a SEEK or RECALIBRATE: check for the end, else send a pulse.
        /// </summary>
        /// <param name="unit">
        /// Unit 0-3.
        /// </param>
        private void SeekStep(int unit)
        {
            IDrive? drive = ResolveDrive(unit);
            if (_recalibrating[unit])
            {
                if (drive != null && drive.Track0)
                {
                    FinishSeek(unit, ST0_SEEK_END);
                    return;
                }
                if (_stepsIssued[unit] >= RecalibrateMaxSteps)
                {
                    FinishSeek(unit, ST0_ABNORMAL | ST0_SEEK_END | ST0_EQUIPMENT_CHECK);
                    return;
                }
                _stepsIssued[unit]++;
                drive?.Step(false);
                return;
            }

            byte pcn = _pcn[unit];
            byte ncn = _seekTarget[unit];
            if (pcn == ncn)
            {
                FinishSeek(unit, ST0_SEEK_END);
                return;
            }
            bool stepIn = pcn < ncn;
            drive?.Step(stepIn);
            _pcn[unit] = (byte)(stepIn ? pcn + 1 : pcn - 1);
        }

        /// <summary>
        /// End a SEEK or RECALIBRATE: queue its status and raise INT (77 5.2, Table 5-9). The
        /// head bit in ST0 is always 0 after a seek (77 5.2.3).
        /// </summary>
        /// <param name="unit">
        /// Unit 0-3.
        /// </param>
        /// <param name="st0Bits">
        /// IC, SE and EC bits.
        /// </param>
        private void FinishSeek(int unit, byte st0Bits)
        {
            _seeking[unit] = false;
            _recalibrating[unit] = false;
            if (_pendingFromPolling)
            {
                // A seek status after polling ones: INT follows the seek.
                _pendingFromPolling = false;
            }
            QueueInterruptStatus((byte)(st0Bits | unit), _pcn[unit]);
            SetInterrupt(true);
        }

        /// <summary>
        /// Queue one interrupt status for SENSE INTERRUPT STATUS.
        /// </summary>
        /// <param name="st0">
        /// Status register 0.
        /// </param>
        /// <param name="pcn">
        /// Present cylinder number.
        /// </param>
        private void QueueInterruptStatus(byte st0, byte pcn)
        {
            if (_pendingCount == _pendingSt0.Length)
            {
                throw new InvalidOperationException($"{_label}: more than eight interrupt statuses waiting; the chip's own limit is not documented.");
            }
            _pendingSt0[_pendingCount] = st0;
            _pendingPcn[_pendingCount] = pcn;
            _pendingCount++;
        }

        /// <summary>
        /// The drive on a unit, or null.
        /// </summary>
        /// <param name="unit">
        /// Unit 0-3.
        /// </param>
        /// <returns>
        /// The drive, or null.
        /// </returns>
        private IDrive? ResolveDrive(int unit)
        {
            DriveResolverHandler? resolver = DriveResolver;
            return resolver == null ? null : resolver(unit);
        }

        /// <summary>
        /// The data rate DSR bits 1-0 select (77 Table 2-4).
        /// </summary>
        /// <returns>
        /// Bits per second.
        /// </returns>
        private long DataRateBps()
        {
            int rate = _dsr & 3;
            if (rate == 0) return 500_000;
            if (rate == 1) return 300_000;
            if (rate == 2) return 250_000;
            return 1_000_000;
        }

        /// <summary>
        /// Time between step pulses: SRT from SPECIFY, 16 - SRT ms at 500 Kbps, scaled with
        /// the data rate (77 Table 5-10: SRT 0 is 8 / 16 / 26.7 / 32 ms at 1M / 500K / 300K / 250K).
        /// </summary>
        /// <returns>
        /// Nanoseconds.
        /// </returns>
        private long StepTimeNs()
        {
            long srt = (_srtHut >> 4) & 0xF;
            return (16 - srt) * 1_000_000L * 500_000L / DataRateBps();
        }

        /// <summary>
        /// The drive lines seen by the controller for one unit.
        /// </summary>
        public interface IDrive
        {
            /// <summary>
            /// The TRK0 line: the head is on track 0.
            /// </summary>
            bool Track0 { get; }

            /// <summary>
            /// The WP line: the diskette is write protected.
            /// </summary>
            bool WriteProtect { get; }

            /// <summary>
            /// One step pulse.
            /// </summary>
            /// <param name="towardSpindle">
            /// The DIR line: <c>true</c> steps in, toward higher tracks.
            /// </param>
            void Step(bool towardSpindle);
        }
    }
}
