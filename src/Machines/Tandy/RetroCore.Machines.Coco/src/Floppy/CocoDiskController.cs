//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// The rules for the NMI and HALT lines are from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/bus/coco/coco_fdc.cpp
//   license:BSD-3-Clause, copyright-holders:Nathan Woods
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;
using FdcChipType = RetroCore.Chips.WesternDigital.Floppy.FD179X.ChipType;

namespace RetroCore.Machines.Coco.Floppy
{
    /// <summary>
    /// Raised when the disk controller's /INTRQ line transitions. The CoCo Disk
    /// BASIC controller routes /INTRQ to the 6809 NMI.
    /// </summary>
    /// <param name="asserted"><c>true</c> when the line is active.</param>
    public delegate void CocoDiskNmiHandler(bool asserted);

    /// <summary>
    /// Raised when the controller's HALT output transitions. The CoCo Disk BASIC
    /// controller asserts HALT to freeze the 6809 between data bytes in a
    /// HALT-mode sector read; the machine routes this to the CPU's HALT line.
    /// </summary>
    /// <param name="asserted"><c>true</c> when the CPU should be halted.</param>
    public delegate void CocoDiskHaltHandler(bool asserted);

    /// <summary>
    /// Tandy CoCo Disk BASIC floppy controller — a WD179x (modelled as
    /// <see cref="FdcChipType.FD1793"/>, functionally equivalent to the CoCo's
    /// WD1773) plus the DSKREG hardware-control register.
    /// </summary>
    /// <remarks>
    /// Register layout (verified against MAME <c>coco_fdc.cpp</c>):
    /// <code>
    ///   $FF40 — DSKREG control register
    ///   $FF48 — WD179x command / status
    ///   $FF49 — WD179x track
    ///   $FF4A — WD179x sector
    ///   $FF4B — WD179x data
    /// </code>
    /// DSKREG bits: b0/b1/b2 + b6 = drive select (one-hot, drives 0-3),
    /// b3 = motor, b4 = write precompensation, b5 = density (DDEN),
    /// b7 = HALT enable. /INTRQ is wired to NMI; /DRQ releases the HALT.
    ///
    /// NOTE: full Disk BASIC / NitrOS-9 boot also needs the Disk BASIC
    /// controller ROM (<c>disk11.rom</c> at $C000) and the HALT-mode handshake;
    /// this models the register interface + drive multiplexing + interrupt
    /// routing that those rest on.
    /// </remarks>
    [Chip(8_000_000,
        Name = "CoCo-FDC",
        Description = "Tandy CoCo Disk BASIC floppy controller — WD179x (FD1793/WD1773) + the DSKREG hardware-control register",
        Manufacturer = "Tandy",
        PartNumber = "FD-501 (WD1773)",
        Year = 1981)]
    [ChipRegisterMap(typeof(CocoFdcRegister))]
    public sealed class CocoDiskController : ChipBase, IMemoryDevice
    {
        /// <summary>Drives multiplexed via the DSKREG drive-select bits.</summary>
        public const byte MaxDrives = 4;

        private const uint DskRegOffset = 0x00;   // $FF40
        private const uint FdcPortBase = 0x08;    // $FF48 → WD179x register 0

        // DSKREG bit masks.
        private const byte DriveSelect0 = 0x01;
        private const byte DriveSelect1 = 0x02;
        private const byte DriveSelect2 = 0x04;
        private const byte MotorOn = 0x08;
        private const byte WritePrecomp = 0x10;
        private const byte Density = 0x20;
        private const byte DriveSelect3 = 0x40;
        private const byte HaltEnable = 0x80;

        private readonly WD17XXFDC[] _drives;
        private WD17XXFDC _currentDrive;
        private byte _dskReg;

        private readonly uint _startAddress;
        private readonly uint _endAddress;
        private ushort _memoryType;

