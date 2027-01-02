//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Abstractions.Storage;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Nec.Floppy.UPD765
{
    /// <summary>
    /// NEC uPD765A / Intel 8272A Floppy Disk Controller (FDC) as used in the IBM PC/XT.
    /// </summary>
    /// <remarks>
    /// Implements the classic three-phase floppy protocol — command, execution, result —
    /// driving up to four flat-image drives. Generates IRQ6 on command completion and
    /// transfers sector data over DMA channel 2. Supports the essential command set:
    /// SPECIFY, RECALIBRATE, SEEK, SENSE INTERRUPT/DRIVE STATUS, READ/WRITE DATA, READ ID
    /// and FORMAT TRACK.
    ///
    /// <para>I/O port map (offsets from the 0x3F0 base on the IBM PC):</para>
    ///  - 0x3F0 SRA — Status Register A (diagnostic)
    ///  - 0x3F1 SRB — Status Register B (diagnostic)
    ///  - 0x3F2 DOR — Digital Output Register (drive select, motors, reset, DMA/IRQ enable)
    ///  - 0x3F4 MSR — Main Status Register (controller phase, read-only)
    ///  - 0x3F5 DATA — FIFO data register (commands/parameters/results/sector data)
    ///  - 0x3F6 DSR — Data Rate Select Register (write)
    ///  - 0x3F7 DIR/CCR — Digital Input (read) / Configuration Control (write)
    ///
    /// <para>The MSR (0x3F4) read is a pure status poll, so <see cref="PeekPort"/> returns
    /// it unchanged. The DATA register (0x3F5) read advances the result/execution FIFO, so
    /// the side-effect-free <see cref="PeekPort"/> does NOT advance it.</para>
    ///
    /// <para>Between its timed events the controller only counts time, so it sleeps through
    /// those clocks (<see cref="ClocksUntilWork"/>): it is next clocked on the clock where a
    /// seek ends, a timed step of a read or write is due, the head unloads or a held-back
    /// interrupt reaches the line, the same clock it would act on if clocked every
    /// microsecond. Every port access and every DMA call wakes it first, so its time is up to
    /// date before it answers.</para>
    /// </remarks>
    [Chip(1_000_000,
        Name = "NEC uPD765A FDC",
        Description = "Floppy Disk Controller — three-phase command/execution/result, IRQ6, DMA channel-2, 360KB/720KB/1.2MB/1.44MB images",
        Manufacturer = "NEC",
        PartNumber = "uPD765A",
        Year = 1980)]
    [ChipRegisterMap(typeof(Upd765Register))]
    [ChipIndirectRegisterMap(typeof(Upd765InternalRegister), RegionName = "Internal registers")]
    public partial class UPD765FDC : ChipBase, IIODevice, IWakeableDevice, IStorageCallbackReceiver, IIndirectRegisterFile
    {
        // ── Fields ───────────────────────────────────────────────────────────────

        // The scheduler's wake for this controller while it sleeps (see ClocksUntilWork);
        // null when it is clocked by hand.
        private DeviceWake? _wake;

        /// <summary>
        /// The clock this chip is built to be driven at: one <see cref="Clock"/> is one microsecond.
        /// </summary>
        public const double ClockHz = 1_000_000.0;

        // One Clock in nanoseconds (ClockHz = 1 MHz). Time is kept in nanoseconds because a
        // byte at 300 kbit/s takes 26 2/3 microseconds.
        private const long ClockPeriodNs = 1000;

        // The track layout, in bytes, from the Intel 82077AA datasheet (order 290166-007),
        // Figure 5-1 "System 34 Format Double Density": Gap 4a 80x 4E, sync 12x 00, IAM 3x C2 +
        // FC, Gap 1 50x 4E; then per sector sync 12x 00, IDAM 3x A1 + FE, C H R N, CRC (2),
        // Gap 2 22x 4E, sync 12x 00, data mark 3x A1 + FB, the data, CRC (2) and Gap 3; then
        // Gap 4b to the index.
        private const int TrackHeaderBytes = 80 + 12 + 4 + 50;
        private const int IdFieldBytes = 12 + 4 + 4 + 2;
        private const int Gap2Bytes = 22;
        private const int DataMarkBytes = 12 + 4;
        private const int DataCrcBytes = 2;

        // From the start of a sector's sync field to its first data byte.
        private const int DataFieldOffsetBytes = IdFieldBytes + Gap2Bytes + DataMarkBytes;

        // uPD765 datasheet (NEC, December 1978), RECALIBRATE: "If the Track 0 signal is still
        // low after 77 Step Pulse have been issued, the FDC sets the SE (SEEK END) and EC
        // (EQUIPMENT CHECK) flags of Status Register 0".
        private const int RecalibrateMaxSteps = 77;

        // The revolution time of a 300 rpm and a 360 rpm drive, in nanoseconds.
        private const long Revolution300RpmNs = 200_000_000;
        private const long Revolution360RpmNs = 166_666_667;

        private readonly uint _startPort;
        private readonly uint _endPort;

        // Controller state
        private FdcPhase _currentPhase;
        private MainStatusRegister _msr;
        private DigitalOutputRegister _dor;
        private StatusRegister0 _st0;
        private StatusRegister1 _st1;
        private StatusRegister2 _st2;
        private StatusRegister3 _st3;

        // Command processing
        private readonly Queue<byte> _commandFifo;
        private readonly Queue<byte> _resultFifo;
        private byte _currentCommand;
        private int _expectedParameterCount;

        // Drive state
        private byte _selectedDrive;
        private readonly byte[] _currentCylinder;  // per drive — the FDC's internal present-cylinder (PCN, = last commanded)
        private readonly byte[] _currentHead;      // per drive
        private readonly byte[] _physicalCylinder; // per drive — the REAL head position, clamped to the drive's track range
        private readonly FloppyDrive[] _drives;

        // Per-drive disk-change (DSKCHG) latch — the real drive's change line, surfaced on
        // the DIR register bit 7 (port 0x3F7) for the SELECTED drive. On real hardware the
        // line is asserted while the drive is empty OR media changed since the last head
        // step; a SEEK/RECALIBRATE with a disk present clears the "changed" latch. The AT
        // BIOS POST recalibrates each configured drive then reads DIR bit 7: if it never
        // deasserts, the BIOS concludes the drive cannot be confirmed and prints "DISKETTE
        // DRIVES OR TYPES MISMATCH ERROR - RUN SETUP". Tracking this PER DRIVE (not a single
        // shared latch) and clearing it on a successful step is what lets POST validate the
        // CMOS-configured drive against the hardware. Empty drives stay asserted (cannot be
        // cleared by stepping) — exactly the real change-line behaviour.
        private readonly bool[] _diskChange;

        // Data transfer
        private readonly byte[] _sectorBuffer;
        private int _bytesTransferred;
        private int _sectorSize;

        // Interrupt
        private bool _irqPending;
        private bool _lastIRQLineState; // last IRQ line level for edge detection

        // The interrupt conditions SENSE INTERRUPT STATUS reports, one per call. Intel 82077AA
        // datasheet (order 290166-007) section 8.2, page 41: after a reset "four SENSE INTERRUPT
        // STATUS commands need to be issued afterwards to clear the status flags for each
        // drive", and "the INT pin is only active until the first". Bit n set = drive n still
        // has its after-reset "ready changed" status (ST0 = C0h + n) queued.
        private byte _resetSenseMask;
        // A SEEK or RECALIBRATE end not yet reported, with the ST0 built for it and its drive.
        private bool _seekSensePending;
        private StatusRegister0 _seekSenseSt0;
        private byte _seekSenseDrive;

        // Timing parameters latched by the SPECIFY command: the step rate (SRT), head unload
        // (HUT) and head load (HLT) times. See StepRateNs, HeadUnloadNs and HeadLoadNs.
        private byte _stepRateTime;
        private byte _headUnloadTime;
        private byte _headLoadTime;
        private bool _nonDmaMode;

        /// <summary>Data-rate code 00: 500 kbit/s (1.2 MB and 1.44 MB disks).</summary>
        internal const byte DataRate500Kbps = 0;

        /// <summary>Data-rate code 01: 300 kbit/s (a 360 KB disk in a 360 rpm 1.2 MB drive).</summary>
        internal const byte DataRate300Kbps = 1;

        /// <summary>Data-rate code 10: 250 kbit/s (360 KB and 720 KB disks; the hardware-reset default).</summary>
        internal const byte DataRate250Kbps = 2;

        /// <summary>Data-rate code 11: 1 Mbit/s (2.88 MB disks).</summary>
        internal const byte DataRate1Mbps = 3;

        // Data rate selected through the DSR (0x3F6) or the CCR (0x3F7), bits 1-0 (Intel
        // 82077AA datasheet, DSR / CCR): 00 = 500 kbit/s, 01 = 300 kbit/s, 10 = 250 kbit/s,
        // 11 = 1 Mbit/s. A disk can only be read at the rate its density was recorded at; at
        // any other rate the controller finds no sector headers and the command ends with
        // ST1 MA (missing address mark). The datasheet gives 250 kbit/s after a chip
        // (hardware) reset. An IBM PC/XT controller has no rate register and always runs at
        // 250 kbit/s, which is that same default.
        private byte _dataRate = DataRate250Kbps;

        // DMA transfer state
        private int _dmaBufferIndex;        // current position in the sector buffer
        private int _dmaBytesRemaining;     // bytes left in the current sector transfer
        private bool _dmaTransferActive;    // true while a DMA transfer is in progress
        private bool _writeInProgress;      // true while a WRITE DATA transfer is collecting bytes via DMA

        // Multi-sector read/write state
        private byte _currentSector;        // current sector number (R) being transferred
        private byte _endOfTrack;           // end of track (EOT) — last sector to transfer
        private byte _sectorSizeCode;       // sector size code (N) for the result phase
        private bool _multiTrack;           // multi-track flag (MT)

        // ── Timing ──
        // The controller's own time, advanced by every Clock. The disk turns with it: the
        // index hole passes the head at every whole multiple of the revolution time.
        private long _timeNs;

        // The timed step a READ DATA / WRITE DATA / READ ID command is waiting for, and when.
        private TimedStep _step;
        private long _stepAtNs;

        // When the first data byte of the sector being transferred starts under the head.
        private long _sectorDataStartNs;

        // How many data bytes of the current sector the controller has offered (read) or
        // asked for (write) so far.
        private int _byteSlot;

        // True while DRQ is up for a byte the DMA has not yet moved. When the next byte is
        // due with this still set, the transfer ends with an overrun (ST1 OR).
        private bool _byteWaiting;

        // The data register: the last byte assembled off the disk.
        private byte _dataLatch;

        // The head load line. It goes up at a READ / WRITE / READ ID command (the command then
        // waits HLT) and down once HUT has passed after a command's execution phase.
        private bool _headLoaded;
        private long _headUnloadAtNs;

        // Per drive: when its SEEK / RECALIBRATE ends, and the ST0 it will report then. A bit
        // in _seekBusyMask is set while that drive is stepping (MSR D0B-D3B).
        private readonly long[] _seekEndNs;
        private readonly StatusRegister0[] _seekEndSt0;
        private byte _seekBusyMask;

        // The C, H and R of the command, reported when a sector is not found.
        private byte _commandCylinder;
        private byte _commandHead;
        private byte _commandSector;

        // The sector whose ID field READ ID found.
        private byte _readIdSector;

        // ── Debug diagnostics (read-only; tooling/tests only, no emulation effect) ──

        /// <summary>Bytes transferred in the current/last DMA sector transfer (debug only).</summary>
        public int DebugBytesTransferred => _bytesTransferred;

        /// <summary>True while a DMA transfer is in progress (debug only).</summary>
        public bool DebugDmaActive => _dmaTransferActive;

        /// <summary>The current sector size in bytes (128 &lt;&lt; N) of the last read/write (debug only).</summary>
        public int DebugSectorSize => _sectorSize;

        /// <summary>The end-of-track (EOT) parameter of the last read/write (debug only).</summary>
        public byte DebugEndOfTrack => _endOfTrack;

        /// <summary>The sector number (R) currently being transferred (debug only).</summary>
        public byte DebugCurrentSector => _currentSector;

        /// <summary>Status Register 1 as a raw byte (debug only) — carries end-of-cylinder / no-data error bits.</summary>
        public byte DebugStatusRegister1 => (byte)_st1;

        // ── Events ───────────────────────────────────────────────────────────────

        /// <summary>Debug-only: raised at the start of a READ DATA command with the raw command-FIFO bytes the FDC parsed (opcode + parameters). Tooling/tests use it to verify command framing; no emulation effect.</summary>
        public event System.Action<byte[]>? OnDebugCommand;

        /// <summary>Raised when the IRQ6 output line changes level. The machine wires this to the PIC's IRQ6 input.</summary>
        public event FdcInterruptHandler? OnIRQ;

        /// <summary>Raised when the DMA request (DRQ) line changes level. The machine wires this to the DMA controller's channel-2 DREQ input.</summary>
        public event FdcDataRequestHandler? OnDRQ;

        // ── Constructor ──────────────────────────────────────────────────────────

        /// <summary>
        /// Construct a uPD765A / 8272A FDC.
        /// </summary>
        /// <param name="startPort">I/O port base address (0x3F0 on the IBM PC).</param>
        /// <param name="length">Number of I/O ports claimed (8 — 0x3F0-0x3F7).</param>
        /// <param name="name">Diagnostic name for logging / UI.</param>
        public UPD765FDC(uint startPort, uint length, string name)
        {
            _startPort = startPort;
            _endPort = startPort + length - 1;
            Name = name;

            _commandFifo = new Queue<byte>();
            _resultFifo = new Queue<byte>();
            _drives = new FloppyDrive[4];
            _currentCylinder = new byte[4];
            _currentHead = new byte[4];
            _physicalCylinder = new byte[4]; // real head position (clamped to track range), see ExecuteSeek
            _diskChange = new bool[4]; // per-drive DSKCHG latch (DIR bit 7), see field remark
            _sectorBuffer = new byte[16384]; // the biggest sector: size code 7, 16384 bytes
            _seekEndNs = new long[4];
            _seekEndSt0 = new StatusRegister0[4];
            _sectorSize = 512;

            for (int i = 0; i < 4; i++)
                _drives[i] = new FloppyDrive();

            Reset();
        }

        // ── Properties ───────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartPort => _startPort;

        /// <inheritdoc/>
        public uint EndPort => _endPort;

        // ── Public methods ─────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => port >= _startPort && port <= _endPort;

        /// <inheritdoc/>
        /// <remarks>The DATA register (0x3F5) read advances the result/execution FIFO, so this read has a side effect; the MSR (0x3F4) read is a pure status poll.</remarks>
        public byte ReadPort(uint port)
        {
            _wake?.Invoke();   // the status moves with time: bring it up to now
            return ReadImpl(port, peek: false);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Side-effect-free debug read — never advances the DATA-register FIFO, and does not wake a sleeping controller:
        /// the clocks it sleeps through change nothing that can be read.
        /// </remarks>
        public override byte PeekPort(uint port) => ReadImpl(port, peek: true);

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            switch ((Upd765InternalRegister)registerIndex)
            {
                case Upd765InternalRegister.Status0: return (byte)_st0;
                case Upd765InternalRegister.Status1: return (byte)_st1;
                case Upd765InternalRegister.Status2: return (byte)_st2;
                case Upd765InternalRegister.Status3: return (byte)_st3;
                case Upd765InternalRegister.Command: return _currentCommand;
                case Upd765InternalRegister.Phase: return (byte)_currentPhase;
                case Upd765InternalRegister.SelectedDrive: return _selectedDrive;
                case Upd765InternalRegister.DataRate: return _dataRate;
                case Upd765InternalRegister.StepRate: return _stepRateTime;
                case Upd765InternalRegister.HeadUnload: return _headUnloadTime;
                case Upd765InternalRegister.HeadLoad: return _headLoadTime;
                case Upd765InternalRegister.NonDma: return _nonDmaMode ? (byte)1 : (byte)0;
            }
            int drive = registerIndex & 3;
            switch (registerIndex & ~3)
            {
                case (int)Upd765InternalRegister.PresentCylinder0: return _currentCylinder[drive];
                case (int)Upd765InternalRegister.HeadPosition0: return _physicalCylinder[drive];
                default: return 0;
            }
        }

        /// <inheritdoc/>
        public void WritePort(uint port, byte value)
        {
            _wake?.Invoke();   // a write can start a command, a seek or a reset
            Upd765Register reg = (Upd765Register)(port - _startPort);
            switch (reg)
            {
                case Upd765Register.DigitalOutput: // 0x3F2 DOR
                    WriteDigitalOutputRegister(value);
                    break;

                case Upd765Register.Data: // 0x3F5 DATA FIFO
                    WriteDataRegister(value);
                    break;

                case Upd765Register.DataRateSelect: // 0x3F6 DSR — bits 1-0 select the data rate
                    // The other DSR bits (software reset, power down, precompensation) are
                    // not modelled.
                    _dataRate = (byte)(value & 0x03);
                    break;

                case Upd765Register.DigitalInput: // 0x3F7 CCR — bits 1-0 select the data rate (PC/AT)
                    _dataRate = (byte)(value & 0x03);
                    break;
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// This is the chip (hardware) reset, so the data rate goes back to 250 kbit/s
        /// (Intel 82077AA datasheet, DSR). A software reset through DOR bit 2 runs
        /// <see cref="ResetController"/> and keeps the selected rate: NOT VERIFIED — the
        /// datasheet text on what a software reset does to the rate was not available.
        /// </remarks>
        public override void Reset()
        {
            _wake?.Invoke();   // the disk keeps turning through a reset: count the time first
            _dataRate = DataRate250Kbps;
            ResetController();
        }

        /// <summary>
        /// The controller state a reset clears (both the chip reset and the DOR software
        /// reset): command phase, FIFOs, status registers, the SPECIFY values, transfers.
        /// </summary>
        private void ResetController()
        {
            _currentPhase = FdcPhase.Idle;
            _msr = MainStatusRegister.RQM;        // ready for a command
            _dor = DigitalOutputRegister.NRESET;  // start in normal (non-reset) state
            // NOTE: the per-drive DSKCHG change-line latch (_diskChange) is intentionally NOT
            // cleared here — it is a drive signal, not controller state, and a controller
            // reset (DOR bit 2) does not clear a real drive's change line.
            _st0 = 0;
            _st1 = 0;
            _st2 = 0;
            _st3 = 0;

            _commandFifo.Clear();
            _resultFifo.Clear();
            _currentCommand = 0;
            _expectedParameterCount = 0;

            _selectedDrive = 0;
            _bytesTransferred = 0;

            _irqPending = false;
            _lastIRQLineState = false;
            _resetSenseMask = 0;
            _seekSensePending = false;

            // Default SPECIFY values
            _stepRateTime = 0x0C;   // 4 ms
            _headUnloadTime = 0x0F; // 240 ms
            _headLoadTime = 0x01;   // 2 ms
            _nonDmaMode = false;

            _dmaBufferIndex = 0;
            _dmaBytesRemaining = 0;
            _dmaTransferActive = false;
            _writeInProgress = false;
            _idDisk = null;
            _formatting = false;

            _currentSector = 0;
            _endOfTrack = 0;
            _sectorSizeCode = 0;
            _multiTrack = false;

            // A reset ends any timed step, unloads the head and stops every seek. The disk
            // keeps turning, so _timeNs is not reset.
            _step = TimedStep.None;
            _byteWaiting = false;
            _headLoaded = false;
            _seekBusyMask = 0;
            for (int i = 0; i < 4; i++)
            {
                _seekEndNs[i] = 0;
                _seekEndSt0[i] = 0;
            }
        }

        /// <summary>
        /// Advance the controller by one microsecond: end seeks whose step pulses are done, run
        /// the timed step of a read or write, unload the head, and raise a pending interrupt.
        /// </summary>
        /// <remarks>
        /// After a sleep the call stands for every microsecond the controller slept through as
        /// well (<see cref="SchedulerTick.Clocks"/>). Those only counted time
        /// (<see cref="ClocksUntilWork"/>), so the time moves on by all of them and the checks
        /// run once, for the last one, as they would have on that microsecond.
        /// </remarks>
        /// <param name="tick">
        /// Per-tick scheduler payload: the number of microseconds it stands for.
        /// </param>
        public override void Clock(in SchedulerTick tick)
        {
            // A default tick (clock count 0, as a caller clocking by hand may pass) has always
            // meant one microsecond.
            long clocks = tick.Clocks < 1 ? 1 : tick.Clocks;
            _timeNs += ClockPeriodNs * clocks;

            if (_seekBusyMask != 0)
                EndFinishedSeeks();

            if (_step != TimedStep.None)
            {
                if (_timeNs >= _stepAtNs)
                    RunTimedStep();
            }
            else if (_headLoaded && _timeNs >= _headUnloadAtNs)
            {
                _headLoaded = false;
            }

            // Fire a pending IRQ (for example one held back while DMA/IRQ enable was off).
            if (_irqPending)
                UpdateIRQLine();
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz) => _wake = wake;

        /// <summary>
        /// How many of the next microseconds only count time.
        /// </summary>
        /// <remarks>
        /// <para>A microsecond does more than count when, after its time is added, a seek's
        /// step pulses are done, the timed step of a read or write is due, the head unload
        /// time has passed with no step waiting, or a pending interrupt has not reached the
        /// line yet. Those are exactly the checks <see cref="Clock"/> makes, so the answer
        /// stops on the first microsecond where one of them comes true, and the controller
        /// acts on the same microsecond as one clocked every microsecond.</para>
        /// <para>Nothing else changes with time on its own: commands, results, the DMA and the
        /// digital output register all come from outside, and each of those wakes the
        /// controller before it acts.</para>
        /// </remarks>
        /// <returns>
        /// 0 when the next microsecond has work, the number of microseconds to skip, or
        /// <see cref="IWakeableDevice.NoWorkUntilWoken"/> when nothing is timed.
        /// </returns>
        public long ClocksUntilWork()
        {
            // A pending interrupt the line does not show yet is raised on the next clock.
            if (_irqPending && IrqLineWanted() != _lastIRQLineState)
                return 0;

            long nextNs = long.MaxValue;
            if (_seekBusyMask != 0)
            {
                for (int d = 0; d < 4; d++)
                {
                    if ((_seekBusyMask & (1 << d)) != 0 && _seekEndNs[d] < nextNs)
                        nextNs = _seekEndNs[d];
                }
            }
            if (_step != TimedStep.None)
            {
                if (_stepAtNs < nextNs)
                    nextNs = _stepAtNs;
            }
            else if (_headLoaded && _headUnloadAtNs < nextNs)
            {
                nextNs = _headUnloadAtNs;
            }
            if (nextNs == long.MaxValue)
                return IWakeableDevice.NoWorkUntilWoken;

            // Clock n brings the time to _timeNs + n microseconds; the first n that reaches
            // nextNs is the work, and the n - 1 before it only count.
            long aheadNs = nextNs - _timeNs;
            if (aheadNs <= 0)
                return 0;
            return (aheadNs - 1) / ClockPeriodNs;
        }

        /// <summary>
        /// Load a floppy disk image file into the specified drive, auto-detecting the
        /// geometry from the file size (360KB / 720KB / 1.2MB / 1.44MB).
        /// </summary>
        /// <param name="drive">Drive number (0-3, where 0=A:, 1=B:).</param>
        /// <param name="imagePath">Full path to the disk image file.</param>
        /// <returns>True when the image loaded; false when the drive number is invalid, the file is missing, or loading failed.</returns>
        public bool LoadDiskImage(int drive, string imagePath)
        {
            if (drive < 0 || drive >= 4)
                return false;

            FloppyDrive disk = new FloppyDrive();
            if (disk.LoadFromFile(imagePath))
            {
                _drives[drive] = disk;
                _diskChange[drive] = true;    // newly inserted media → DSKCHG asserted until a step
                _physicalCylinder[drive] = 0; // assume the head sits at track 0 on insertion
                return true;
            }

            return false;
        }

        // ── IStorageCallbackReceiver (StorageManager block-device backing) ───
        // Lets the machine's block-device manager (StorageManager) own the disk image
        // and feed sectors through the callbacks instead of the chip holding its own
        // FileStream. Wired by MachineBase.AddController; per drive a StorageManager
        // mount is bound with MountStorageBackedDrive. The legacy LoadDiskImage path
        // (its own stream) is untouched for hosts that do not use the manager.

        private string _storageControllerId = string.Empty;
        private BlockReadDelegate? _storageRead;
        private BlockWriteDelegate? _storageWrite;
        private IsMountedDelegate? _storageIsMounted;
        private DeviceInfoDelegate? _storageDeviceInfo;

        /// <inheritdoc/>
        public int StorageSlotCount => _drives.Length;

        /// <inheritdoc/>
        public void WireStorageCallbacks(
            string controllerId,
            BlockReadDelegate readBlock,
            BlockWriteDelegate writeBlock,
            IsMountedDelegate isMounted,
            DeviceInfoDelegate deviceInfo)
        {
            _storageControllerId = controllerId;
            _storageRead = readBlock;
            _storageWrite = writeBlock;
            _storageIsMounted = isMounted;
            _storageDeviceInfo = deviceInfo;
        }

        /// <summary>
        /// Attach a StorageManager-backed disk to a drive: its sectors flow through the
        /// block-device manager (wired via <see cref="WireStorageCallbacks"/>) rather than
        /// a chip-owned file. Geometry is auto-detected from the image size.
        /// </summary>
        /// <param name="drive">Drive number (0-3, where 0=A:, 1=B:).</param>
        /// <param name="imageSizeBytes">Total image size in bytes (selects the floppy format).</param>
        /// <param name="writeProtected">When true, guest writes are dropped.</param>
        /// <returns>True when the drive was attached to the block-device backing.</returns>
        public bool MountStorageBackedDrive(int drive, long imageSizeBytes, bool writeProtected)
        {
            if (drive < 0 || drive >= _drives.Length || _storageRead == null || _storageWrite == null)
                return false;

            int unit = drive;
            _drives[drive].MountBlockBacked(
                imageSizeBytes, writeProtected,
                (position, count) => _storageRead(_storageControllerId, unit, position, count),
                (position, data) => _storageWrite(_storageControllerId, unit, position, data));
            _diskChange[drive] = true;    // newly mounted media → DSKCHG asserted until a step
            _physicalCylinder[drive] = 0; // assume the head sits at track 0 on insertion
            return true;
        }

        /// <summary>
        /// Install (or re-type) a PHYSICAL floppy drive in a slot so it is present for the
        /// AT BIOS POST diskette-detect even with no diskette inserted. The machine calls
        /// this at construction to match the CMOS floppy-type byte (0x10): a drive that CMOS
        /// declares must physically answer SEEK/SENSE, otherwise POST prints "DISKETTE DRIVES
        /// OR TYPES MISMATCH ERROR - RUN SETUP". Only ejecting the IMAGE (not the drive)
        /// leaves the drive installed and simply not-ready.
        /// </summary>
        /// <param name="drive">Drive number (0-3, where 0=A:, 1=B:).</param>
        /// <param name="tracks">Physical track count (40 = 360 KB, 80 = 720 KB/1.2 MB/1.44 MB).</param>
        /// <param name="heads">Physical head count (2 = double-sided).</param>
        public void InstallDrive(int drive, int tracks, int heads)
        {
            if (drive >= 0 && drive < 4)
                _drives[drive].Install(tracks, heads);
        }

        /// <summary>
        /// Eject the DISKETTE from the specified drive, marking it not-ready and setting the
        /// disk-change flag. The physical drive stays INSTALLED (a real drive is bolted in;
        /// only the media comes out), so an empty installed drive keeps answering the POST
        /// diskette-detect as present-but-empty rather than vanishing.
        /// </summary>
        /// <param name="drive">Drive number (0-3, where 0=A:, 1=B:).</param>
        public void EjectDisk(int drive)
        {
            if (drive >= 0 && drive < 4)
            {
                _drives[drive].EjectMedia();
                _diskChange[drive] = true; // door opened / media removed → DSKCHG latched
            }
        }

        /// <summary>
        /// Report whether the specified drive has a disk loaded and ready (the ST3.RY signal).
        /// </summary>
        /// <param name="drive">Drive number (0-3, where 0=A:, 1=B:).</param>
        /// <returns>True when the drive holds a ready disk; false when empty or out of range.</returns>
        public bool IsDriveReady(int drive)
        {
            if (drive >= 0 && drive < 4)
                return _drives[drive].Ready;
            return false;
        }

        /// <summary>
        /// DMA read — called by the DMA controller to fetch one byte during a sector read.
        /// </summary>
        /// <remarks>
        /// The controller raises DRQ when a byte has come off the disk (one byte time apart, see
        /// <see cref="RunTimedStep"/>); this read hands it over and drops DRQ until the next byte.
        /// A read with no byte waiting gets the data register as it stands and moves nothing.
        /// </remarks>
        /// <returns>The byte off the disk, or 0xFF when no transfer is active.</returns>
        public byte DmaRead()
        {
            _wake?.Invoke();   // the DMA moves a byte: bring the controller up to now
            if (!_dmaTransferActive)
                return 0xFF;

            if (!_byteWaiting)
                return _dataLatch;

            _byteWaiting = false;
            _dmaBufferIndex++;
            _dmaBytesRemaining--;
            _bytesTransferred++;
            ByteMoved();
            return _dataLatch;
        }

        /// <summary>
        /// DMA write — called by the DMA controller to deliver one byte during a sector write.
        /// </summary>
        /// <remarks>
        /// WRITE DATA is a multi-sector command, like READ DATA: the controller writes sector
        /// R, then R+1, and so on up to EOT, until the DMA's Terminal Count ends the command.
        /// Each sector is written to the image the moment its last byte arrives. The controller
        /// asks for each byte with DRQ, one byte time apart (see <see cref="RunTimedStep"/>); a
        /// byte delivered with no request up is not taken. The step to the next sector is made
        /// at the end of the sector's CRC (<see cref="StepToNextSector"/>, shared with the read
        /// path).
        /// <para>Before 2026-11-02 the write stopped after ONE sector: DRQ dropped with the
        /// DMA count not yet spent, so no Terminal Count and no completion interrupt ever came.
        /// SCO Xenix 286 writes two sectors at a time to its swap area on the floppy and
        /// reported "error on dev floppy ... Insert disk or close floppy door".</para>
        /// </remarks>
        /// <param name="data">The byte the DMA places on the bus.</param>
        public void DmaWrite(byte data)
        {
            _wake?.Invoke();   // the DMA moves a byte: bring the controller up to now
            if (!_dmaTransferActive || !_byteWaiting)
                return;
            if (_formatting)
            {
                TakeFormatByte(data);
                return;
            }

            _byteWaiting = false;
            if (_dmaBufferIndex < _sectorBuffer.Length)
            {
                _sectorBuffer[_dmaBufferIndex] = data;
                _dmaBufferIndex++;
                _dmaBytesRemaining--;
                _bytesTransferred++;
            }
            ByteMoved();

            // The sector's last byte: write it to the image now.
            if (_dmaBytesRemaining <= 0)
            {
                bool success = _idDisk != null
                    ? WriteIdSector()
                    : _drives[_selectedDrive].WriteSector(
                        _currentCylinder[_selectedDrive],
                        _currentHead[_selectedDrive],
                        _currentSector,
                        _sectorBuffer,
                        _sectorSize);
                if (!success)
                {
                    _st1 |= StatusRegister1.DE;
                    EndTransferAbnormally();
                }
            }
        }

        /// <summary>
        /// Move a READ DATA / WRITE DATA transfer to the next sector once the current one is
        /// done: R + 1, and with MT set, from the last sector under head 0 on to sector 1 under
        /// head 1. Past the last sector, or on a sector that is not there, the command ends with
        /// abnormal termination (see <see cref="EndTransferAbnormally"/>).
        /// </summary>
        /// <remarks>
        /// Intel 82077AA datasheet (order 290166-007) section 5.1.1: with the multi-track flag
        /// "a multitrack read or write operation will automatically continue to the first sector
        /// under head 1 when the 82077AA finishes operating on the last sector under head 0";
        /// section 6.2, ST1 bit 7 EN: "tried to access a sector beyond the final sector of the
        /// track ... Will be set if TC is not issued after Read or Write Data Command".
        /// Seen 2026-11-06: Linux 2.0.30 reads a whole cylinder in one command (MT, sectors 1-18,
        /// DMA count for 36 sectors). The old model ran off the end of head 0, dropped the DMA
        /// request and then waited for ever, with no result and no interrupt.
        /// </remarks>
        /// <returns>True when the next sector is ready to transfer; false when the command ended.</returns>
        private bool StepToNextSector()
        {
            _currentSector++;
            if (_currentSector > _endOfTrack)
            {
                if (_multiTrack && _currentHead[_selectedDrive] == 0)
                {
                    _currentHead[_selectedDrive] = 1;
                    _currentSector = 1;
                    _st0 |= StatusRegister0.HD;
                }
                else
                {
                    _st1 |= StatusRegister1.EN;
                    EndTransferAbnormally();
                    return false;
                }
            }
            FloppyDrive disk = _drives[_selectedDrive];
            if (!disk.Ready || !disk.IsValidSector(_currentCylinder[_selectedDrive], _currentHead[_selectedDrive], _currentSector))
            {
                _st1 |= StatusRegister1.ND;
                EndTransferAbnormally();
                return false;
            }
            _dmaBufferIndex = 0;
            _dmaBytesRemaining = _sectorSize;
            return true;
        }

        /// <summary>
        /// End a READ DATA / WRITE DATA transfer before the DMA's Terminal Count: drop the DMA
        /// request, set IC = 01 (abnormal termination) in ST0, and enter the result phase with
        /// its interrupt. The caller has already set the ST1 reason bit (EN, ND or DE).
        /// </summary>
        /// <remarks>
        /// Intel 82077AA datasheet (order 290166-007) section 5.2.4: the INT signal is raised
        /// "upon entering the Result Phase" of READ DATA and WRITE DATA, whatever the outcome.
        /// The old model only dropped the request, so the command never finished.
        /// </remarks>
        private void EndTransferAbnormally()
        {
            _dmaTransferActive = false;
            _writeInProgress = false;
            _byteWaiting = false;
            ByteMoved();
            _st0 = (StatusRegister0)((byte)_st0 & 0x3F); // clear IC
            _st0 |= (StatusRegister0)InterruptCode.Abnormal;
            PrepareResultPhase();
        }

        /// <summary>
        /// Terminal Count — called by the DMA controller when its word count reaches zero.
        /// Ends the DMA transfer; the result phase and its interrupt follow at the end of the
        /// current sector.
        /// </summary>
        /// <remarks>
        /// uPD765 datasheet (NEC, December 1978), READ DATA: "Upon receipt of this signal, the
        /// FDC stops outputting data to the processor, but will continue to read data from the
        /// current sector, check CRC (Cyclic Redundancy Count) bytes, and then at the end of the
        /// sector terminate the Read Data Command." WRITE DATA: "If the Terminal Count signal is
        /// received while a data field is being written then the remainder of the data field is
        /// filled with 00 (zeros)." So the result phase begins once the rest of the sector and
        /// its two CRC bytes have passed the head.
        /// </remarks>
        public void TerminalCount()
        {
            _wake?.Invoke();   // the Terminal Count moves the next timed step
            if (!_dmaTransferActive || _formatting)
                return;
            _dmaTransferActive = false;
            _byteWaiting = false;
            ByteMoved();

            // For a WRITE DATA transfer, a complete sector was already written by DmaWrite
            // when its last byte arrived. Only a sector cut short by the Terminal Count is
            // still in the buffer; commit that one now (using the sector that was being
            // filled, before R is advanced).
            if (_writeInProgress && _dmaBytesRemaining > 0)
            {
                // The rest of the data field is written as zeros (datasheet, above).
                Array.Clear(_sectorBuffer, _dmaBufferIndex, _sectorSize - _dmaBufferIndex);
                bool success = _idDisk != null
                    ? WriteIdSector()
                    : _drives[_selectedDrive].WriteSector(
                        _currentCylinder[_selectedDrive],
                        _currentHead[_selectedDrive],
                        _currentSector,
                        _sectorBuffer,
                        _sectorSize);
                if (!success)
                {
                    _st0 = (StatusRegister0)((byte)_st0 & 0x3F); // clear IC
                    _st0 |= (StatusRegister0)InterruptCode.Abnormal;
                    _st1 |= StatusRegister1.DE;
                }
            }
            _writeInProgress = false;

            // Per the datasheet the result R field holds the NEXT sector to be transferred.
            // If TC lands on a sector boundary (no bytes remaining) advance R; if it lands
            // mid-sector keep the current sector (incomplete). R is not wrapped at the track
            // boundary — the BIOS computes sectors_read = R_end - R_start and subtracts.
            if (_dmaBytesRemaining == 0)
            {
                _currentSector++;
                _idR++;
            }

            _step = TimedStep.FinishSector;
            _stepAtNs = _sectorDataStartNs + (_sectorSize + DataCrcBytes) * ByteTimeNs();
        }

        // ── Private methods — I/O read dispatch (DRY peek) ──────────────────────────

        private byte ReadImpl(uint port, bool peek)
        {
            Upd765Register reg = (Upd765Register)(port - _startPort);
            switch (reg)
            {
                case Upd765Register.StatusRegisterA: // 0x3F0 SRA (not modelled)
                    return 0x00;

                case Upd765Register.StatusRegisterB: // 0x3F1 SRB (not modelled)
                    return 0x00;

                case Upd765Register.DigitalOutput: // 0x3F2 DOR
                    return (byte)_dor;

                case Upd765Register.MainStatus: // 0x3F4 MSR — pure status poll
                    return (byte)_msr;

                case Upd765Register.Data: // 0x3F5 DATA FIFO
                    return ReadDataRegister(peek);

                case Upd765Register.DigitalInput: // 0x3F7 DIR
                    return ReadDigitalInputRegister();

                default:
                    return 0xFF;
            }
        }

        // Build the Digital Input Register (DIR, port 0x3F7) read value. Bit 7 (DSKCHG)
        // reflects the SELECTED drive's change line: asserted when the drive is empty (no
        // media to clear it by stepping) OR media changed since the last successful SEEK/
        // RECALIBRATE. The low 7 bits (data-rate readback on a real PS/2 DIR) are not
        // modelled and read 0 — matching the plain IBM PC/AT where only DSKCHG is wired.
        private byte ReadDigitalInputRegister()
        {
            bool ready = _drives[_selectedDrive].Ready;
            // Empty drive → always changed; ready drive → only while the per-drive latch is set.
            bool changed = !ready || _diskChange[_selectedDrive];
            return changed ? (byte)DigitalInputRegister.DSKCHG : (byte)0x00;
        }

        // ── Private methods — DATA register ──────────────────────────────────────

        private byte ReadDataRegister(bool peek)
        {
            if (_currentPhase == FdcPhase.Result)
            {
                if (_resultFifo.Count > 0)
                {
                    // Peek must not advance the FIFO or end the result phase.
                    if (peek)
                        return _resultFifo.Peek();

                    byte result = _resultFifo.Dequeue();
                    if (_resultFifo.Count == 0)
                        EndResultPhase();
                    return result;
                }

                return 0xFF;
            }

            if (_currentPhase == FdcPhase.Execution)
            {
                // Non-DMA mode: the processor takes each byte of a read from the data register (see RequestByte).
                if (_nonDmaMode && _dmaTransferActive && !_writeInProgress && !_formatting)
                    return peek ? _dataLatch : DmaRead();
                return 0x00;
            }

            // The idle and command phases have nothing to read.
            return 0xFF;
        }

        private void WriteDataRegister(byte value)
        {
            if (_currentPhase == FdcPhase.Idle)
            {
                // First byte is the command (low five bits; MT/MFM/SK live in the high bits).
                _currentCommand = (byte)(value & 0x1F);
                _commandFifo.Enqueue(value);
                _expectedParameterCount = GetCommandParameterCount((FdcCommand)_currentCommand);

                if (_expectedParameterCount == 0)
                {
                    ExecuteCommand();
                }
                else
                {
                    _currentPhase = FdcPhase.Command;
                    _msr |= MainStatusRegister.CB; // busy
                }
            }
            else if (_currentPhase == FdcPhase.Command)
            {
                _commandFifo.Enqueue(value);

                // The command byte plus its parameters complete the command.
                if (_commandFifo.Count >= _expectedParameterCount + 1)
                    ExecuteCommand();
            }
            else if (_currentPhase == FdcPhase.Execution && _nonDmaMode && (_writeInProgress || _formatting))
            {
                // Non-DMA mode: the processor hands each byte of a write or of a format to the data register
                // (see RequestByte).
                DmaWrite(value);
            }
        }

        // ── Private methods — DOR ────────────────────────────────────────────────

        private void WriteDigitalOutputRegister(byte value)
        {
            DigitalOutputRegister oldDor = _dor;
            DigitalOutputRegister newDor = (DigitalOutputRegister)value;

            // Detect the controller reset edge BEFORE updating _dor.
            bool wasReset = (oldDor & DigitalOutputRegister.NRESET) == 0;
            bool isNormal = (newDor & DigitalOutputRegister.NRESET) != 0;

            if (wasReset && isNormal)
            {
                // Rising edge — the controller is leaving reset.
                ResetController();

                // glaBIOS expects ST0=0xC0 (ready changed, IC=11) after reset.
                _st0 = (StatusRegister0)InterruptCode.PollingTermination; // 0xC0
                // One queued "ready changed" status per drive, read back as C0h..C3h.
                _resetSenseMask = 0x0F;

                _irqPending = true;
            }
            else if (!isNormal)
            {
                // Controller entering reset: a command in progress stops, the head unloads and
                // the seeks stop.
                _commandFifo.Clear();
                _resultFifo.Clear();
                _currentPhase = FdcPhase.Idle;
                _irqPending = false; // falling edge for the PIC
                if (_dmaTransferActive)
                {
                    _dmaTransferActive = false;
                    UpdateDRQLine(false);
                }
                _writeInProgress = false;
                _step = TimedStep.None;
                _byteWaiting = false;
                _headLoaded = false;
                _seekBusyMask = 0;
                _msr &= ~(MainStatusRegister.DRIVE0_BUSY | MainStatusRegister.DRIVE1_BUSY
                    | MainStatusRegister.DRIVE2_BUSY | MainStatusRegister.DRIVE3_BUSY);
            }

            // Set DOR AFTER reset processing so Reset() does not clobber it.
            _dor = newDor;
            _selectedDrive = (byte)(value & 0x03);

            UpdateIRQLine();
        }

        // ── Private methods — IRQ / DRQ line handling ─────────────────────────────

        private void UpdateIRQLine()
        {
            bool shouldAssertIRQ = IrqLineWanted();

            if (shouldAssertIRQ != _lastIRQLineState)
            {
                _lastIRQLineState = shouldAssertIRQ;
                OnIRQ?.Invoke(shouldAssertIRQ);
            }
        }

        // The level the IRQ line should have now.
        private bool IrqLineWanted()
        {
            // Without the adapter of a PC the INT pin is the line (see UseOwnLines).
            if (_ownLines)
                return _irqPending;

            // IRQ requires both NRESET=1 and DMA_IRQ_EN=1 (per the IBM PC wiring).
            bool controllerNotInReset = (_dor & DigitalOutputRegister.NRESET) != 0;
            bool irqEnabled = (_dor & DigitalOutputRegister.DMA_IRQ_EN) != 0;
            return _irqPending && controllerNotInReset && irqEnabled;
        }

        private void UpdateDRQLine(bool requesting)
        {
            // DRQ propagates only when NRESET=1 and DMA_IRQ_EN=1; without the adapter of a PC the DRQ pin is the
            // line (see UseOwnLines).
            bool dorEnabled = _ownLines || (_dor & (DigitalOutputRegister.NRESET | DigitalOutputRegister.DMA_IRQ_EN))
                == (DigitalOutputRegister.NRESET | DigitalOutputRegister.DMA_IRQ_EN);

            OnDRQ?.Invoke(requesting && dorEnabled);
        }

        // ── Private methods — command dispatch ───────────────────────────────────

        private int GetCommandParameterCount(FdcCommand command)
        {
            switch (command)
            {
                case FdcCommand.READ_DATA:
                case FdcCommand.WRITE_DATA:
                case FdcCommand.READ_DELETED_DATA:
                case FdcCommand.WRITE_DELETED_DATA:
                case FdcCommand.READ_TRACK:
                    return 8; // H/DS + C + H + R + N + EOT + GPL + DTL

                case FdcCommand.FORMAT_TRACK:
                    return 5; // H/DS + N + SC + GPL + D

                case FdcCommand.SPECIFY:
                    return 2; // SRT/HUT + HLT/ND

                case FdcCommand.SENSE_DRIVE_STATUS:
                    return 1; // H/DS

                case FdcCommand.RECALIBRATE:
                    return 1; // DS

                case FdcCommand.SEEK:
                    return 2; // H/DS + NCN

                case FdcCommand.READ_ID:
                    return 1; // H/DS

                case FdcCommand.SENSE_INTERRUPT:
                    return 0; // none

                default:
                    return 0;
            }
        }

        // The commands that work on the ID fields of a track.
        private static bool IsTrackDiskCommand(FdcCommand command)
        {
            return command == FdcCommand.READ_DATA || command == FdcCommand.READ_DELETED_DATA
                || command == FdcCommand.WRITE_DATA || command == FdcCommand.WRITE_DELETED_DATA
                || command == FdcCommand.FORMAT_TRACK || command == FdcCommand.READ_ID;
        }

        private void ExecuteCommand()
        {
            _currentPhase = FdcPhase.Execution;
            _msr |= MainStatusRegister.CB; // controller busy
            _idDisk = null;
            _formatting = false;

            FdcCommand command = (FdcCommand)_currentCommand;

            // A disk that keeps its ID fields has its own read, write, format and read ID (UPD765FDC.TrackDisk.cs).
            // The two commands for deleted data are built for such a disk only: a plain image has no data marks.
            if (IsTrackDiskCommand(command) && CommandIsForTrackDisk())
            {
                switch (command)
                {
                    case FdcCommand.READ_DATA:
                        ExecuteTransferOnTrackDisk(write: false, deletedCommand: false);
                        break;
                    case FdcCommand.READ_DELETED_DATA:
                        ExecuteTransferOnTrackDisk(write: false, deletedCommand: true);
                        break;
                    case FdcCommand.WRITE_DATA:
                        ExecuteTransferOnTrackDisk(write: true, deletedCommand: false);
                        break;
                    case FdcCommand.WRITE_DELETED_DATA:
                        ExecuteTransferOnTrackDisk(write: true, deletedCommand: true);
                        break;
                    case FdcCommand.FORMAT_TRACK:
                        ExecuteFormatOnTrackDisk();
                        break;
                    default:
                        ExecuteReadIdOnTrackDisk();
                        break;
                }
                return;
            }

            switch (command)
            {
                case FdcCommand.SPECIFY:
                    ExecuteSpecify();
                    break;

                case FdcCommand.SENSE_DRIVE_STATUS:
                    ExecuteSenseDriveStatus();
                    break;

                case FdcCommand.SEEK:
                    ExecuteSeek();
                    break;

                case FdcCommand.RECALIBRATE:
                    ExecuteRecalibrate();
                    break;

                case FdcCommand.SENSE_INTERRUPT:
                    ExecuteSenseInterrupt();
                    break;

                case FdcCommand.READ_DATA:
                    ExecuteReadData();
                    break;

                case FdcCommand.WRITE_DATA:
                    ExecuteWriteData();
                    break;

                case FdcCommand.FORMAT_TRACK:
                    ExecuteFormatTrack();
                    break;

                case FdcCommand.READ_ID:
                    ExecuteReadID();
                    break;

                default:
                    ExecuteInvalidCommand();
                    break;
            }
        }

        // ── Private methods — command implementations ────────────────────────────

        private void ExecuteSpecify()
        {
            // Param 0: command byte, Param 1: SRT/HUT, Param 2: HLT/ND.
            byte[] parameters = _commandFifo.ToArray();
            _stepRateTime = (byte)((parameters[1] >> 4) & 0x0F);
            _headUnloadTime = (byte)(parameters[1] & 0x0F);
            _headLoadTime = (byte)((parameters[2] >> 1) & 0x7F);
            _nonDmaMode = (parameters[2] & 0x01) != 0;

            // SPECIFY has no result phase.
            _commandFifo.Clear();
            _currentPhase = FdcPhase.Idle;
            _msr &= ~MainStatusRegister.CB;
            _msr |= MainStatusRegister.RQM;
        }

        private void ExecuteSenseDriveStatus()
        {
            // Param 0: command byte, Param 1: H/DS.
            byte[] parameters = _commandFifo.ToArray();
            byte hds = parameters[1];
            byte drive = (byte)(hds & 0x03);
            byte head = (byte)((hds >> 2) & 0x01);

            _selectedDrive = drive;
            int line = DriveOfUnit(drive);
            FloppyDrive disk = _drives[line];

            _st3 = (StatusRegister3)drive; // US0/US1
            if (head != 0)
                _st3 |= StatusRegister3.HD;

            // The drive-PRESENCE signals — track-0 sensor (T0) and two-sided (TS) — belong to
            // the physical drive and answer whenever a drive is INSTALLED, with or without a
            // diskette. The MEDIA signals — ready (RY) and write-protect (WP) — need a diskette
            // and gate on Ready.
            //
            // This split is what lets the AT BIOS POST diskette-detect agree with the CMOS
            // floppy-type byte (0x10). The Award POST walks EACH drive with SEEK + SENSE DRIVE
            // STATUS and treats a drive whose T0/two-sided signals respond as INSTALLED. An
            // installed-but-EMPTY drive (image ejected / never inserted) must STILL report
            // T0/TS — otherwise POST sees fewer drives than CMOS declares and prints "DISKETTE
            // DRIVES OR TYPES MISMATCH ERROR - RUN SETUP". Conversely an un-installed drive
            // (e.g. B: = none in CMOS) reports NOTHING so POST does not over-count.
            if (disk.Installed)
            {
                // T0 reflects the PHYSICAL head position (clamped to the track range in
                // ExecuteSeek), so a 40-track drive seeked past its limit reads T0 early.
                if (_physicalCylinder[line] == 0)
                    _st3 |= StatusRegister3.T0;
                // TS is a drive signal: a single-sided diskette in a two-sided drive still
                // reports two-sided, so this reads the drive's heads, not the diskette's.
                if (disk.PhysicalHeads > 1)
                    _st3 |= StatusRegister3.TS;

                // Media-dependent signals only when a diskette is actually loaded.
                if (disk.Ready)
                {
                    _st3 |= StatusRegister3.RY;
                    // A disk that keeps its ID fields says itself whether it is protected.
                    if (disk.TrackDisk != null ? disk.TrackDisk.IsWriteProtected : disk.WriteProtected)
                        _st3 |= StatusRegister3.WP;
                }
                else if (EmptyDriveReadsWriteProtected)
                {
                    _st3 |= StatusRegister3.WP;
                }
            }

            _commandFifo.Clear();
            _resultFifo.Enqueue((byte)_st3);
            EnterResultPhase();
        }

        private void ExecuteSeek()
        {
            // Param 0: command byte, Param 1: H/DS, Param 2: NCN.
            byte[] parameters = _commandFifo.ToArray();
            byte hds = parameters[1];
            byte drive = (byte)(hds & 0x03);
            byte head = (byte)((hds >> 2) & 0x01);
            byte newCylinder = parameters[2];

            _selectedDrive = drive;

            // uPD765 datasheet (NEC, December 1978), SEEK: step pulses go out at the SRT rate
            // until PCN equals NCN, one pulse per cylinder of difference.
            int steps = Math.Abs(newCylinder - _currentCylinder[drive]);

            // Model the PHYSICAL head position, clamped to the drive's track range, so the
            // T0 (track-0) sensor reflects where the head REALLY is — not just the commanded
            // cylinder. A 40-track 360 KB drive jams its head against the inner stop when
            // seeked past track 39; a subsequent "outward" seek then lands the head on track 0
            // EARLY (it ran out of travel). The AT BIOS exploits exactly this: it seeks to a
            // high track (e.g. 50) then walks the head outward, watching when T0 first asserts,
            // to tell a 40-track (360 KB) drive from an 80-track (720K/1.2M/1.44M) one and
            // verify it against the CMOS floppy-type byte (0x10). Without the clamp every
            // mounted drive looked like an 80-track drive, so a 360 KB image was reported as a
            // "DISKETTE DRIVES OR TYPES MISMATCH". The FDC's internal PCN below still tracks
            // the commanded cylinder (sector I/O is unaffected). Gated on INSTALLED (not media)
            // so the POST track-walk type-detect also works on an empty installed drive.
            // The step pulses reach the drive the adapter selects (AdapterSelectedDrive), which
            // is not always the unit named in the command.
            int stepped = AdapterSelectedDrive();
            if (stepped >= 0 && _drives[stepped].Installed)
            {
                int maxTrack = _drives[stepped].Tracks - 1;
                if (maxTrack < 0) maxTrack = 0;
                int delta = newCylinder - _currentCylinder[drive];      // signed step count + direction
                int phys = _physicalCylinder[stepped] + delta;
                if (phys < 0) phys = 0;                                  // jammed at the track-0 stop
                else if (phys > maxTrack) phys = maxTrack;               // jammed at the inner stop
                _physicalCylinder[stepped] = (byte)phys;
            }

            _currentHead[drive] = head;
            _currentCylinder[drive] = newCylinder;

            // A head step on a drive with media present clears that drive's change-line
            // latch (DSKCHG). Empty drives keep DSKCHG asserted — see ReadDigitalInputRegister.
            if (stepped >= 0 && _drives[stepped].Ready)
                _diskChange[stepped] = false;

            // Build ST0 for the interrupt.
            _st0 = (StatusRegister0)drive; // US0/US1
            if (head != 0)
                _st0 |= StatusRegister0.HD;
            _st0 |= StatusRegister0.SE; // seek end
            _st0 |= (StatusRegister0)InterruptCode.Normal;

            // SEEK has no result phase; its interrupt comes when the stepping is done.
            _commandFifo.Clear();
            _currentPhase = FdcPhase.Idle;
            _msr &= ~MainStatusRegister.CB;
            _msr |= MainStatusRegister.RQM;
            StartSeek(drive, steps, _st0);
        }

        private void ExecuteRecalibrate()
        {
            // Param 0: command byte, Param 1: DS.
            byte[] parameters = _commandFifo.ToArray();
            byte drive = (byte)(parameters[1] & 0x03);

            _selectedDrive = drive;
            _currentCylinder[drive] = 0;   // PCN → 0

            // uPD765 datasheet (NEC, December 1978), RECALIBRATE: "As long as the Track 0 signal
            // is low, the Direction signal remains 1 (high) and Step Pulses are issued", at most
            // 77 of them; then SE and EC are set. A drive that is not there never answers.
            // The step pulses go to, and the track-0 line comes from, the drive the adapter
            // selects (AdapterSelectedDrive), not the unit named in the command.
            int stepped = AdapterSelectedDrive();
            int steps;
            bool reachedTrack0;
            if (stepped >= 0 && _drives[stepped].Installed)
            {
                int phys = _physicalCylinder[stepped];
                steps = phys < RecalibrateMaxSteps ? phys : RecalibrateMaxSteps;
                reachedTrack0 = phys <= RecalibrateMaxSteps;
                _physicalCylinder[stepped] = (byte)(phys - steps);
            }
            else
            {
                steps = RecalibrateMaxSteps;
                reachedTrack0 = false;
            }

            // Stepping to track 0 with media present clears the change-line latch (DSKCHG).
            // The AT BIOS POST relies on this to confirm a CMOS-configured drive is real.
            if (stepped >= 0 && _drives[stepped].Ready)
                _diskChange[stepped] = false;

            _st0 = (StatusRegister0)drive; // US0/US1
            _st0 |= StatusRegister0.SE;    // seek end
            if (reachedTrack0)
            {
                _st0 |= (StatusRegister0)InterruptCode.Normal;
            }
            else
            {
                _st0 |= StatusRegister0.UC; // equipment check: no track 0 after 77 steps
                _st0 |= (StatusRegister0)InterruptCode.Abnormal;
            }

            // RECALIBRATE has no result phase; its interrupt comes when the stepping is done.
            _commandFifo.Clear();
            _currentPhase = FdcPhase.Idle;
            _msr &= ~MainStatusRegister.CB;
            _msr |= MainStatusRegister.RQM;
            StartSeek(drive, steps, _st0);
        }

        /// <summary>
        /// SENSE INTERRUPT STATUS: report ONE pending interrupt condition as ST0 + PCN, or the
        /// single byte 80h when none is pending.
        /// </summary>
        /// <remarks>
        /// <para>Intel 82077AA datasheet (order 290166-007) section 5.2.4, page 31: "If a SENSE
        /// INTERRUPT STATUS command is issued when no active interrupt condition is present the
        /// status register ST0 will return a value of 80H (invalid command)"; section 4.1: an
        /// invalid command reads back one result byte of 80H. Section 8.2, page 41: after a
        /// reset four of these are needed, one per drive.</para>
        /// <para>Order when both kinds are pending: a seek end first, then the after-reset
        /// statuses. NOT VERIFIED against the datasheet, which does not say what happens when a
        /// SEEK or RECALIBRATE is issued before the four after-reset statuses are read. Chosen
        /// because PC BIOSes that read only ONE status after a reset and then recalibrate work
        /// on real controllers, so the recalibrate's own status must come back first.</para>
        /// <para>Seen 2026-11-06: Linux 2.0.30's floppy interrupt handler keeps issuing this
        /// command until the answer is not two bytes. The old model answered C0h + PCN every
        /// time, so the kernel looped in it for ever after "Floppy drive(s): fd0 is 1.44M".</para>
        /// </remarks>
        /// <summary>
        /// The drive the adapter's select lines pick: digital-output register bits 0-1, and only
        /// while that drive's motor bit is set.
        /// </summary>
        /// <returns>The drive number 0-3, or -1 when no drive is selected (its motor is off).</returns>
        /// <remarks>
        /// IBM Personal Computer XT Technical Reference, April 1983, "5-1/4 Inch Diskette Drive
        /// Adapter", Digital-Output Register: "Bits 0 and 1: These bits are decoded by the
        /// hardware to select one drive if its motor is on"; bits 4-7: "If a bit is clear, the
        /// associated motor is off, and the drive cannot be selected." The step, direction and
        /// track-0 lines run to the drive selected that way; the controller's own unit-select
        /// outputs (US0, US1) only show in its status bytes. IBM's XT BIOS of 1986 relies on
        /// it: its power-on test recalibrates with a unit number left over in DI (2 here) while
        /// the DOR selects drive 0 with its motor on, and passes on a real XT. Only SEEK and
        /// RECALIBRATE pick their drive this way so far (Nuget/BUGS.md, "uPD765 drive select").
        /// </remarks>
        private int AdapterSelectedDrive()
        {
            // Without the adapter of a PC the unit select lines of the command pick the drive (see UseOwnLines).
            if (_ownLines)
                return DriveOfUnit(_selectedDrive);

            int d = (int)(_dor & (DigitalOutputRegister.DSEL0 | DigitalOutputRegister.DSEL1));
            return ((byte)_dor & (0x10 << d)) != 0 ? d : -1;
        }

        private void ExecuteSenseInterrupt()
        {
            _irqPending = false;
            UpdateIRQLine(); // deassert the IRQ line

            _commandFifo.Clear();
            if (_seekSensePending)
            {
                _seekSensePending = false;
                _resultFifo.Enqueue((byte)_seekSenseSt0);
                _resultFifo.Enqueue(_currentCylinder[_seekSenseDrive]);
            }
            else if (_resetSenseMask != 0)
            {
                byte drive = 0;
                while ((_resetSenseMask & (1 << drive)) == 0)
                {
                    drive++;
                }
                _resetSenseMask &= (byte)~(1 << drive);
                _resultFifo.Enqueue((byte)((byte)InterruptCode.PollingTermination | drive)); // C0h + drive
                _resultFifo.Enqueue(_currentCylinder[drive]);
            }
            else
            {
                _resultFifo.Enqueue((byte)InterruptCode.Invalid); // 80h, one byte
            }
            EnterResultPhase();
        }

        private void ExecuteReadData()
        {
            // Param 0: MT/MFM/SK + command; 1: H/DS; 2: C; 3: H; 4: R; 5: N; 6: EOT; 7: GPL; 8: DTL.
            byte[] parameters = _commandFifo.ToArray();
            OnDebugCommand?.Invoke(parameters);
            byte mt = (byte)((parameters[0] >> 7) & 0x01);
            byte hds = parameters[1];
            byte drive = (byte)(hds & 0x03);
            byte cylinder = parameters[2];
            byte head = parameters[3];
            byte sector = parameters[4];
            byte sectorSizeCode = parameters[5];
            byte eot = parameters[6];

            _selectedDrive = drive;
            FloppyDrive disk = _drives[drive];

            _sectorSize = 128 << sectorSizeCode; // 0=128,1=256,2=512,3=1024
            _sectorSizeCode = sectorSizeCode;

            _st0 = (StatusRegister0)drive;
            if (head != 0)
                _st0 |= StatusRegister0.HD;
            _st1 = 0;
            _st2 = 0;

            if (!disk.Ready)
            {
                // The drive's ready line is down: the command ends at once.
                _st0 |= (StatusRegister0)InterruptCode.Abnormal;
                _st0 |= StatusRegister0.NR;
                EnterErrorResultNow(cylinder, head, sector, sectorSizeCode);
                return;
            }

            bool rateMatches = disk.MediaDataRate == _dataRate;
            bool sectorExists = rateMatches && disk.IsValidSector(cylinder, head, sector);
            if (sectorExists && !disk.ReadSector(cylinder, head, sector, _sectorBuffer))
            {
                // The image file could not be read (a host error, not a disk error).
                _st0 |= (StatusRegister0)InterruptCode.Abnormal;
                _st1 |= StatusRegister1.DE;
                EnterErrorResultNow(cylinder, head, sector, sectorSizeCode);
                return;
            }

            BeginExecution(cylinder, head, sector);
            long readyAtNs = LoadHead();
            if (!rateMatches)
            {
                // Wrong data rate for this disk's density: no ID field can be read.
                _st1 |= StatusRegister1.MAM;
                StartSectorNotFound(disk, readyAtNs);
                return;
            }
            if (!sectorExists)
            {
                _st1 |= StatusRegister1.ND;
                StartSectorNotFound(disk, readyAtNs);
                return;
            }

            _st0 |= (StatusRegister0)InterruptCode.Normal;
            _bytesTransferred = 0;
            _dmaTransferActive = true;
            _writeInProgress = false;

            _currentCylinder[drive] = cylinder;
            _currentHead[drive] = head;
            _currentSector = sector;
            _endOfTrack = eot;
            _multiTrack = mt != 0;

            // Wait for the sector to come round; then one byte at a time with DRQ.
            StartSectorSearch(disk, readyAtNs);
        }

        private void ExecuteWriteData()
        {
            // Same parameter structure as READ DATA.
            byte[] parameters = _commandFifo.ToArray();
            byte hds = parameters[1];
            byte drive = (byte)(hds & 0x03);
            byte cylinder = parameters[2];
            byte head = parameters[3];
            byte sector = parameters[4];
            byte sectorSizeCode = parameters[5];

            _selectedDrive = drive;
            FloppyDrive disk = _drives[drive];

            _sectorSize = 128 << sectorSizeCode;
            _sectorSizeCode = sectorSizeCode;

            _st0 = (StatusRegister0)drive;
            if (head != 0)
                _st0 |= StatusRegister0.HD;
            _st1 = 0;
            _st2 = 0;

            if (!disk.Ready)
            {
                _st0 |= (StatusRegister0)InterruptCode.Abnormal;
                _st0 |= StatusRegister0.NR;
                EnterErrorResultNow(cylinder, head, sector, sectorSizeCode);
                return;
            }
            if (disk.WriteProtected)
            {
                _st0 |= (StatusRegister0)InterruptCode.Abnormal;
                _st1 |= StatusRegister1.NW;
                EnterErrorResultNow(cylinder, head, sector, sectorSizeCode);
                return;
            }

            BeginExecution(cylinder, head, sector);
            long readyAtNs = LoadHead();
            if (disk.MediaDataRate != _dataRate)
            {
                // Wrong data rate for this disk's density: no ID field can be read.
                _st1 |= StatusRegister1.MAM;
                StartSectorNotFound(disk, readyAtNs);
                return;
            }
            if (!disk.IsValidSector(cylinder, head, sector))
            {
                _st1 |= StatusRegister1.ND;
                StartSectorNotFound(disk, readyAtNs);
                return;
            }

            // The controller collects the sector's bytes through DmaWrite and writes each
            // sector to the image when its last byte arrives.
            _st0 |= (StatusRegister0)InterruptCode.Normal;
            _bytesTransferred = 0;
            _dmaTransferActive = true;
            _writeInProgress = true;

            _currentCylinder[drive] = cylinder;
            _currentHead[drive] = head;
            _currentSector = sector;
            _endOfTrack = parameters[6]; // EOT
            _multiTrack = (parameters[0] & 0x80) != 0;

            // Wait for the sector to come round; then ask for one byte at a time with DRQ.
            StartSectorSearch(disk, readyAtNs);
        }

        private void ExecuteFormatTrack()
        {
            // Param 0: MFM + command; 1: H/DS; 2: N; 3: SC; 4: GPL; 5: D (fill).
            byte[] parameters = _commandFifo.ToArray();
            byte hds = parameters[1];
            byte drive = (byte)(hds & 0x03);
            byte head = (byte)((hds >> 2) & 0x01);
            byte sectorSizeCode = parameters[2];
            byte sectorsPerTrack = parameters[3];

            _selectedDrive = drive;
            FloppyDrive disk = _drives[drive];

            _st0 = (StatusRegister0)drive;
            if (head != 0)
                _st0 |= StatusRegister0.HD;
            _st1 = 0;
            _st2 = 0;

            if (!disk.Ready || disk.WriteProtected)
            {
                _st0 |= (StatusRegister0)InterruptCode.Abnormal;
                if (disk.WriteProtected)
                    _st1 |= StatusRegister1.NW;
            }
            else
            {
                _st0 |= (StatusRegister0)InterruptCode.Normal;
                // A full format would write sector headers and fill data here.
            }

            _commandFifo.Clear();
            _resultFifo.Enqueue((byte)_st0);
            _resultFifo.Enqueue((byte)_st1);
            _resultFifo.Enqueue((byte)_st2);
            _resultFifo.Enqueue(_currentCylinder[drive]);
            _resultFifo.Enqueue(head);
            _resultFifo.Enqueue(sectorsPerTrack);
            _resultFifo.Enqueue(sectorSizeCode);

            _irqPending = true;
            EnterResultPhase();
        }

        private void ExecuteReadID()
        {
            // Param 0: MFM + command; 1: H/DS.
            byte[] parameters = _commandFifo.ToArray();
            byte hds = parameters[1];
            byte drive = (byte)(hds & 0x03);
            byte head = (byte)((hds >> 2) & 0x01);

            _selectedDrive = drive;
            FloppyDrive disk = _drives[drive];

            _st0 = (StatusRegister0)drive;
            if (head != 0)
                _st0 |= StatusRegister0.HD;
            _st1 = 0;
            _st2 = 0;

            // N comes from the mounted media's sector size (512-byte sectors give N=2 for every
            // standard PC format). An empty FloppyDrive keeps its 512 default.
            _sectorSizeCode = disk.SectorSizeCode;

            if (!disk.Ready)
            {
                // An empty drive answers at once with the first sector header. This is the
                // behaviour from before the timing model and is NOT what a controller does
                // with no disk turning (see BUGS.md, "uPD765 timing").
                _st0 |= (StatusRegister0)InterruptCode.Normal;
                _commandFifo.Clear();
                _resultFifo.Enqueue((byte)_st0);
                _resultFifo.Enqueue((byte)_st1);
                _resultFifo.Enqueue((byte)_st2);
                _resultFifo.Enqueue(_currentCylinder[drive]);
                _resultFifo.Enqueue(head);
                _resultFifo.Enqueue(1);
                _resultFifo.Enqueue(_sectorSizeCode);
                _irqPending = true;
                EnterResultPhase();
                return;
            }

            BeginExecution(_currentCylinder[drive], head, 1);
            long readyAtNs = LoadHead();
            if (disk.MediaDataRate != _dataRate)
            {
                // Wrong data rate for this disk's density: no ID field is found.
                _st1 |= StatusRegister1.MAM;
                StartSectorNotFound(disk, readyAtNs);
                return;
            }

            // The first ID field to come under the head after the head is ready.
            long bestNs = long.MaxValue;
            int spt = disk.SectorsPerTrack;
            for (int r = 1; r <= spt; r++)
            {
                long atNs = NextTimeAtTrackByte(disk, readyAtNs, SectorStartOffsetBytes(disk, r));
                if (atNs < bestNs)
                {
                    bestNs = atNs;
                    _readIdSector = (byte)r;
                }
            }
            _st0 |= (StatusRegister0)InterruptCode.Normal;
            _step = TimedStep.ReadIdDone;
            _stepAtNs = bestNs + IdFieldBytes * ByteTimeNs();
        }

        /// <summary>
        /// An unknown command byte: one result byte, 80h, and no interrupt.
        /// </summary>
        /// <remarks>
        /// <para>Intel 82077AA datasheet (order 290166-007) section 4.1: "If it was invalid the
        /// next time the RQM bit in the MSR register is a 1 the DIO and CB bits will also be 1
        /// indicating the FIFO must be read. A result byte of 80H will be read out of the FIFO
        /// indicating an invalid command was issued." Section 5.2.4, page 31, lists every cause
        /// of the INT signal (result phase of the read / write / format / verify commands, end
        /// of SEEK / RELATIVE SEEK / RECALIBRATE, non-DMA data transfer); an invalid command is
        /// not one of them.</para>
        /// <para>Seen 2026-11-06: Linux 2.0.30 sends DUMPREGS (0Eh) to tell an 8272A / 765 (which
        /// answers 80h) from newer controllers. The old model ORed the drive number into the
        /// byte and raised an interrupt; the kernel's interrupt handler read the 80h before the
        /// probe could, and the kernel printed "floppy0: no floppy controllers found".</para>
        /// </remarks>
        private void ExecuteInvalidCommand()
        {
            _st0 = (StatusRegister0)InterruptCode.Invalid;

            _commandFifo.Clear();
            _resultFifo.Enqueue((byte)_st0);

            EnterResultPhase();
        }

        // ── Private methods — timing ─────────────────────────────────────────────

        /// <summary>
        /// Enter the execution phase of a read or write and remember the command's C, H and R.
        /// </summary>
        /// <param name="cylinder">The C of the command.</param>
        /// <param name="head">The H of the command.</param>
        /// <param name="sector">The R of the command.</param>
        private void BeginExecution(byte cylinder, byte head, byte sector)
        {
            _commandCylinder = cylinder;
            _commandHead = head;
            _commandSector = sector;
            _commandFifo.Clear();
            _currentPhase = FdcPhase.Execution;
            _msr |= MainStatusRegister.CB;
            _msr &= ~MainStatusRegister.RQM;

            // NEC's application note for the uPD765 (March 1979), Table 2, bit DB5: "The FDC is in the non-DMA
            // mode. This bit is set only during execution mode. When DB5 goes low, execution phase has ended."
            if (_nonDmaMode)
                _msr |= MainStatusRegister.NDMA;
        }

        /// <summary>
        /// Load the head for a read or write, and say when the read or write may start.
        /// </summary>
        /// <remarks>
        /// uPD765 datasheet (NEC, December 1978), READ DATA: "the FDC loads the head (if it is
        /// in the unloaded state), waits the specified head settling time (defined in the
        /// Specify Command), and begins reading ID Address Marks and ID fields". A head still
        /// loaded from the last command (HUT not yet over) saves that wait.
        /// </remarks>
        /// <returns>The time the head is ready, in nanoseconds of controller time.</returns>
        private long LoadHead()
        {
            _headUnloadAtNs = long.MaxValue; // no unload while a command runs
            if (_headLoaded)
                return _timeNs;
            _headLoaded = true;
            return _timeNs + HeadLoadNs();
        }

        /// <summary>
        /// Start the step pulses of a SEEK or RECALIBRATE; the drive is busy until they are done.
        /// </summary>
        /// <param name="drive">The drive that steps.</param>
        /// <param name="steps">The number of step pulses.</param>
        /// <param name="st0">The ST0 that SENSE INTERRUPT STATUS reports once the seek ends.</param>
        private void StartSeek(byte drive, int steps, StatusRegister0 st0)
        {
            _seekEndSt0[drive] = st0;
            _seekEndNs[drive] = _timeNs + steps * StepRateNs();
            _seekBusyMask |= (byte)(1 << drive);
            _msr |= (MainStatusRegister)(1 << drive); // D0B-D3B: drive busy while seeking
        }

        /// <summary>
        /// End every seek whose step pulses are done: clear the drive's busy bit, queue its
        /// status for SENSE INTERRUPT STATUS and raise the interrupt.
        /// </summary>
        private void EndFinishedSeeks()
        {
            for (int d = 0; d < 4; d++)
            {
                byte bit = (byte)(1 << d);
                if ((_seekBusyMask & bit) == 0 || _timeNs < _seekEndNs[d])
                    continue;
                _seekBusyMask &= (byte)~bit;
                _msr &= ~(MainStatusRegister)bit;
                _seekSenseSt0 = _seekEndSt0[d];
                _seekSenseDrive = (byte)d;
                _seekSensePending = true;
                _irqPending = true;
                UpdateIRQLine();
            }
        }

        /// <summary>
        /// Wait for sector R (<see cref="_currentSector"/>) to come under the head, from
        /// <paramref name="fromNs"/> on, and schedule its first data byte.
        /// </summary>
        /// <param name="disk">The drive being read or written.</param>
        /// <param name="fromNs">The earliest time the controller can see the sector's ID field.</param>
        private void StartSectorSearch(FloppyDrive disk, long fromNs)
        {
            long startNs = NextTimeAtTrackByte(disk, fromNs, SectorStartOffsetBytes(disk, _currentSector));
            _sectorDataStartNs = startNs + DataFieldOffsetBytes * ByteTimeNs();
            _byteSlot = 0;
            _dmaBufferIndex = 0;
            _dmaBytesRemaining = _sectorSize;
            ScheduleNextByte();
        }

        /// <summary>
        /// Schedule the next data byte of the sector, or the end of its CRC after the last one.
        /// </summary>
        /// <remarks>
        /// A data byte is ready one byte time after it starts under the head: 8 bit cells at
        /// the data rate in MFM, 32 microseconds at 250 kbit/s.
        /// </remarks>
        private void ScheduleNextByte()
        {
            if (_byteSlot < _sectorSize)
            {
                _step = TimedStep.Transfer;
                _stepAtNs = _sectorDataStartNs + (_byteSlot + 1) * ByteTimeNs();
            }
            else
            {
                _step = TimedStep.SectorEnd;
                _stepAtNs = _sectorDataStartNs + (_sectorSize + DataCrcBytes) * ByteTimeNs();
            }
        }

        /// <summary>
        /// Run the timed step that is due now.
        /// </summary>
        /// <remarks>
        /// uPD765 datasheet (NEC, December 1978), DMA mode: "The uPD765 generates DRQ's (DMA
        /// Requests) when each byte of data is available. The DMA Controller responds to this
        /// request with both a DACK = 0 (DMA Acknowledge) and a RD = 0 (Read signal). When the
        /// DMA Acknowledge signal goes low (DACK = 0) then the DMA Request is reset (DRQ = 0)."
        /// A byte that is still waiting when the next one is due is an overrun: "it is necessary
        /// to have the data available in less than 27 us (FM Mode) or 13 us (MFM Mode). If an
        /// Overrun occurs the FDC ends the command with bits 7 and 6 of Status Register 0 set to
        /// 0 and 1". The datasheet's times are for 500 kbit/s MFM; here the limit is one byte
        /// time at the selected rate.
        /// </remarks>
        private void RunTimedStep()
        {
            switch (_step)
            {
                case TimedStep.Transfer:
                    if (_byteWaiting)
                    {
                        EndWithOverrun();
                        return;
                    }
                    if (!_writeInProgress)
                        _dataLatch = _sectorBuffer[_byteSlot];
                    _byteWaiting = true;
                    _byteSlot++;
                    // Schedule first: the DMA may take the byte and send the Terminal Count
                    // inside the DRQ call, and the Terminal Count sets the next step itself.
                    ScheduleNextByte();
                    RequestByte();
                    return;

                case TimedStep.SectorEnd:
                    if (_byteWaiting)
                    {
                        EndWithOverrun();
                        return;
                    }
                    if (_idDisk != null)
                    {
                        IdSectorEnd();
                        return;
                    }
                    if (!StepToNextSector())
                        return; // ended: end of cylinder or no such sector
                    FloppyDrive disk = _drives[_selectedDrive];
                    if (!_writeInProgress
                        && !disk.ReadSector(_currentCylinder[_selectedDrive], _currentHead[_selectedDrive], _currentSector, _sectorBuffer))
                    {
                        _st1 |= StatusRegister1.DE;
                        EndTransferAbnormally();
                        return;
                    }
                    StartSectorSearch(disk, _timeNs);
                    return;

                case TimedStep.FinishSector:
                    PrepareResultPhase();
                    return;

                case TimedStep.SectorNotFound:
                    _st0 |= (StatusRegister0)InterruptCode.Abnormal;
                    EndWithCommandAddress(_commandSector);
                    return;

                case TimedStep.ReadIdDone:
                    EndWithCommandAddress(_readIdSector);
                    return;

                case TimedStep.IdEnd:
                    PrepareResultPhase();
                    return;

                case TimedStep.FormatByte:
                    FormatByteDue();
                    return;

                case TimedStep.FormatEnd:
                    FormatEnd();
                    return;
            }
        }

        /// <summary>
        /// End a transfer whose byte the DMA did not move in time: ST1 OR, abnormal termination.
        /// </summary>
        private void EndWithOverrun()
        {
            _st1 |= StatusRegister1.OR;
            EndTransferAbnormally();
        }

        /// <summary>
        /// Wait until the index hole has passed twice, then end with the ND or MA already set.
        /// </summary>
        /// <remarks>
        /// uPD765 datasheet (NEC, December 1978), READ DATA: "If the FDC detects the Index Hole
        /// twice without finding the right sector, (indicated in "R"), then the FDC sets the ND
        /// (No Data) flag in Status Register 1"; READ ID: the MA flag is set when no ID address
        /// mark is found before the index hole is encountered for the second time.
        /// </remarks>
        /// <param name="disk">The drive being searched.</param>
        /// <param name="fromNs">The time the search starts (the head is ready).</param>
        private void StartSectorNotFound(FloppyDrive disk, long fromNs)
        {
            long revolutionNs = RevolutionNs(disk);
            long firstIndexNs = fromNs - (fromNs % revolutionNs) + revolutionNs;
            _step = TimedStep.SectorNotFound;
            _stepAtNs = firstIndexNs + revolutionNs;
        }

        /// <summary>
        /// Enter the result phase of a timed command that moved no data: ST0, ST1, ST2 and the
        /// command's C and H with <paramref name="sector"/> and N.
        /// </summary>
        /// <param name="sector">The R to report.</param>
        private void EndWithCommandAddress(byte sector)
        {
            _step = TimedStep.None;
            _headUnloadAtNs = _timeNs + HeadUnloadNs();
            _resultFifo.Clear();
            _resultFifo.Enqueue((byte)_st0);
            _resultFifo.Enqueue((byte)_st1);
            _resultFifo.Enqueue((byte)_st2);
            _resultFifo.Enqueue(_commandCylinder);
            _resultFifo.Enqueue(_commandHead);
            _resultFifo.Enqueue(sector);
            _resultFifo.Enqueue(_sectorSizeCode);
            _irqPending = true;
            UpdateIRQLine();
            EnterResultPhase();
        }

        /// <summary>
        /// Enter the result phase at once, for a command that ends before its execution phase
        /// (drive not ready, write protected, image file not readable).
        /// </summary>
        /// <param name="cylinder">The C of the command.</param>
        /// <param name="head">The H of the command.</param>
        /// <param name="sector">The R of the command.</param>
        /// <param name="sectorSizeCode">The N of the command.</param>
        private void EnterErrorResultNow(byte cylinder, byte head, byte sector, byte sectorSizeCode)
        {
            _commandFifo.Clear();
            _resultFifo.Clear();
            _resultFifo.Enqueue((byte)_st0);
            _resultFifo.Enqueue((byte)_st1);
            _resultFifo.Enqueue((byte)_st2);
            _resultFifo.Enqueue(cylinder);
            _resultFifo.Enqueue(head);
            _resultFifo.Enqueue(sector);
            _resultFifo.Enqueue(sectorSizeCode);
            _irqPending = true;
            EnterResultPhase();
        }

        /// <summary>
        /// The selected data rate in kbit/s.
        /// </summary>
        /// <returns>1000, 500, 300 or 250.</returns>
        private long DataRateKbps()
        {
            switch (_dataRate)
            {
                case DataRate500Kbps:
                    return 500;
                case DataRate300Kbps:
                    return 300;
                case DataRate250Kbps:
                    return 250;
                default:
                    return 1000;
            }
        }

        /// <summary>
        /// The time one MFM byte (8 bit cells) takes to pass the head at the selected rate.
        /// </summary>
        /// <returns>The byte time in nanoseconds: 32000 at 250 kbit/s.</returns>
        private long ByteTimeNs() => 8_000_000L / DataRateKbps();

        /// <summary>
        /// The time one turn of the disk takes.
        /// </summary>
        /// <remarks>
        /// Intel 82077AA datasheet (order 290166-007), Table 9-1 "Standard PC AT Drives and Media
        /// Formats": a 360 KB disk turns at 300 rpm read at 250 kbit/s, and at 360 rpm read at
        /// 300 kbit/s (in a 1.2 MB drive); a 1.2 MB disk turns at 360 rpm at 500 kbit/s. The
        /// 720 KB, 1.44 MB and 2.88 MB disks are not in that table; they are taken as 300 rpm
        /// (see BUGS.md, "uPD765 timing").
        /// </remarks>
        /// <param name="disk">The drive.</param>
        /// <returns>The revolution time in nanoseconds.</returns>
        private long RevolutionNs(FloppyDrive disk)
        {
            long kbps = DataRateKbps();
            if (kbps == 300 || (kbps == 500 && disk.SectorsPerTrack == 15))
                return Revolution360RpmNs;
            return Revolution300RpmNs;
        }

        /// <summary>
        /// The time between two step pulses (SRT).
        /// </summary>
        /// <remarks>
        /// uPD765 datasheet (NEC, December 1978), SPECIFY: SRT is "programmable from 1 to 16 ms
        /// in increments of 1 ms (F = 1 ms, E = 2 ms, D = 3 ms, etc.)"; "Times indicated above
        /// are for an 8 MHz clock, if the clock was reduced to 4 MHz (mini-floppy application)
        /// then all time intervals are increased by a factor of 2". The controller clock follows
        /// the data rate (82077AA datasheet section 9.1: the clocks "need to be prescaled
        /// correspondingly"), so the 8 MHz times hold at 500 kbit/s and scale by 500 / rate; the
        /// 82077AA's Table 5-10 gives the same SRT values for every rate.
        /// </remarks>
        /// <returns>The step time in nanoseconds.</returns>
        private long StepRateNs() => (16 - _stepRateTime) * 1_000_000L * 500 / DataRateKbps();

        /// <summary>
        /// The time from the end of a read or write to the head unloading (HUT).
        /// </summary>
        /// <remarks>
        /// uPD765 datasheet (NEC, December 1978), SPECIFY: HUT "is programmable from 0 to 240 ms
        /// in increments of 16 ms (00 = 0 ms, 01 = 16 ms, 02 = 32 ms, etc.)", at 8 MHz; scaled
        /// by 500 / rate as for <see cref="StepRateNs"/>.
        /// </remarks>
        /// <returns>The head unload time in nanoseconds.</returns>
        private long HeadUnloadNs() => _headUnloadTime * 16_000_000L * 500 / DataRateKbps();

        /// <summary>
        /// The time from the head load signal to the start of a read or write (HLT).
        /// </summary>
        /// <remarks>
        /// uPD765 datasheet (NEC, December 1978), SPECIFY: HLT "is programmable from 2 to 256 ms
        /// in increments of 2 ms (00 = 2 ms, 01 = 4 ms, 02 = 6 ms, etc.)", at 8 MHz; scaled by
        /// 500 / rate as for <see cref="StepRateNs"/>. The 82077AA's Table 5-10 instead gives
        /// 01 = 2 ms and 00 = 256 ms at 500 kbit/s, one step less (see BUGS.md, "uPD765
        /// timing").
        /// </remarks>
        /// <returns>The head load time in nanoseconds.</returns>
        private long HeadLoadNs() => (_headLoadTime + 1) * 2_000_000L * 500 / DataRateKbps();

        /// <summary>
        /// Where sector R starts on the track: the first byte of its sync field, counted in
        /// bytes from the index hole.
        /// </summary>
        /// <remarks>
        /// The layout is Figure 5-1 of the 82077AA datasheet (see the constants at the top).
        /// A disk image keeps only the sector data, so two things are not known and are taken
        /// as follows (see BUGS.md, "uPD765 timing"): the sectors lie in order 1, 2, 3 ... from
        /// the index; and Gap 3 is the FORMAT gap the 82077AA's Table 5-8 gives for the sector
        /// size on a 5.25 inch drive (50h for 512 bytes, the PC-AT value), made smaller when
        /// the sectors would not fit on the track.
        /// </remarks>
        /// <param name="disk">The drive.</param>
        /// <param name="sector">The sector number R, from 1.</param>
        /// <returns>The byte offset from the index hole.</returns>
        private long SectorStartOffsetBytes(FloppyDrive disk, int sector)
        {
            int spt = disk.SectorsPerTrack > 0 ? disk.SectorsPerTrack : 1;
            long trackBytes = RevolutionNs(disk) / ByteTimeNs();
            long fixedBytes = DataFieldOffsetBytes + disk.SectorSize + DataCrcBytes;
            long gap3 = FormatGap3Bytes(disk.SectorSizeCode, spt);
            long room = (trackBytes - TrackHeaderBytes) / spt - fixedBytes;
            if (gap3 > room)
                gap3 = room > 0 ? room : 0;
            return TrackHeaderBytes + (long)(sector - 1) * (fixedBytes + gap3);
        }

        /// <summary>
        /// The FORMAT gap (GPL) from the 82077AA's Table 5-8, 5.25 inch MFM rows.
        /// </summary>
        /// <param name="sectorSizeCode">The sector size code N.</param>
        /// <param name="sectorsPerTrack">The sectors on a track.</param>
        /// <returns>Gap 3 in bytes.</returns>
        private static int FormatGap3Bytes(int sectorSizeCode, int sectorsPerTrack)
        {
            switch (sectorSizeCode)
            {
                case 1:
                    return sectorsPerTrack > 16 ? 0x0C : 0x32; // 256 bytes: 18 or 16 sectors
                case 3:
                    return 0xF0;                               // 1024 bytes
                case 4:
                case 5:
                    return 0xFF;                               // 2048 and 4096 bytes
                default:
                    return 0x50;                               // 512 bytes (PC-AT); 128 has no row
            }
        }

        /// <summary>
        /// The first time, at or after <paramref name="fromNs"/>, that the given byte of the
        /// track comes under the head.
        /// </summary>
        /// <remarks>
        /// The index hole passes at every whole multiple of the revolution time, counted from
        /// the controller's start (see BUGS.md, "uPD765 timing": the spindle is not modelled
        /// apart from that, so the motor bits in the DOR change nothing).
        /// </remarks>
        /// <param name="disk">The drive.</param>
        /// <param name="fromNs">The earliest time.</param>
        /// <param name="byteOffset">The byte on the track, counted from the index hole.</param>
        /// <returns>The time in nanoseconds of controller time.</returns>
        private long NextTimeAtTrackByte(FloppyDrive disk, long fromNs, long byteOffset)
        {
            long revolutionNs = RevolutionNs(disk);
            long angleNs = (byteOffset * ByteTimeNs()) % revolutionNs;
            long atNs = fromNs - (fromNs % revolutionNs) + angleNs;
            if (atNs < fromNs)
                atNs += revolutionNs;
            return atNs;
        }

        // ── Private methods — phase management ───────────────────────────────────

        private void EnterResultPhase()
        {
            _currentPhase = FdcPhase.Result;
            _msr &= ~MainStatusRegister.NDMA; // the execution phase has ended
            _msr |= MainStatusRegister.DIO; // FDC → CPU
            _msr |= MainStatusRegister.RQM; // ready for read
            _msr |= MainStatusRegister.CB;  // still busy
        }

        private void EndResultPhase()
        {
            _currentPhase = FdcPhase.Idle;
            _msr &= ~MainStatusRegister.DIO; // CPU → FDC
            _msr &= ~MainStatusRegister.CB;  // not busy
            _msr |= MainStatusRegister.RQM;  // ready for a command

            // Per the datasheet the IRQ deasserts once all result bytes are read — critical
            // for an edge-triggered 8259A which must see the line go low before the next IRQ.
            _irqPending = false;
            UpdateIRQLine();
        }

        private void PrepareResultPhase()
        {
            // The execution phase is over: the head unloads HUT from now.
            _step = TimedStep.None;
            _headUnloadAtNs = _timeNs + HeadUnloadNs();

            // Result bytes after a data transfer: ST0, ST1, ST2, C, H, R, N.
            _resultFifo.Clear();
            _resultFifo.Enqueue((byte)_st0);
            _resultFifo.Enqueue((byte)_st1);
            _resultFifo.Enqueue((byte)_st2);
            if (_idDisk != null)
            {
                // A disk that keeps its ID fields: the ID register as the command left it.
                _resultFifo.Enqueue(_idC);
                _resultFifo.Enqueue(_idH);
                _resultFifo.Enqueue(_idR);
                _resultFifo.Enqueue(_idN);
            }
            else
            {
                _resultFifo.Enqueue(_currentCylinder[_selectedDrive]);
                _resultFifo.Enqueue(_currentHead[_selectedDrive]);
                _resultFifo.Enqueue(_currentSector); // R — next sector after the last transferred
                _resultFifo.Enqueue(_sectorSizeCode); // N
            }

            _irqPending = true;
            UpdateIRQLine();
            EnterResultPhase();
        }

        // ── Nested types ─────────────────────────────────────────────────────────

        /// <summary>
        /// What a READ DATA, WRITE DATA or READ ID command is waiting for (see RunTimedStep).
        /// </summary>
        private enum TimedStep
        {
            // Nothing timed is running.
            None,

            // The next data byte is due: off the disk (read) or asked for (write).
            Transfer,

            // The CRC after the sector's data has passed: go on to the next sector.
            SectorEnd,

            // After a Terminal Count: the rest of the sector and its CRC have passed.
            FinishSector,

            // The index hole has passed twice without the sector: ND or MA.
            SectorNotFound,

            // READ ID has read the next ID field.
            ReadIdDone,

            // A command on a disk with ID fields ends now without its data: the reason bits are set.
            IdEnd,

            // FORMAT A TRACK asks for the next ID byte.
            FormatByte,

            // FORMAT A TRACK: the index hole has come round, the track is written.
            FormatEnd,
        }

        /// <summary>
        /// A flat-image floppy drive — tracks x heads x sectors x 512 bytes, with automatic
        /// geometry detection from the file size. This is a self-contained model and is NOT
        /// the Western Digital FloppyDisk (a different format model).
        /// </summary>
        internal sealed class FloppyDrive
        {
            private Stream? _diskStream;
            private string _imagePath;

            public FloppyDrive()
            {
                Ready = false;
                WriteProtected = false;
                Tracks = 80;
                Heads = 2;
                SectorsPerTrack = 18;
                SectorSize = 512;
                Installed = false;
                PhysicalTracks = 80;
                PhysicalHeads = 2;
                _imagePath = string.Empty;
            }

            /// <summary>
            /// Whether a PHYSICAL drive occupies this slot, independent of whether a
            /// diskette is inserted. A real PC/AT floppy drive is always present (it is
            /// screwed into the case); only the diskette comes and goes. The AT BIOS POST
            /// detects a drive from its SEEK/T0 + two-sided response — NOT from media —
            /// so an installed-but-empty drive must still report those signals, otherwise
            /// POST sees fewer drives than CMOS 0x10 declares and prints "DISKETTE DRIVES
            /// OR TYPES MISMATCH ERROR - RUN SETUP". <see cref="Ready"/> stays media-based.
            /// </summary>
            public bool Installed { get; set; }

            /// <summary>The installed drive's physical track count (used for T0/type detection when empty).</summary>
            public int PhysicalTracks { get; set; }

            /// <summary>The installed drive's physical head count (2 = double-sided) for two-sided detection when empty.</summary>
            public int PhysicalHeads { get; set; }

            public bool Ready { get; set; }

            public bool WriteProtected { get; set; }

            /// <summary>
            /// The disk in the drive when it keeps its ID fields; <c>null</c> for a plain image and for an empty drive.
            /// </summary>
            public IFloppyTrackDisk? TrackDisk { get; private set; }

            // Puts a disk that keeps its ID fields into the drive. The drive keeps its own tracks and heads; the
            // plain geometry is set to nine sectors of 512 bytes, which only picks the turning speed (300 rpm).
            public void InsertTrackDisk(IFloppyTrackDisk disk)
            {
                EjectMedia();
                TrackDisk = disk;
                Ready = true;
                WriteProtected = disk.IsWriteProtected;
                SectorsPerTrack = 9;
                SectorSize = 512;
                MediaDataRate = DataRate250Kbps;
            }

            public int Tracks { get; set; }

            public int Heads { get; set; }

            public int SectorsPerTrack { get; set; }

            /// <summary>
            /// The data-rate code (see <see cref="DataRate250Kbps"/> and the others) the
            /// mounted disk was recorded at; a command at another rate finds no sector headers.
            /// </summary>
            public byte MediaDataRate { get; set; } = DataRate250Kbps;

            public int SectorSize { get; set; }

            // FDC sector-size code N (0=128,1=256,2=512,3=1024) derived from SectorSize.
            // Used by READ ID so the reported N tracks the mounted media's geometry.
            public byte SectorSizeCode
            {
                get
                {
                    int n = 0;
                    int size = SectorSize >> 7; // SectorSize / 128
                    while (size > 1 && n < 7) { size >>= 1; n++; }
                    return (byte)n;
                }
            }

            // When set, sector I/O flows through the machine's block-device manager
            // (StorageManager) at a byte position instead of through _diskStream.
            private Func<long, int, byte[]>? _blockRead;
            private Action<long, byte[]>? _blockWrite;

            // Attach this drive to a StorageManager-backed image (block callbacks) and
            // select the geometry from its size.
            public void MountBlockBacked(long sizeBytes, bool writeProtected,
                Func<long, int, byte[]> blockRead, Action<long, byte[]> blockWrite)
            {
                AutoDetectFormat(sizeBytes);
                _blockRead = blockRead;
                _blockWrite = blockWrite;
                _diskStream = null;
                Ready = true;
                Installed = true;   // media in a slot implies the physical drive exists
                WriteProtected = writeProtected;
            }

            /// <summary>
            /// Mark this as a physically-present drive of the given geometry, independent of
            /// whether a diskette is inserted (see <see cref="Installed"/>). An empty installed
            /// drive exposes its physical geometry so the AT BIOS POST can detect the drive and
            /// match it against the CMOS floppy-type byte.
            /// </summary>
            /// <param name="tracks">Physical track count (40 = 360 KB drive, 80 = 720 KB/1.2 MB/1.44 MB).</param>
            /// <param name="heads">Physical head count (2 = double-sided).</param>
            public void Install(int tracks, int heads)
            {
                Installed = true;
                PhysicalTracks = tracks;
                PhysicalHeads = heads;
                if (!Ready)
                {
                    // No diskette: report the physical geometry for T0 / two-sided detection.
                    Tracks = tracks;
                    Heads = heads;
                }
            }

            // The drive is taken out of the machine. Its disk has been taken out before.
            public void Uninstall()
            {
                Installed = false;
            }

            /// <summary>
            /// Remove the diskette but keep the physical drive installed — the drive keeps
            /// responding to SEEK/SENSE as an empty (not-ready) drive. Restores the physical
            /// geometry so an ejected installed drive still reports its true tracks/sides.
            /// </summary>
            public void EjectMedia()
            {
                if (_diskStream != null)
                {
                    try { _diskStream.Dispose(); } catch { }
                }
                _diskStream = null;
                _blockRead = null;
                _blockWrite = null;
                TrackDisk = null;
                _imagePath = string.Empty;
                Ready = false;
                WriteProtected = false;
                if (Installed)
                {
                    Tracks = PhysicalTracks;
                    Heads = PhysicalHeads;
                }
            }

            // Load a disk image, auto-detecting geometry from the file size. Read-only files
            // become write-protected disks.
            public bool LoadFromFile(string path)
            {
                try
                {
                    if (!File.Exists(path))
                        return false;

                    _imagePath = path;
                    FileInfo fileInfo = new FileInfo(path);
                    long fileSize = fileInfo.Length;

                    AutoDetectFormat(fileSize);

                    _diskStream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
                    Ready = true;
                    Installed = true;   // a loaded diskette implies the physical drive exists
                    WriteProtected = fileInfo.IsReadOnly;
                    return true;
                }
                catch (Exception)
                {
                    return false;
                }
            }

            // Validate a CHS address against the disk geometry. Sectors are 1-based.
            public bool IsValidSector(byte cylinder, byte head, byte sector)
            {
                return cylinder < Tracks && head < Heads && sector > 0 && sector <= SectorsPerTrack;
            }

            // Read one sector into the buffer (which must hold at least SectorSize bytes).
            public bool ReadSector(byte cylinder, byte head, byte sector, byte[] buffer)
            {
                if (!Ready || !IsValidSector(cylinder, head, sector))
                    return false;

                // CHS → byte offset; sectors are numbered 1-based in FDC commands.
                long offset = ((cylinder * Heads + head) * SectorsPerTrack + (sector - 1)) * (long)SectorSize;

                // StorageManager-backed path (block-device manager).
                if (_blockRead != null)
                {
                    byte[] data = _blockRead(offset, SectorSize);
                    int n = data.Length < SectorSize ? data.Length : SectorSize;
                    Array.Copy(data, 0, buffer, 0, n);
                    if (n < SectorSize) Array.Clear(buffer, n, SectorSize - n);
                    return true;
                }

                // Legacy chip-owned file stream.
                if (_diskStream == null) return false;
                try
                {
                    _diskStream.Seek(offset, SeekOrigin.Begin);
                    int bytesRead = _diskStream.Read(buffer, 0, SectorSize);
                    return bytesRead == SectorSize;
                }
                catch (Exception)
                {
                    return false;
                }
            }

            // Write one sector from the buffer. Fails when not ready, write-protected or out of range.
            public bool WriteSector(byte cylinder, byte head, byte sector, byte[] buffer, int size)
            {
                if (!Ready || WriteProtected || !IsValidSector(cylinder, head, sector))
                    return false;

                long offset = ((cylinder * Heads + head) * SectorsPerTrack + (sector - 1)) * (long)SectorSize;
                int n = Math.Min(size, SectorSize);

                // StorageManager-backed path (block-device manager).
                if (_blockWrite != null)
                {
                    byte[] data = new byte[SectorSize];
                    Array.Copy(buffer, 0, data, 0, n);
                    _blockWrite(offset, data);
                    return true;
                }

                // Legacy chip-owned file stream.
                if (_diskStream == null) return false;
                try
                {
                    _diskStream.Seek(offset, SeekOrigin.Begin);
                    _diskStream.Write(buffer, 0, n);
                    _diskStream.Flush();
                    return true;
                }
                catch (Exception)
                {
                    return false;
                }
            }

            // Auto-detect the standard PC floppy formats by file size.
            private void AutoDetectFormat(long fileSize)
            {
                DetectGeometry(fileSize);
                // The rate the disk was recorded at, from its density: 9 sectors per track
                // (360 KB, 720 KB) = 250 kbit/s, 15 or 18 (1.2 MB, 1.44 MB) = 500 kbit/s,
                // 36 (2.88 MB) = 1 Mbit/s. Not modelled: a 360 KB disk in a 360 rpm 1.2 MB
                // drive reads at 300 kbit/s; this model has no drive speed, and the PC/AT
                // gives a 360 KB image a 360 KB drive type in CMOS.
                MediaDataRate = SectorsPerTrack >= 36 ? DataRate1Mbps
                    : SectorsPerTrack >= 15 ? DataRate500Kbps
                    : DataRate250Kbps;
            }

            private void DetectGeometry(long fileSize)
            {
                // The early 5.25" PC formats, from Microsoft Knowledge Base article Q75131
                // "Standard Floppy Disk Formats Supported by MS-DOS": 160 KB (media byte FE,
                // PC DOS 1.0), 320 KB (FF, DOS 1.1) and 180 KB (FC, DOS 2.0). The 160 KB and
                // 320 KB layouts were also measured on real CP/M-86 1.10 ImageDisk copies.
                // A single-sided image has Heads = 1: side 1 holds no sectors, while the
                // drive itself still reports two-sided (see PhysicalHeads).
                switch (fileSize)
                {
                    case 160 * 1024: // 160KB: 40 x 1 x 8 x 512 (5.25" DD, single-sided)
                        Tracks = 40;
                        Heads = 1;
                        SectorsPerTrack = 8;
                        SectorSize = 512;
                        break;

                    case 180 * 1024: // 180KB: 40 x 1 x 9 x 512 (5.25" DD, single-sided)
                        Tracks = 40;
                        Heads = 1;
                        SectorsPerTrack = 9;
                        SectorSize = 512;
                        break;

                    case 320 * 1024: // 320KB: 40 x 2 x 8 x 512 (5.25" DD)
                        Tracks = 40;
                        Heads = 2;
                        SectorsPerTrack = 8;
                        SectorSize = 512;
                        break;

                    case 360 * 1024: // 360KB: 40 x 2 x 9 x 512 (5.25" DD)
                        Tracks = 40;
                        Heads = 2;
                        SectorsPerTrack = 9;
                        SectorSize = 512;
                        break;

                    case 720 * 1024: // 720KB: 80 x 2 x 9 x 512 (3.5" DD)
                        Tracks = 80;
                        Heads = 2;
                        SectorsPerTrack = 9;
                        SectorSize = 512;
                        break;

                    case 1200 * 1024: // 1.2MB: 80 x 2 x 15 x 512 (5.25" HD)
                        Tracks = 80;
                        Heads = 2;
                        SectorsPerTrack = 15;
                        SectorSize = 512;
                        break;

                    case 1440 * 1024: // 1.44MB: 80 x 2 x 18 x 512 (3.5" HD)
                        Tracks = 80;
                        Heads = 2;
                        SectorsPerTrack = 18;
                        SectorSize = 512;
                        break;

                    default:
                        // Best-effort guess for non-standard sizes.
                        long sectorCount = fileSize / 512;
                        Tracks = 80;
                        Heads = 2;
                        SectorsPerTrack = (int)(sectorCount / (Tracks * Heads));
                        if (SectorsPerTrack <= 0)
                            SectorsPerTrack = 18;
                        SectorSize = 512;
                        break;
                }
            }
        }
    }
}