        private bool _intrqLine;
        // /DRQ idles HIGH ("no data request pending") — matches MAME
        // coco_family_fdc_device_base::device_reset (m_drq = true). This is what
        // keeps HALT released when DECB sets the halt-enable bit BEFORE a command
        // actually drives /DRQ low; otherwise the halt-enable write would freeze
        // the CPU before it could issue the read command (a deadlock).
        private bool _drqLine = true;

        // Cached output-line levels so we only raise the host events on a real
        // transition (NMI is edge-sensitive on the 6809; HALT is a level).
        private bool _nmiLine;
        private bool _haltLine;

        private int _driveSelect;
        private bool _motorEnable;
        private bool _haltEnable;

        /// <summary>Fires on NMI-output transitions; the machine routes this to the CPU NMI. NMI = /INTRQ AND DSKREG b5 (density / NMI-enable).</summary>
        public event CocoDiskNmiHandler? OnNmi;

        /// <summary>Fires on HALT-output transitions; the machine drives the CPU HALT line. HALT = NOT /DRQ AND DSKREG b7 (halt-enable).</summary>
        public event CocoDiskHaltHandler? OnHalt;

        /// <summary>The currently-selected drive index (0..3).</summary>
        public int SelectedDrive => _driveSelect;

        /// <summary>True when the motor-enable bit is set.</summary>
        public bool MotorEnabled => _motorEnable;

        /// <summary>True when DSKREG HALT mode is enabled (bit 7).</summary>
        public bool HaltEnabled => _haltEnable;

        /// <summary>Last value written to DSKREG.</summary>
        public byte DskReg => _dskReg;

        /// <summary>The WD179x for a drive, used by the machine / cartridge to mount images.</summary>
        /// <param name="drive">Drive index 0..<see cref="MaxDrives"/>-1.</param>
        /// <returns>The FDC instance, or <c>null</c> when out of range.</returns>
        public WD17XXFDC? GetDrive(byte drive) => drive < MaxDrives ? _drives[drive] : null;

        /// <summary>
        /// Timing fidelity applied to all drives (defaults to
        /// <see cref="FdcTimingMode.Accurate"/>; set <see cref="FdcTimingMode.Instant"/>
        /// for full-speed headless operation).
        /// </summary>
        public FdcTimingMode TimingMode
        {
            get => _drives[0].TimingMode;
            set
            {
                for (byte i = 0; i < MaxDrives; i++)
                    _drives[i].TimingMode = value;
            }
        }

        /// <summary>Construct the controller mapped at $FF40-$FF4B (length 12).</summary>
        /// <param name="startAddress">Base address — typically <c>0xFF40</c>.</param>
        /// <param name="length">Window length — typically 12 ($FF40-$FF4B).</param>
        /// <param name="name">Diagnostic name.</param>
        public CocoDiskController(uint startAddress = 0xFF40, uint length = 12, string name = "CoCo-FDC")
        {
            Name = name;
            _startAddress = startAddress;
            _endAddress = startAddress + length - 1;

            _drives = new WD17XXFDC[MaxDrives];
            for (byte i = 0; i < MaxDrives; i++)
            {
                _drives[i] = new WD17XXFDC(name: "WD1773-" + i.ToString(), chip: FdcChipType.FD1793);
                _drives[i].Reset();
                _drives[i].OnIrqtRequest += Drive_OnIrqtRequest;
                _drives[i].SetReady(true);
                _drives[i].TimingMode = FdcTimingMode.Accurate;
                // DSKINI writes whole tracks. Before that it sends Read Address, takes none of the bytes and
                // waits for BUSY to go.
                _drives[i].LosesBytesNotTaken = true;
                // The head side comes from DSKREG bit 6 on the drive cable, not from
                // the controller chip (see WriteDskReg).
                _drives[i].UseBoardSideSelect();
            }

            _currentDrive = _drives[0];
            Reset();
        }

        // ── IMemoryDevice ───────────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _endAddress;

        /// <inheritdoc/>
        public uint Size => _endAddress - _startAddress + 1;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= _endAddress;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            uint offset = address - _startAddress;
            if (offset == DskRegOffset) return _dskReg;
            if (offset >= FdcPortBase && offset <= FdcPortBase + 3)
                return _currentDrive.ReadPort(offset - FdcPortBase);
            return 0xFF;
        }

        /// <summary>
        /// Debug-safe read for the chip browser. The WD179x status read clears
        /// /INTRQ and the data read advances the transfer FIFO; this routes the
        /// WD179x window through <see cref="WD17XXFDC.PeekPort"/> so inspecting it
        /// does not disturb the running transfer. DSKREG is a plain latch.
        /// </summary>
        /// <param name="address">Absolute address in the $FF40-$FF4B window.</param>
        /// <returns>The register byte without mutating chip state.</returns>
        public override byte PeekByte(uint address)
        {
            uint offset = address - _startAddress;
            if (offset == DskRegOffset) return _dskReg;
            if (offset >= FdcPortBase && offset <= FdcPortBase + 3)
                return _currentDrive.PeekPort(offset - FdcPortBase);
            return 0xFF;
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            uint offset = address - _startAddress;
            if (offset == DskRegOffset)
            {
                WriteDskReg(value);
                return;
            }
            if (offset >= FdcPortBase && offset <= FdcPortBase + 3)
                _currentDrive.WritePort(offset - FdcPortBase, value);
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            for (byte i = 0; i < MaxDrives; i++)
                _drives[i].Reset();

            // /DRQ idles high, /INTRQ low; both output lines start deasserted.
            _intrqLine = false;
            _drqLine = true;
            _nmiLine = false;
            _haltLine = false;
            WriteDskReg(0x00);
        }

        /// <inheritdoc/>
        public override void Tick() => _currentDrive?.Tick();

        /// <inheritdoc/>
        public override void Clock(in SchedulerTick tick) => _currentDrive?.Clock(tick);

        // ── Internals ───────────────────────────────────────────────────────

        private void Drive_OnIrqtRequest(InterruptType it, bool value)
        {
            switch (it)
            {
                case InterruptType.Interrupt:
                    _intrqLine = value;
                    break;
                case InterruptType.DataRequest:
                    // The WD179x raises /DRQ (value=true) when a data byte is
                    // ready and drops it (value=false) when the register is read.
                    _drqLine = value;
                    break;
            }
            UpdateLines();
        }

        /// <summary>
        /// Recompute the controller's NMI and HALT outputs from /INTRQ, /DRQ and
        /// DSKREG — a faithful port of MAME <c>coco_fdc.cpp</c> <c>update_lines()</c>.
        /// </summary>
        /// <remarks>
        /// The three rules, in order:
        ///  - <c>/INTRQ</c> clears the HALT-enable bit (DSKREG b7). Command-complete
        ///    releases the halted CPU so the completion NMI can run.
        ///  - <c>NMI  = /INTRQ AND (DSKREG b5)</c> — b5 doubles as density-select and
        ///    NMI-enable, so only a double-density (NitrOS-9 / DECB) transfer fires NMI.
        ///  - <c>HALT = NOT /DRQ AND (DSKREG b7)</c> — freeze the CPU while waiting
        ///    for the next data byte; /DRQ releases it.
        /// </remarks>
        private void UpdateLines()
        {
            // /INTRQ clears the halt-enable bit (DSKREG b7).
            if (_intrqLine)
            {
                _dskReg = (byte)(_dskReg & ~HaltEnable);
                _haltEnable = false;
            }

            bool nmi = _intrqLine && (_dskReg & Density) != 0;
            bool halt = !_drqLine && (_dskReg & HaltEnable) != 0;

            if (nmi != _nmiLine)
            {
                _nmiLine = nmi;
                OnNmi?.Invoke(nmi); // /INTRQ → NMI (CoCo Disk BASIC handler)
            }

            if (halt != _haltLine)
            {
                _haltLine = halt;
                OnHalt?.Invoke(halt); // HALT-mode data handshake → CPU HALT line
            }
        }

        private void WriteDskReg(byte value)
        {
            _dskReg = value;

            // One-hot drive select: b0/b1/b2 select drives 0-2, b6 selects drive 3.
            if ((value & DriveSelect0) != 0) _driveSelect = 0;
            else if ((value & DriveSelect1) != 0) _driveSelect = 1;
            else if ((value & DriveSelect2) != 0) _driveSelect = 2;
            else if ((value & DriveSelect3) != 0) _driveSelect = 3;
            // else: keep the previous selection (no drive bit set).

            _currentDrive = _drives[_driveSelect];

            // Bit 6 is also the drive cable's side-select line: with one of DS0-DS2
            // set it selects side 1 of that drive; on its own it selects drive 3 and
            // the side stays 0. The controller chip has no say in the side, so every
            // drive's head follows this line. A double-sided OS-9 disk keeps every
            // second run of 18 sectors on side 1, so without this its reads return
            // side-0 data in their place.
            bool lowDriveSelected = (value & (DriveSelect0 | DriveSelect1 | DriveSelect2)) != 0;
            int side = lowDriveSelected && (value & DriveSelect3) != 0 ? 1 : 0;
            for (byte i = 0; i < MaxDrives; i++)
                _drives[i].SetSide(side);

            _motorEnable = (value & MotorOn) != 0;
            _haltEnable = (value & HaltEnable) != 0;
            // WritePrecomp / Density bits are decoded by the WD179x itself and
            // are not separately modelled here (HLE).

            // MAME dskreg_w() ends with update_lines() — a halt-enable / density
            // change must re-evaluate the HALT and NMI outputs immediately.
            UpdateLines();
        }
    }

    /// <summary>
    /// CoCo Disk BASIC controller register map — offsets from the base address
    /// ($FF40). $FF40 is the DSKREG hardware-control register; $FF48-$FF4B are the
    /// WD179x task-file registers. Drives the chip-browser surface.
    /// </summary>
    public enum CocoFdcRegister
    {
        /// <summary>$FF40 DSKREG — drive select, motor, density / NMI-enable, halt-enable.</summary>
        [System.ComponentModel.Description("DSKREG — drive select, motor, write-precomp, density / NMI-enable, halt-enable")]
        [ChipRegisterBits(typeof(CocoDskRegBits), Access = RegisterAccess.ReadWrite)]
        DskReg = 0x00,

        /// <summary>$FF48 WD179x Status (read) / Command (write).</summary>
        [System.ComponentModel.Description("WD179x Status (read — clears /INTRQ) / Command (write)")]
        [ChipRegisterBits(typeof(Wd179xStatusBits), Access = RegisterAccess.ReadHasSideEffects)]
        StatusCommand = 0x08,

        /// <summary>$FF49 WD179x Track register.</summary>
        [System.ComponentModel.Description("WD179x Track register — current head track")]
        Track = 0x09,

        /// <summary>$FF4A WD179x Sector register.</summary>
        [System.ComponentModel.Description("WD179x Sector register — target sector for the next Type II command")]
        Sector = 0x0A,

        /// <summary>$FF4B WD179x Data register — read advances the transfer FIFO.</summary>
        [System.ComponentModel.Description("WD179x Data register — read advances the transfer FIFO (clears /DRQ); write supplies the next data byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Data = 0x0B,
    }

    /// <summary>
    /// DSKREG ($FF40) hardware-control bits. Drive select is one-hot across
    /// b0/b1/b2 (+ b6 for drive 3).
    /// </summary>
    [System.Flags]
    public enum CocoDskRegBits : byte
    {
        /// <summary>No bits set.</summary>
        None = 0,

        /// <summary>Drive select 0.</summary>
        [System.ComponentModel.Description("Drive select 0")]
        DriveSelect0 = 1 << 0,

        /// <summary>Drive select 1.</summary>
        [System.ComponentModel.Description("Drive select 1")]
        DriveSelect1 = 1 << 1,

        /// <summary>Drive select 2.</summary>
        [System.ComponentModel.Description("Drive select 2")]
        DriveSelect2 = 1 << 2,

        /// <summary>Drive motor on (all drives).</summary>
        [System.ComponentModel.Description("Drive motor on (all drives)")]
        MotorOn = 1 << 3,

        /// <summary>Write precompensation enable.</summary>
        [System.ComponentModel.Description("Write precompensation enable")]
        WritePrecomp = 1 << 4,

        /// <summary>Density: 0 = single, 1 = double — also the NMI-enable flag.</summary>
        [System.ComponentModel.Description("Density (0=single, 1=double) — also the command-complete NMI-enable flag")]
        Density = 1 << 5,

        /// <summary>Drive select 3 (and second-side select for DS0-DS2).</summary>
        [System.ComponentModel.Description("Drive select 3 (and second-side select when combined with DS0-DS2)")]
        DriveSelect3 = 1 << 6,

        /// <summary>Halt enable — freeze the CPU between HALT-mode data bytes.</summary>
        [System.ComponentModel.Description("Halt enable — freeze the CPU between HALT-mode data bytes")]
        HaltEnable = 1 << 7,
    }

    /// <summary>
    /// WD179x Status register ($FF48) bits. The bit meanings are command-type
    /// dependent; the descriptions give the Type II / III (read/write sector,
    /// read/write track) interpretation with the Type I (restore/seek/step)
    /// difference noted.
    /// </summary>
    [System.Flags]
    public enum Wd179xStatusBits : byte
    {
        /// <summary>No bits set.</summary>
        None = 0,

        /// <summary>BUSY — a command is executing.</summary>
        [System.ComponentModel.Description("BUSY — a command is executing")]
        Busy = 1 << 0,

        /// <summary>DRQ (Type II/III) — data register ready; INDEX (Type I) — index pulse.</summary>
        [System.ComponentModel.Description("DRQ — data register ready (Type II/III); INDEX pulse (Type I)")]
        DataRequest = 1 << 1,

        /// <summary>LOST DATA (Type II/III) — a data byte was missed; TRACK 0 (Type I).</summary>
        [System.ComponentModel.Description("LOST DATA — a byte was missed (Type II/III); TRACK 0 (Type I)")]
        LostData = 1 << 2,

        /// <summary>CRC ERROR — a CRC mismatch was detected.</summary>
        [System.ComponentModel.Description("CRC ERROR — a CRC mismatch was detected")]
        CrcError = 1 << 3,

        /// <summary>RECORD NOT FOUND (Type II/III) — the sector ID was not found; SEEK ERROR (Type I).</summary>
        [System.ComponentModel.Description("RECORD NOT FOUND — sector ID not found (Type II/III); SEEK ERROR (Type I)")]
        RecordNotFound = 1 << 4,

        /// <summary>RECORD TYPE / WRITE FAULT (Type II/III) — deleted mark / write fault; HEAD LOADED (Type I).</summary>
        [System.ComponentModel.Description("RECORD TYPE / WRITE FAULT (Type II/III); HEAD LOADED (Type I)")]
        RecordType = 1 << 5,

        /// <summary>WRITE PROTECT — the disk is write-protected.</summary>
        [System.ComponentModel.Description("WRITE PROTECT — the disk is write-protected")]
        WriteProtect = 1 << 6,

        /// <summary>NOT READY — no disk / drive not ready.</summary>
        [System.ComponentModel.Description("NOT READY — no disk or the drive is not ready")]
        NotReady = 1 << 7,
    }
}
