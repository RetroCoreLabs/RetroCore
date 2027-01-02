//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Abstractions.Storage;
using RetroCore.Chips.Base;
using RetroCore.Common;

// Sources (all Apple documents; the facts are collected with page references in the shared
// hardware note MAC-FLOPPY-IWM-SWIM-SONY-SPEC-NOTES.md):
//  - Apple, "SWIM Chip User's Reference" rev 1.5 (1988): the IWM register select over L7, L6
//    and MotorOn, every bit of the mode, status and handshake registers, the 2^23 FCLK enable
//    hold, latch mode, the 1-0-1-1 switch to the ISM set, the complete ISM register set.
//  - Apple, "Software Control of the Disk II or IWM Controller" (1984): the one-second hold,
//    the data register's MSB-valid rule, the byte time.
//  - Inside Macintosh volume III, "The Disk Interface" (III-34, III-35, III-44): the sixteen
//    soft switches at a 512-byte stride, the drive register table over CA2 CA1 CA0 SEL, the
//    LSTRB write procedure.
//  - Neil Parker, "Controlling the 3.5 Drive Hardware on the Apple IIGS" (1994): the drive
//    registers the ROMs use that Inside Macintosh leaves out (READY, DISK SWITCHED and its
//    reset), the 12 ms step, the tachometer's 60 pulses per rotation.
//  - Apple, "Guide to the Macintosh Family Hardware" 2nd ed., chapter 9: the SE board's
//    routing of the two drive enables (figure 9-6).

namespace RetroCore.Chips.Apple.FDD.SWIM
{
    /// <summary>
    /// Raised when the guest ejects the disk in a drive through the EJECT drive register:
    /// the disk has left the drive, so the machine releases the mounted image.
    /// </summary>
    /// <param name="drive">
    /// Drive index: 0 internal, 1 external.
    /// </param>
    public delegate void SwimDiskEjected(int drive);

    /// <summary>
    /// The sixteen soft switches of the IWM register set, one per 512-byte slot of the chip's
    /// window (Inside Macintosh III-44). Any byte access, read or write, flips the switch:
    /// an even slot clears a latch, the odd slot above it sets the same latch.
    /// </summary>
    public enum SwimRegister
    {
        /// <summary>CA0 (PHASE0) off.</summary>
        [System.ComponentModel.Description("CA0 (PHASE0) off")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Ph0Low = 0,
        /// <summary>CA0 (PHASE0) on.</summary>
        [System.ComponentModel.Description("CA0 (PHASE0) on")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Ph0High = 1,
        /// <summary>CA1 (PHASE1) off.</summary>
        [System.ComponentModel.Description("CA1 (PHASE1) off")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Ph1Low = 2,
        /// <summary>CA1 (PHASE1) on.</summary>
        [System.ComponentModel.Description("CA1 (PHASE1) on")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Ph1High = 3,
        /// <summary>CA2 (PHASE2) off.</summary>
        [System.ComponentModel.Description("CA2 (PHASE2) off")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Ph2Low = 4,
        /// <summary>CA2 (PHASE2) on.</summary>
        [System.ComponentModel.Description("CA2 (PHASE2) on")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Ph2High = 5,
        /// <summary>LSTRB (PHASE3) off.</summary>
        [System.ComponentModel.Description("LSTRB (PHASE3) off")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Ph3Low = 6,
        /// <summary>LSTRB (PHASE3) on: its rising edge writes the addressed drive register.</summary>
        [System.ComponentModel.Description("LSTRB (PHASE3) on - strobes a drive register write")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Ph3High = 7,
        /// <summary>MotorOn off: the drive enable is released (after the one-second hold unless mode bit 2 is set).</summary>
        [System.ComponentModel.Description("MotorOn off - drive enable released (Inside Macintosh mtrOff)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        MotorOff = 8,
        /// <summary>MotorOn on: the selected drive's enable line goes active.</summary>
        [System.ComponentModel.Description("MotorOn on - drive enable asserted (Inside Macintosh mtrOn)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        MotorOn = 9,
        /// <summary>Drive select off: the internal drive (/ENBL1).</summary>
        [System.ComponentModel.Description("Drive select off - internal drive, /ENBL1 (Inside Macintosh intDrive)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        IntDrive = 10,
        /// <summary>Drive select on: the external drive (/ENBL2).</summary>
        [System.ComponentModel.Description("Drive select on - external drive, /ENBL2 (Inside Macintosh extDrive)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        ExtDrive = 11,
        /// <summary>L6 (Q6) off.</summary>
        [System.ComponentModel.Description("L6 (Q6) off")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Q6Low = 12,
        /// <summary>L6 (Q6) on.</summary>
        [System.ComponentModel.Description("L6 (Q6) on")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Q6High = 13,
        /// <summary>L7 (Q7) off.</summary>
        [System.ComponentModel.Description("L7 (Q7) off")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Q7Low = 14,
        /// <summary>L7 (Q7) on.</summary>
        [System.ComponentModel.Description("L7 (Q7) on - with L6 on and MotorOn off a write here loads the mode register")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Q7High = 15,
    }

    /// <summary>
    /// The Macintosh floppy controller: the IWM register set used by the 128K, 512K, Plus and SE
    /// ROMs (and by the IIci ROM before it switches), and the ISM register set the IIci ROM uses
    /// for its own disk access. Two Sony 800K drives hang on it. The disk is served from the
    /// machine's storage through the block callbacks as a GCR byte stream built by
    /// <see cref="MacGcrCodec"/>.
    /// </summary>
    /// <remarks>
    /// <para><b>Register select (IWM set)</b></para>
    /// The latches L7, L6 and MotorOn choose the register: 000 read all ones, 001 read data,
    /// 01x read status, 10x read the write handshake, 110 write the mode register, 111 write
    /// data. The access that changes a latch selects the register the same access then reads
    /// or writes. A read made from a write state, or a write made from a read state, only
    /// flips the latch.
    /// <para><b>Timing</b></para>
    /// Everything is timed in emulated nanoseconds taken from the scheduler tick: a disk byte
    /// passes under the head every 16 us (eight 2 us bit cells), the enable hold after MotorOn
    /// clears is 2^23 FCLK periods, a head step takes 12 ms, the drive is READY 300 ms after
    /// its motor starts, the tachometer gives 60 pulses per rotation. A bare <see cref="Tick"/>
    /// advances one FCLK period.
    /// <para><b>Not modelled</b></para>
    /// The IWM's bit sampler: bytes are delivered whole at the disk's byte rate whatever the
    /// mode register's cell timing says, so a wrong mode does not produce garbage. The drive's
    /// half-second hold requirement on EJECT: the rising edge of LSTRB ejects. MFM (the
    /// trans-space machine, CRC bytes), write pre-compensation and the error correction
    /// machine: the ISM serves GCR only.
    /// <para><b>The 400K drive's speed</b></para>
    /// With <see cref="DriveKind"/> = <see cref="SonyDriveKind.SingleSided400K"/> the spindle
    /// speed is whatever the board's disk-speed pulse train sets (<see cref="SetSpeedControlLevel"/>),
    /// and TACH follows it; the GCR bytes still pass at the fixed 16 us the IWM clocks them at,
    /// so a wrong speed shows on TACH (the ROM measures it) and not in the data.
    /// </remarks>
    [Chip(0,
        Name = "Apple SWIM1",
        Description = "Apple IWM/SWIM floppy controller with two Sony 800K drives, GCR served from the machine's storage",
        Manufacturer = "Apple",
        PartNumber = "344-0062 (IWM) / 344S0061 (SWIM)",
        Year = 1986)]
    [ChipRegisterMap(typeof(SwimRegister), Stride = 0x200)]
    [ChipIndirectRegisterMap(typeof(SwimInternalRegister), RegionName = "Internal registers")]
    public class SWIM1Controller : ChipBase, IMemoryDevice, IWakeableDevice, IIndirectRegisterFile
    {
        #region Fields

        private readonly uint _startAddress;
        private readonly uint _length;
        private ushort _memoryType;

        // ── IWM state latches (SWIM User's Reference, the state table) ──
        private byte _phases;           // bits 0-3: PHASE0..PHASE3 = CA0, CA1, CA2, LSTRB
        private bool _motorOn;          // latch 4
        private bool _driveSelect;      // latch 5: false = /ENBL1 (internal), true = /ENBL2 (external)
        private bool _l6;               // latch 6
        private bool _l7;               // latch 7
        private byte _mode;             // the write-only mode register, bits 0-6
        private int _knock;             // progress through the 1,0,1,1 mode-write sequence that selects the ISM

        // Enable hold: after MotorOn clears, the selected /ENBLx stays active for 2^23 FCLK
        // periods unless mode bit 2 says otherwise. While it runs the mode register cannot be
        // written, because the register select sees the delayed MotorOn.
        private long _enableHoldNs;
        private bool _heldDriveSelect;

        // ── IWM data path ──
        private byte _dataRegister;     // the last byte assembled from the disk; bit 7 set marks it complete
        private bool _dataValid;        // the byte has not been read yet (latch mode) or its window is open
        private long _dataValidNs;      // asynchronous mode: time left in the byte's window
        private bool _writing;          // L7 and MotorOn: the bytes written go to the disk
        private bool _writeUnderrun;    // the chip needed a byte and the buffer was empty
        private bool _writeBufferFull;
        private byte _writeBuffer;
        private long _byteNs;           // time into the disk byte under the head

        // ── ISM register set (SWIM User's Reference pp. 13-29) ──
        private bool _ism;              // the ISM register set is selected
        private byte _ismMode;          // bit 0 clear FIFO, 1 drive 1, 2 drive 2, 3 ACTION, 4 write, 5 HDSEL, 6 ISM, 7 MotorOn
        private byte _ismSetup;
        private byte _ismError;
        private byte _ismPhase;         // bits 0-3 line state, bits 4-7 direction (1 = output)
        private readonly byte[] _ismParam = new byte[16];
        private int _ismParamIndex;
        private byte _ismIwmConfig;
        private readonly byte[] _ismFifo = new byte[2];
        private readonly bool[] _ismFifoMark = new bool[2]; // the byte is the mark the chip found after a sync run
        private int _ismFifoCount;
        // Reading after ACTION (SWIM User's Reference p. 19 and 23): the chip looks for the sync
        // field, a run of minimum cells, then for the mark byte that follows it, and the first byte
        // it hands over is that mark. Until then the bytes under the head are not stored.
        private bool _ismHunting;
        private int _ismSyncRun;
        private long _ismMotorHoldNs;   // the ISM's MotorOn timer

        // ── Drives and board ──
        private readonly SonyDrive[] _drives = new SonyDrive[DriveCount];
        private int _enabledDrive = -1;
        private bool _headSelect;       // SEL from the VIA (Port A bit 5): the fourth drive register address bit
        private bool _boardSelectsLowerBay; // SE: VIA PA4 (/HI.DRIVE) routes /ENBL1 to the lower internal bay

        // ── Written bytes, parsed back into sectors ──
        private readonly byte[] _writeStream = new byte[MacGcrCodec.DataFieldNibbles + 16];
        private int _writeStreamLength;
        private int _writeAddressTrack = -1;
        private int _writeAddressSector = -1;
        private int _writeAddressSide;

        // ── Time ──
        private long _lastSchedulerNs;
        private bool _haveSchedulerNs;
        private double _tickRemainderNs; // a bare Tick is one FCLK period, which is not a whole nanosecond
        // The scheduler's wake: register accesses and board lines bring the sleeping chip up to date.
        private DeviceWake? _wake;

        // ── Diagnostics read by the machine tests and boot diagnostics ──

        /// <summary>Diagnostic: register reads served by the chip.</summary>
        public long DiagReadCount;

        /// <summary>Diagnostic: reads of the IWM data register that returned a complete byte.</summary>
        public long DiagIwmDataReads;

        /// <summary>Diagnostic: reads of the ISM data or mark register that returned a byte.</summary>
        public long DiagIsmDataReads;

        /// <summary>Diagnostic: register reads made while the ISM set was selected.</summary>
        public long DiagIsmReads;

        /// <summary>Diagnostic: reads of the ISM handshake register.</summary>
        public long DiagIsmHandshakeReads;

        /// <summary>Diagnostic: disk bytes handed to the processor (IWM data register or ISM FIFO).</summary>
        public long DiagServedCount;

        /// <summary>Diagnostic: disk bytes that passed under the head of the enabled, spinning drive.</summary>
        public long DiagDiskBytes;

        /// <summary>Diagnostic: IWM data register reads that found no complete byte (bit 7 clear).</summary>
        public long DiagDataReadsEmpty;

        /// <summary>Diagnostic: reads made in the read-all-ones state (L7 = 0, L6 = 0, MotorOn = 0).</summary>
        public long DiagReadsAllOnes;

        /// <summary>Diagnostic: reads made in a write state (L7 = 1, L6 = 1).</summary>
        public long DiagReadsInWriteState;

        /// <summary>Diagnostic: mode register writes that were refused because the enable hold timer was running.</summary>
        public long DiagModeWritesRefused;

        /// <summary>
        /// Diagnostic: the last 4096 register accesses, each packed as emulated ns shifted left 16,
        /// plus slot shifted left 12, plus 0x800 for a write, plus 0x400 while the ISM set is
        /// selected, plus the byte written or read.
        /// </summary>
        public readonly long[] DiagAccessRing = new long[4096];

        /// <summary>Diagnostic: accesses recorded in <see cref="DiagAccessRing"/> so far.</summary>
        public long DiagAccessCount;

        /// <summary>Diagnostic: the <see cref="DiagAccessCount"/> value at the mode write that last started a 1-0-1-1 switch sequence.</summary>
        public long DiagFirstModeWriteAt = -1;

        /// <summary>Diagnostic: the <see cref="DiagAccessCount"/> value at the 2nd time ACTION was set in ISM read mode (well into the data phase), or -1.</summary>
        public long DiagActionSetAt = -1;

        /// <summary>Diagnostic: how many times ACTION was set in ISM read mode.</summary>
        public long DiagActionReads;

        /// <summary>Diagnostic: mode register writes accepted.</summary>
        public long DiagModeWrites;

        /// <summary>Diagnostic: how far the 1-0-1-1 switch sequence to the ISM set has come (0 to 3).</summary>
        public int DiagKnock => _knock;

        /// <summary>Diagnostic: emulated nanoseconds left of the enable hold after MotorOn cleared.</summary>
        public long DiagEnableHoldNs => _enableHoldNs;

        /// <summary>Diagnostic: the first 512 data-register reads after the last MOTORON, each (emulated ns shifted left 1) plus 1 when a byte was there.</summary>
        public readonly long[] DiagDataReadRing = new long[512];

        /// <summary>Diagnostic: how many entries of <see cref="DiagDataReadRing"/> are filled.</summary>
        public int DiagDataReadRingCount;

        /// <summary>Diagnostic: the emulated ns of the first 512 disk bytes after the last MOTORON.</summary>
        public readonly long[] DiagDiskByteRing = new long[512];

        /// <summary>Diagnostic: how many entries of <see cref="DiagDiskByteRing"/> are filled.</summary>
        public int DiagDiskByteRingCount;

        /// <summary>Diagnostic: the first bytes served, for a dump of what the driver saw.</summary>
        public readonly byte[] DiagServedRing = new byte[16384];

        /// <summary>Diagnostic: for each entry of <see cref="DiagServedRing"/>, the emulated ns of the read.</summary>
        public readonly long[] DiagServedNsRing = new long[16384];

        /// <summary>Diagnostic: reads of the IWM data register, per soft-switch slot, while in the read-data state.</summary>
        public readonly long[] DiagDataModeRegReads = new long[16];

        /// <summary>
        /// Diagnostic: the last 256 drive register senses the driver read through the status
        /// register. Each entry is ((CA2 CA1 CA0) OR SEL shifted left 3) shifted left 4, plus the
        /// sense bit in bit 0.
        /// </summary>
        public readonly byte[] DiagSonyProbeRing = new byte[256];

        /// <summary>Diagnostic: how many drive register senses were read in all.</summary>
        public long DiagSonyProbeCount;

        /// <summary>Diagnostic: sense reads per drive register, indexed CA2 CA1 CA0 SEL.</summary>
        public readonly long[] DiagSenseReads = new long[16];

        /// <summary>Diagnostic: of those reads, how many returned 1, indexed CA2 CA1 CA0 SEL.</summary>
        public readonly long[] DiagSenseHigh = new long[16];

        /// <summary>Diagnostic: drive register writes (LSTRB strobes) seen, with the last one's address and value.</summary>
        public long DiagStrobeCount;

        /// <summary>Diagnostic: the last strobed drive register, (CA1 CA0 SEL) shifted left 1 plus the CA2 value.</summary>
        public int DiagLastStrobe = -1;

        /// <summary>Diagnostic: the last 32 drive register strobes, each (emulated ns shifted left 4) plus the DiagLastStrobe code.</summary>
        public readonly long[] DiagStrobeRing = new long[32];

        #endregion Fields

        #region Constants

        /// <summary>Drives on the controller: 0 internal, 1 external.</summary>
        public const int DriveCount = 2;

        /// <summary>The chip's clock on the 128K, 512K and Plus boards.</summary>
        public const double ClockHz7M = 7_833_600.0;

        /// <summary>The chip's clock on the SE, II and IIci boards.</summary>
        public const double ClockHz15M = 15_667_200.0;

        /// <summary>Bytes of an 800K image; anything smaller is a one-sided 400K image.</summary>
        private const long TwoSidedImageBytes = 800L * 1024L;

        private const long NsPerSecond = 1_000_000_000L;
        private const long StepNs = 12_000_000L;        // a head step completes in about 12 ms
        private const long DiskByteNs = 16_000L;        // 2 us bit cells, eight bits

        // The 400K drive's speed for a speed value S (0 to 399): rpm = SpeedControlRpmAtZero +
        // S x SpeedControlRpmPerUnit. ASSUMED anchors (see SetSpeedControlLevel): S = 128 gives
        // 394 rpm and S = 256 gives 590 rpm, so 1.53125 rpm per unit and 198 rpm at S = 0.
        private const double SpeedControlRpmPerUnit = (590.0 - 394.0) / 128.0;
        private const double SpeedControlRpmAtZero = 394.0 - 128.0 * SpeedControlRpmPerUnit;
        private const long EnableHoldFclkPeriods = 1L << 23;
        private const int IsmSyncBytesForMark = 4;      // self-sync bytes the ISM wants before it takes the next byte as a mark (a field has six)

        // Drive registers read through SENSE, addressed by CA2 CA1 CA0 SEL (Inside Macintosh
        // III-35; the two Parker found in the ROM marked in the spec note).
        private const int SenseDirection = 0b0000;
        private const int SenseDiskInPlace = 0b0001;
        private const int SenseStepping = 0b0010;
        private const int SenseWriteProtect = 0b0011;
        private const int SenseMotorOn = 0b0100;
        private const int SenseTrackZero = 0b0101;
        private const int SenseDiskSwitched = 0b0110;
        private const int SenseTach = 0b0111;
        private const int SenseReadDataLower = 0b1000;
        private const int SenseReadDataUpper = 0b1001;
        private const int SenseSides = 0b1100;
        private const int SenseReady = 0b1101;
        // Inside Macintosh III-35 lists DRVIN at 1111. The Macintosh Plus ROM's boot-time drive
        // search polls 1110 instead, waiting for it to read 0, and a real Plus boots from its
        // floppy, so the 800K drive answers 0 at 1110 as well when it is connected. Both are
        // treated as the drive-installed sense.
        private const int SenseDriveInstalledRom = 0b1110;
        private const int SenseDriveInstalled = 0b1111;

        // Drive registers written through LSTRB, addressed by CA1 CA0 SEL with the value on CA2.
        private const int ControlDirection = 0b000;
        private const int ControlResetDiskSwitched = 0b001;
        private const int ControlStep = 0b010;
        private const int ControlMotor = 0b100;
        private const int ControlEject = 0b110;

        #endregion Constants

        #region Events

        /// <summary>Raised when the guest ejects a disk through the EJECT drive register.</summary>
        public event SwimDiskEjected? DiskEjected;

        #endregion Events

        #region Constructors

        /// <summary>
        /// Create the controller over its memory window.
        /// </summary>
        /// <param name="startAddress">
        /// First address of the window: the base of the sixteen 512-byte soft-switch slots.
        /// </param>
        /// <param name="length">
        /// Window length. The slot number is bits 9-12 of the offset, so a longer window repeats the slots.
        /// </param>
        /// <param name="name">
        /// Display name.
        /// </param>
        public SWIM1Controller(uint startAddress = 0, uint length = 0x2000, string name = "SWIM1")
        {
            _startAddress = startAddress;
            _length = length;
            Name = name;
            for (int i = 0; i < DriveCount; i++)
            {
                _drives[i] = new SonyDrive(storageUnit: i, installed: true);
            }
            Reset();
        }

        #endregion Constructors

        #region Properties

        /// <inheritdoc/>
        public override string ChipType => "SWIM1";

        /// <summary>
        /// The chip's clock: 7.8336 MHz on the 128K, 512K and Plus, 15.6672 MHz on the SE, II
        /// and IIci. It sets the length of the enable hold and of a bare <see cref="Tick"/>.
        /// </summary>
        public double ClockHz { get; set; } = ClockHz7M;

        /// <summary>The four phase lines as the drive sees them (bit 0 CA0 to bit 3 LSTRB), from whichever register set drives them.</summary>
        public byte Phases => _ism ? (byte)(_ismPhase & 0x0F) : _phases;

        /// <summary>Index of the drive whose enable line is active (0 internal, 1 external), or -1 when none.</summary>
        public int EnabledDrive => _enabledDrive;

        /// <summary>How the board routes the chip's two enables to drives; see <see cref="SwimDriveSelectBoard"/>.</summary>
        public SwimDriveSelectBoard DriveSelectBoard { get; set; } = SwimDriveSelectBoard.IwmControlBit5;

        /// <summary>
        /// Which Sony drive sits on the port, for both drives; see <see cref="SonyDriveKind"/>.
        /// The 128K and 512K have the 400K single-sided drive, every later Macintosh the 800K.
        /// </summary>
        public SonyDriveKind DriveKind { get; set; } = SonyDriveKind.DoubleSided800K;

        /// <summary>
        /// Drive sense register CA2 CA1 CA0 SEL = 1010: 1 when the drive is a high-density (FDHD,
        /// "SuperDrive") drive, 0 for the 800K drive. Not in Inside Macintosh or Parker; measured
        /// on the Macintosh IIci ROM 2026-11-01: with this line at 1 the ROM switches the SWIM to
        /// its second register set and reads the disk as MFM (its mark table is A1 A1 A1 FE, the
        /// MFM address mark), with it at 0 it reads GCR through the IWM register set like the
        /// Plus ROM. The drives modelled here are 800K drives, so the default is false.
        /// </summary>
        public bool IsHighDensityDrive { get; set; } = false;

        /// <summary>
        /// Drive sense register CA2 CA1 CA0 SEL = 1011. Read by the IIci ROM next to 1010; its
        /// level made no difference in the 2026-11-01 measurements while 1010 was 1 or 0, so its
        /// meaning is not established here (presumably the high-density-disk sense of an FDHD
        /// drive). An 800K drive has no such register; the line floats high.
        /// </summary>
        public bool SenseLine1011 { get; set; } = true;

        /// <summary>Diagnostic: true while the ISM register set is selected.</summary>
        public bool DiagInIsmMode => _ism;

        /// <summary>Diagnostic: the phase lines, same as <see cref="Phases"/>.</summary>
        public byte DiagPhases => Phases;

        /// <summary>Diagnostic: head position of the enabled drive (drive 0 when none is enabled).</summary>
        public int DiagTrack => DiagDrive.Track;

        // The head the drive has chosen, for the tests.
        internal int DiagHead => DiagDrive.Head;

        /// <summary>Diagnostic: track whose bytes the enabled drive is streaming, or -1 when no track is built.</summary>
        public int DiagEncodedTrack => DiagDrive.StreamTrack;

        /// <summary>Diagnostic: side whose bytes the enabled drive is streaming, or -1.</summary>
        public int DiagEncodedSide => DiagDrive.StreamSide;

        /// <summary>Diagnostic: is the spindle motor of the enabled drive (drive 0 when none) running.</summary>
        public bool DiagMotorRunning => DiagDrive.MotorRunning;

        /// <summary>Diagnostic: the tachometer line of the enabled drive (drive 0 when none).</summary>
        public bool DiagTachHigh => DiagDrive.TachHigh;

        /// <summary>Diagnostic: tachometer level changes of the enabled drive (drive 0 when none) since reset.</summary>
        public long DiagTachToggles => DiagDrive.TachToggles;

        /// <summary>Diagnostic: bytes in the track stream the enabled drive (drive 0 when none) is turning under its head.</summary>
        public int DiagStreamLength => DiagDrive.StreamLength;

        /// <summary>Diagnostic: the last scheduler time the chip was clocked at, in emulated nanoseconds.</summary>
        public long DiagEmulatedNs => _lastSchedulerNs;

        /// <summary>Diagnostic: the IWM mode register.</summary>
        public byte DiagMode => _mode;

        /// <summary>Block read into the machine's storage (controller id, unit, byte position, count).</summary>
        public BlockReadDelegate? BlockReadCallback { get; set; }

        /// <summary>Block write into the machine's storage.</summary>
        public BlockWriteDelegate? BlockWriteCallback { get; set; }

        /// <summary>Asks the storage whether a unit holds an image: the disk-in-place sense.</summary>
        public IsMountedDelegate? IsMountedCallback { get; set; }

        /// <summary>Asks the storage for the image's size and write protection.</summary>
        public DeviceInfoDelegate? DeviceInfoCallback { get; set; }

        /// <summary>Controller id the storage callbacks are keyed by.</summary>
        public string ControllerId = string.Empty;

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _startAddress + _length - 1;

        /// <inheritdoc/>
        public uint Size => _length;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        private SonyDrive DiagDrive => _enabledDrive >= 0 ? _drives[_enabledDrive] : _drives[0];

        #endregion Properties

        #region Public methods

        /// <summary>
        /// Drive the SEL state-control line (VIA Port A bit 5), the fourth address bit of the
        /// drive's registers. The head is NOT this line by itself: the drive takes its head from
        /// the RDDATA0 / RDDATA1 register the processor addresses ("reading this bit configures
        /// the drive to do I/O with the lower / upper head", Parker; Inside Macintosh III-35 rows
        /// 1000 and 1001). The drive sees only its four address lines, not whether the processor
        /// sampled SENSE, so the head is latched from SEL whenever CA2 CA1 CA0 = 100 is addressed;
        /// see <see cref="LatchHeadFromAddressLines"/>. Tried as a plain head line on 2026-11-01:
        /// the Plus ROM leaves SEL set from its last sense read while it reads data, and the boot
        /// broke.
        /// </summary>
        /// <param name="sel">
        /// Line level.
        /// </param>
        public void SetHeadSelect(bool sel)
        {
            _wake?.Invoke();
            _headSelect = sel;
            LatchHeadFromAddressLines();
        }

        /// <summary>
        /// Drive the disk-speed pulse train of a 400K drive: the board's pulse generator reads
        /// the low byte of one sound-buffer word per scan line, and the value here is the frame
        /// average of those bytes decoded to the ROM's step count (0 = the widest pulse, the
        /// fastest the motor goes; the ROM uses 0 to 39.9). An 800K drive ignores it.
        /// </summary>
        /// <param name="steps">
        /// Average step count of the last frame, 0 to about 63.
        /// </param>
        /// <remarks>
        /// The speed the motor settles at for a given pulse width is not in any document in
        /// hand. ASSUMPTION, marked as such: speed is linear in the ROM's speed value
        /// S = 399 - 10 x steps, anchored so that the ROM's two calibration probes (S = 128 and
        /// S = 256, ROM offset $1E84-$1E92) land on the slowest and fastest zone speeds of the
        /// 400K format (394 and 590 rpm, 12 and 8 sectors a track; service notes measure 390
        /// to 600 rpm from track 0 to track 79). The ROM measures the two probes and interpolates
        /// its zone settings from them, so the boot does not depend on these two numbers; a drive
        /// whose motor responds differently would still be set to the right zone speeds.
        /// </remarks>
        public void SetSpeedControlLevel(double steps)
        {
            _wake?.Invoke();
            double speedValue = 399.0 - 10.0 * steps;
            double rpm = SpeedControlRpmAtZero + speedValue * SpeedControlRpmPerUnit;
            if (rpm < 0) rpm = 0;
            for (int i = 0; i < _drives.Length; i++) _drives[i].SpeedControlRpm = rpm;
        }

        /// <summary>
        /// Macintosh SE only: drive the board's upper/lower internal bay line (VIA PA4, the GLU's
        /// /HI.DRIVE input) and re-evaluate which drive the chip's first enable reaches.
        /// </summary>
        /// <param name="pa4High">
        /// True when PA4 is high (the lower internal bay), false when low (the upper bay).
        /// </param>
        public void SetBoardDriveSelectLine(bool pa4High)
        {
            _wake?.Invoke();
            if (_boardSelectsLowerBay == pa4High) return;
            _boardSelectsLowerBay = pa4High;
            UpdateEnabledDrive();
        }

        /// <summary>
        /// Say whether a drive is connected. Nothing drives SENSE for a missing drive, so every
        /// register of it, DRVIN included, reads 1.
        /// </summary>
        /// <param name="drive">
        /// 0 internal, 1 external.
        /// </param>
        /// <param name="installed">
        /// True when connected.
        /// </param>
        public void SetDriveInstalled(int drive, bool installed)
        {
            _wake?.Invoke();
            if (drive < 0 || drive >= DriveCount) return;
            _drives[drive].Installed = installed;
        }

        /// <summary>
        /// Bind a drive to a storage unit of <see cref="ControllerId"/>.
        /// </summary>
        /// <param name="drive">
        /// 0 internal, 1 external.
        /// </param>
        /// <param name="unit">
        /// Storage unit number.
        /// </param>
        public void SetDriveStorageUnit(int drive, int unit)
        {
            _wake?.Invoke();
            if (drive < 0 || drive >= DriveCount) return;
            _drives[drive].StorageUnit = unit;
            _drives[drive].ForgetStream();
        }

        /// <summary>
        /// The host put a disk in or took one out: forget the cached track, stop the motor if the
        /// disk is gone, and raise the drive's disk-switched flag when a disk is now present so
        /// the driver learns a new disk arrived.
        /// </summary>
        /// <param name="drive">
        /// 0 internal, 1 external.
        /// </param>
        public void NotifyMediaChanged(int drive)
        {
            _wake?.Invoke();
            if (drive < 0 || drive >= DriveCount) return;
            SonyDrive d = _drives[drive];
            d.ForgetStream();
            bool media = HasMedia(drive);
            d.DiskSwitched = media;
            if (!media) d.MotorRunning = false;
        }

        /// <summary>
        /// Is there a disk in the drive? Answered by the storage registry.
        /// </summary>
        /// <param name="drive">
        /// 0 internal, 1 external.
        /// </param>
        /// <returns>
        /// True when the drive is installed and its unit holds an image.
        /// </returns>
        public bool HasMedia(int drive)
        {
            if (drive < 0 || drive >= DriveCount) return false;
            SonyDrive d = _drives[drive];
            if (!d.Installed || IsMountedCallback == null) return false;
            return IsMountedCallback(ControllerId, d.StorageUnit);
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= EndAddress;

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            _wake?.Invoke();
            return Access(address, isWrite: false, data: 0, peek: false);
        }

        /// <inheritdoc/>
        public override byte PeekByte(uint address) => Access(address, isWrite: false, data: 0, peek: true);

        /// <inheritdoc/>
        /// <remarks>
        /// Both register sets are shown whichever one is in use, each as a read would give it.
        /// </remarks>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            switch ((SwimInternalRegister)registerIndex)
            {
                case SwimInternalRegister.ChipState: return (byte)StateBits();
                case SwimInternalRegister.IwmSwitches:
                    return (byte)((_phases & 0x0F) | (_motorOn ? 0x10 : 0) | (_driveSelect ? 0x20 : 0) | (_l6 ? 0x40 : 0) | (_l7 ? 0x80 : 0));
                case SwimInternalRegister.IwmData: return ReadDataRegister(peek: true);
                case SwimInternalRegister.IwmMode: return _mode;
                case SwimInternalRegister.IwmStatus: return ReadStatusRegister(peek: true);
                case SwimInternalRegister.IwmHandshake: return ReadHandshakeRegister();
                case SwimInternalRegister.IsmData: return IsmReadData(peek: true, throughMarkRegister: false);
                case SwimInternalRegister.IsmMark: return IsmReadData(peek: true, throughMarkRegister: true);
                case SwimInternalRegister.IsmError: return _ismError;
                case SwimInternalRegister.IsmParameter: return _ismParam[_ismParamIndex];
                case SwimInternalRegister.IsmPhases: return IsmReadPhases();
                case SwimInternalRegister.IsmSetup: return _ismSetup;
                case SwimInternalRegister.IsmMode: return _ismMode;
                case SwimInternalRegister.IsmHandshake: return IsmReadHandshake(peek: true);
                case SwimInternalRegister.IsmIwmConfiguration: return _ismIwmConfig;
                case SwimInternalRegister.IsmParameterCounter: return (byte)_ismParamIndex;
                default: return 0;
            }
        }

        private SwimChipStateBits StateBits()
        {
            SwimChipStateBits bits = (SwimChipStateBits)(_ismFifoCount << 5);
            if (_ism) bits |= SwimChipStateBits.IsmSelected;
            if (_writing) bits |= SwimChipStateBits.Writing;
            if (_enabledDrive >= 0) bits |= SwimChipStateBits.DriveEnabled;
            if (_enabledDrive == 1) bits |= SwimChipStateBits.ExternalDrive;
            if (_headSelect) bits |= SwimChipStateBits.HeadSelect;
            return bits;
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            _wake?.Invoke();
            Access(address, isWrite: true, data: value, peek: false);
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _wake?.Invoke();
            _phases = 0;
            _motorOn = false;
            _driveSelect = false;
            _l6 = false;
            _l7 = false;
            _mode = 0;
            _knock = 0;
            _enableHoldNs = 0;
            _heldDriveSelect = false;
            _dataRegister = 0;
            _dataValid = false;
            _dataValidNs = 0;
            _writing = false;
            _writeUnderrun = false;
            _writeBufferFull = false;
            _writeBuffer = 0;
            _byteNs = 0;
            _ism = false;
            _ismMode = 0;
            _ismSetup = 0;
            _ismError = 0;
            _ismPhase = 0xF0;
            Array.Clear(_ismParam, 0, _ismParam.Length);
            _ismParamIndex = 0;
            _ismIwmConfig = 0;
            _ismFifoCount = 0;
            _ismHunting = false;
            _ismSyncRun = 0;
            _ismMotorHoldNs = 0;
            _enabledDrive = -1;
            _writeStreamLength = 0;
            _writeAddressTrack = -1;
            _writeAddressSector = -1;
            _writeAddressSide = 0;
            _haveSchedulerNs = false;
            _tickRemainderNs = 0;
            for (int i = 0; i < DriveCount; i++) _drives[i].Reset();
        }

        /// <summary>
        /// Advance the chip by one FCLK period. Used by tests and by any host that does not run
        /// the device scheduler; the scheduler path is <see cref="Clock"/>.
        /// </summary>
        public override void Tick()
        {
            _tickRemainderNs += NsPerSecond / ClockHz;
            long whole = (long)_tickRemainderNs;
            if (whole <= 0) return;
            _tickRemainderNs -= whole;
            Advance(whole);
        }

        /// <inheritdoc/>
        public override void Clock(in SchedulerTick tick)
        {
            if (!_haveSchedulerNs)
            {
                _lastSchedulerNs = tick.EmulatedNanoseconds;
                _haveSchedulerNs = true;
                return;
            }
            long elapsed = tick.EmulatedNanoseconds - _lastSchedulerNs;
            _lastSchedulerNs = tick.EmulatedNanoseconds;
            if (elapsed <= 0) return;
            Advance(elapsed);
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
        }

        /// <summary>
        /// Answers how many clocks pass before one of them has work to do.
        /// </summary>
        /// <remarks>
        /// The chip runs on elapsed time, so after a sleep the scheduler's one catch-up call hands it
        /// the whole gap. That is exact only while nothing in the chip is moving: no drive stepping
        /// or turning (a turning disk passes bytes and tachometer edges), no enable or motor hold
        /// running out, no data window closing. Then it sleeps until the CPU or the board touches it;
        /// every register access and every board line it hears wakes it first. While anything moves
        /// it stays on every clock, so timers that run out part way through are seen in order.
        /// </remarks>
        /// <returns>
        /// 0 while anything moves; otherwise <see cref="IWakeableDevice.NoWorkUntilWoken"/>.
        /// </returns>
        public long ClocksUntilWork()
        {
            if (!IsEnabled) return 0;
            if (_enableHoldNs > 0 || _ismMotorHoldNs > 0) return 0;
            if (_dataValid && _dataValidNs > 0) return 0;
            for (int i = 0; i < DriveCount; i++)
            {
                if (_drives[i].StepRemainingNs > 0 || _drives[i].MotorRunning) return 0;
            }
            return IWakeableDevice.NoWorkUntilWoken;
        }

        #endregion Public methods

        #region Private methods: time

        // Everything that happens because time passed.
        private void Advance(long ns)
        {
            if (!IsEnabled) return;

            // The IWM's enable hold after MotorOn cleared.
            if (_enableHoldNs > 0)
            {
                _enableHoldNs -= ns;
                if (_enableHoldNs <= 0)
                {
                    _enableHoldNs = 0;
                    UpdateEnabledDrive();
                }
            }
            // The ISM's MotorOn timer.
            if (_ismMotorHoldNs > 0)
            {
                _ismMotorHoldNs -= ns;
                if (_ismMotorHoldNs <= 0)
                {
                    _ismMotorHoldNs = 0;
                    UpdateEnabledDrive();
                }
            }

            // The drives: steps, spin-up, tachometer.
            for (int i = 0; i < DriveCount; i++) _drives[i].Advance(ns, DriveKind);

            // The asynchronous-mode data window closes by itself.
            if (_dataValid && _dataValidNs > 0)
            {
                _dataValidNs -= ns;
                if (_dataValidNs <= 0)
                {
                    _dataValid = false;
                    _dataValidNs = 0;
                }
            }

            // Disk bytes pass under the head of the enabled drive while its motor runs.
            SonyDrive? spinning = EnabledDriveWithSpinningDisk();
            if (spinning == null)
            {
                _byteNs = 0;
                return;
            }
            _byteNs += ns;
            while (_byteNs >= DiskByteNs)
            {
                _byteNs -= DiskByteNs;
                OneDiskByte(spinning);
            }
        }

        // One byte time has passed under the head: hand the next disk byte to the reader, or
        // take the next byte from the writer and put it on the disk.
        private void OneDiskByte(SonyDrive drive)
        {
            bool ismAction = _ism && (_ismMode & 0x08) != 0;
            bool ismWriting = ismAction && (_ismMode & 0x10) != 0;
            bool ismReading = ismAction && (_ismMode & 0x10) == 0;
            bool iwmWriting = !_ism && _writing;

            if (ismWriting || iwmWriting)
            {
                bool haveByte = false;
                byte outgoing = 0;
                if (_ism)
                {
                    if (_ismFifoCount > 0)
                    {
                        outgoing = _ismFifo[0];
                        _ismFifo[0] = _ismFifo[1];
                        _ismFifoCount--;
                        haveByte = true;
                    }
                    else
                    {
                        _ismError |= 0x01;   // underrun: the chip needed a byte and the FIFO was empty
                        _ismMode &= 0xF7;    // ACTION drops on a write error
                    }
                }
                else if (_writeBufferFull)
                {
                    outgoing = _writeBuffer;
                    _writeBufferFull = false;
                    haveByte = true;
                }
                else
                {
                    _writeUnderrun = true;   // handshake bit 6 drops; nothing more reaches the disk until L7 clears
                }
                if (haveByte) AcceptWrittenByte(drive, outgoing);
                drive.AdvanceStream();
                return;
            }

            byte b = drive.CurrentStreamByte(this);
            bool isSync = drive.CurrentStreamIsSync;
            drive.AdvanceStream();
            DiagDiskBytes++;
            if (DiagDiskByteRingCount < DiagDiskByteRing.Length) DiagDiskByteRing[DiagDiskByteRingCount++] = _lastSchedulerNs;

            if (ismReading)
            {
                if (_ismHunting)
                {
                    // Sync field: a run of self-sync bytes (all ones = minimum cells; ten bits on
                    // the disk, which is how the chip knows them from a data $FF). The chip takes
                    // the first byte that breaks a long enough run as the mark and starts
                    // delivering there; a stray byte before the run was long enough starts over.
                    if (isSync)
                    {
                        _ismSyncRun++;
                        return;
                    }
                    if (_ismSyncRun < IsmSyncBytesForMark)
                    {
                        _ismSyncRun = 0;
                        return;
                    }
                    _ismHunting = false;
                    _ismSyncRun = 0;
                    _ismFifo[0] = b;
                    _ismFifoMark[0] = true;
                    _ismFifoCount = 1;
                    return;
                }
                if (_ismFifoCount >= 2)
                {
                    _ismError |= 0x04;       // overrun: the processor reads too slowly
                    return;
                }
                _ismFifoMark[_ismFifoCount] = false;
                _ismFifo[_ismFifoCount++] = b;
                return;
            }
            if (_ism) return;                // ISM selected but no ACTION: the bytes pass by

            // IWM read path. The byte is complete (bit 7 set) and shows in the data register:
            // in latch mode until it is read, in asynchronous mode for about two bit cells
            // plus four FCLK (the "7 us" of the 1984 note at 2 us cells).
            _dataRegister = b;
            _dataValid = true;
            _dataValidNs = (_mode & 0x01) != 0 ? 0 : 2 * 2_000L + (long)(4 * NsPerSecond / ClockHz);
        }

        #endregion Private methods: time

        #region Private methods: register access

        private byte Access(uint address, bool isWrite, byte data, bool peek)
        {
            int slot = (int)((address - _startAddress) >> 9) & 0x0F;
            if (peek) return _ism ? IsmAccess(slot, isWrite, data, peek) : IwmAccess(slot, isWrite, data, peek);
            byte result = _ism ? IsmAccess(slot, isWrite, data, peek) : IwmAccess(slot, isWrite, data, peek);
            // The ring stops recording 240 accesses after the anchored ACTION so that window survives.
            if (DiagActionSetAt < 0 || DiagAccessCount < DiagActionSetAt + 240)
            {
                DiagAccessRing[DiagAccessCount & 4095] = (_lastSchedulerNs << 16) | ((long)slot << 12) | (isWrite ? 0x800L : 0L) | (_ism ? 0x400L : 0L) | (isWrite ? data : result);
            }
            DiagAccessCount++;
            return result;
        }

        private byte IwmAccess(int slot, bool isWrite, byte data, bool peek)
        {

            if (!peek)
            {
                // The access flips the latch the slot names: slot bits 1-3 pick it, bit 0 is the value.
                SetLatch(slot >> 1, (slot & 1) != 0);
            }

            int state = (_l7 ? 4 : 0) | (_l6 ? 2 : 0) | (_motorOn ? 1 : 0);

            if (isWrite)
            {
                if (peek) return 0xFF;
                switch (state)
                {
                    case 0b110:
                        WriteModeRegister(data);
                        break;
                    case 0b111:
                        WriteDataRegister(data);
                        break;
                    default:
                        // A write from a read state only flips the latch.
                        break;
                }
                return 0xFF;
            }

            if (!peek) DiagReadCount++;
            switch (state)
            {
                case 0b000:
                    if (!peek) DiagReadsAllOnes++;
                    return 0xFF;
                case 0b001:
                    if (!peek) DiagDataModeRegReads[slot]++;
                    return ReadDataRegister(peek);
                case 0b010:
                case 0b011:
                    return ReadStatusRegister(peek);
                case 0b100:
                case 0b101:
                    return ReadHandshakeRegister();
                default:
                    // A read from a write state: nothing is driven onto the bus.
                    if (!peek) DiagReadsInWriteState++;
                    return 0xFF;
            }
        }

        private void SetLatch(int latch, bool on)
        {
            switch (latch)
            {
                case 0:
                case 1:
                case 2:
                {
                    byte bit = (byte)(1 << latch);
                    _phases = (byte)(on ? (_phases | bit) : (_phases & ~bit));
                    LatchHeadFromAddressLines();
                    break;
                }
                case 3:
                {
                    bool wasHigh = (_phases & 0x08) != 0;
                    _phases = (byte)(on ? (_phases | 0x08) : (_phases & ~0x08));
                    if (on && !wasHigh) StrobeDriveRegister(_phases);
                    break;
                }
                case 4:
                    if (_motorOn != on)
                    {
                        _motorOn = on;
                        OnMotorLatchChanged();
                    }
                    break;
                case 5:
                    _driveSelect = on;
                    UpdateEnabledDrive();
                    break;
                case 6:
                    _l6 = on;
                    break;
                case 7:
                {
                    bool was = _l7;
                    _l7 = on;
                    if (was && !on) LeaveWriteMode();
                    break;
                }
            }
            _writing = _l7 && _motorOn;
        }

        private void OnMotorLatchChanged()
        {
            if (_motorOn)
            {
                _enableHoldNs = 0;
            }
            else if ((_mode & 0x04) == 0)
            {
                // Timer enabled: the selected enable stays active for 2^23 FCLK periods.
                _enableHoldNs = (long)(EnableHoldFclkPeriods * NsPerSecond / ClockHz);
                _heldDriveSelect = _driveSelect;
            }
            UpdateEnabledDrive();
        }

        private void LeaveWriteMode()
        {
            _writeUnderrun = false;
            _writeBufferFull = false;
            _writeStreamLength = 0;
        }

        private void WriteModeRegister(byte data)
        {
            if (_enableHoldNs > 0)
            {
                // Not reachable while the timer counts down: the register select sees the delayed
                // MotorOn, still high. The ROM writes and reads the status back until they match.
                DiagModeWritesRefused++;
                return;
            }
            DiagModeWrites++;
            _mode = (byte)(data & 0x7F);

            // The switch to the ISM set: four mode writes in a row with bit 6 = 1, 0, 1, 1.
            bool bit6 = (data & 0x40) != 0;
            switch (_knock)
            {
                case 0:
                    _knock = bit6 ? 1 : 0;
                    if (bit6) DiagFirstModeWriteAt = DiagAccessCount;
                    break;
                case 1: _knock = bit6 ? 1 : 2; break;
                case 2: _knock = bit6 ? 3 : 0; break;
                default:
                    _knock = 0;
                    if (bit6) EnterIsm();
                    break;
            }
        }

        private void WriteDataRegister(byte data)
        {
            if (_writeUnderrun) return;      // after an underrun nothing is accepted until L7 clears
            // The byte waits in the buffer until the shift hardware takes it; a second write
            // before then replaces it.
            _writeBuffer = data;
            _writeBufferFull = true;
        }

        private byte ReadDataRegister(bool peek)
        {
            if (!peek && DiagDataReadRingCount < DiagDataReadRing.Length) DiagDataReadRing[DiagDataReadRingCount++] = (_lastSchedulerNs << 1) | (_dataValid ? 1L : 0L);
            if (!_dataValid)
            {
                // No complete byte: the register shows the bits shifting in, bit 7 clear.
                if (!peek) DiagDataReadsEmpty++;
                return (byte)(_dataRegister & 0x7F);
            }
            byte value = _dataRegister;
            if (!peek)
            {
                DiagIwmDataReads++;
                RecordServed(value);
                // A read that sees bit 7 set clears the register.
                _dataValid = false;
                _dataValidNs = 0;
                _dataRegister = 0;
            }
            return value;
        }

        private byte ReadStatusRegister(bool peek)
        {
            int status = _mode & 0x1F;
            if (_enabledDrive >= 0) status |= 0x20;
            bool sense = SenseLine(peek);
            if (sense) status |= 0x80;
            if (!peek)
            {
                // Record which drive register the driver looked at, in the (CA2 CA1 CA0) + SEL<<3 form the diagnostics print.
                int probe = ((_phases & 0x07) | (_headSelect ? 0x08 : 0)) << 4;
                DiagSonyProbeRing[DiagSonyProbeCount & 0xFF] = (byte)(probe | (sense ? 1 : 0));
                DiagSonyProbeCount++;
                int index = SenseIndex();
                DiagSenseReads[index]++;
                if (sense) DiagSenseHigh[index]++;
            }
            return (byte)status;
        }

        private byte ReadHandshakeRegister()
        {
            int value = 0x3F;                              // bits 0-5 read 1
            if (_writing && !_writeUnderrun) value |= 0x40; // write state with no underrun
            if (!_writeBufferFull) value |= 0x80;          // the buffer can take a byte
            return (byte)value;
        }

        private void RecordServed(byte value)
        {
            if (DiagServedCount < DiagServedRing.Length)
            {
                DiagServedRing[DiagServedCount] = value;
                DiagServedNsRing[DiagServedCount] = _lastSchedulerNs;
            }
            DiagServedCount++;
        }

        #endregion Private methods: register access

        #region Private methods: drives

        // Which drive's enable line is active: the IWM's MotorOn latch (or its hold) through the
        // drive select, or the ISM's MotorOn bit through its drive enable bits; routed per board.
        private void UpdateEnabledDrive()
        {
            int drive = -1;
            if (_ism)
            {
                bool motor = (_ismMode & 0x80) != 0 || _ismMotorHoldNs > 0;
                if (motor)
                {
                    int enables = (_ismMode >> 1) & 3;
                    if (enables == 1) drive = RouteEnable(external: false);
                    else if (enables == 2) drive = RouteEnable(external: true);
                }
            }
            else if (_motorOn)
            {
                drive = RouteEnable(_driveSelect);
            }
            else if (_enableHoldNs > 0)
            {
                drive = RouteEnable(_heldDriveSelect);
            }
            _enabledDrive = drive;
        }

        private int RouteEnable(bool external)
        {
            if (DriveSelectBoard == SwimDriveSelectBoard.SePortA4)
            {
                // Macintosh SE (Guide to the Macintosh Family Hardware, figure 9-6): /ENBL2 goes
                // straight to the external connector; /ENBL1 goes through the GLU, where VIA PA4
                // picks the upper (low) or lower (high) internal bay. One internal drive is
                // fitted, in the upper bay; the lower bay is empty.
                if (external) return 1;
                return _boardSelectsLowerBay ? -1 : 0;
            }
            return external ? 1 : 0;
        }

        private SonyDrive? EnabledDriveWithSpinningDisk()
        {
            if (_enabledDrive < 0) return null;
            SonyDrive d = _drives[_enabledDrive];
            if (!d.Installed || !d.MotorRunning) return null;
            return d;
        }

        // The register the state-control lines address: CA2 CA1 CA0 from the phase lines, SEL from the VIA.
        private int SenseIndex()
        {
            byte ph = Phases;
            return ((ph & 0x04) << 1) | ((ph & 0x02) << 1) | ((ph & 0x01) << 1) | (_headSelect ? 1 : 0);
        }

        // The SENSE input: the addressed register of the enabled drive. With no drive enabled,
        // or an empty connector, nothing drives the line and it reads 1.
        private bool SenseLine(bool peek)
        {
            if (_enabledDrive < 0) return true;
            SonyDrive d = _drives[_enabledDrive];
            if (!d.Installed) return true;
            bool media = HasMedia(_enabledDrive);
            switch (SenseIndex())
            {
                case SenseDirection: return !d.StepInward;                          // 0 = inward
                case SenseDiskInPlace: return !media;                               // 0 only with a disk in
                case SenseStepping: return d.StepRemainingNs <= 0;                  // 0 while the head moves
                case SenseWriteProtect: return !(media && IsWriteProtected(d));     // 0 when locked
                case SenseMotorOn: return !d.MotorRunning;                          // 0 when the spindle runs
                case SenseTrackZero: return d.Track != 0 || d.StepRemainingNs > 0;  // 0 at track 0, 12 ms after the step
                case SenseDiskSwitched: return !d.DiskSwitched;                     // 0 after a disk change
                case SenseTach: return d.TachHigh;                                  // 60 pulses per rotation
                case SenseReadDataLower:
                    if (!peek) d.Head = 0;                                          // sensing it configures the drive for the lower head
                    return d.InstantaneousReadData;
                case SenseReadDataUpper:
                    if (!peek) d.Head = 1;                                          // sensing it configures the drive for the upper head
                    return d.InstantaneousReadData;
                case SenseSides: return DriveKind == SonyDriveKind.DoubleSided800K;  // 1 = double-sided drive, 0 = the 400K drive
                case 0b1010: return IsHighDensityDrive;
                case 0b1011: return SenseLine1011;
                // READY (Parker): 0 = ready to read; the ROM waits for it before reading an address
                // field, and a drive read while it is 1 starts while the head is still stepping. So
                // it is the head settled after a step with the motor running and a disk in place.
                // A spin-up delay here is not in the documents, and the IIci ROM gives up on the
                // drive if READY stays 1 for long: measured 2026-11-01, 432 of 440 READY reads high
                // with a 300 ms spin-up delay, then an eject.
                case SenseReady: return !(media && d.MotorRunning && d.StepRemainingNs <= 0);
                case SenseDriveInstalledRom:
                case SenseDriveInstalled: return false;                             // 0 = connected
                default: return true;                                               // no register here; the line floats
            }
        }

        private bool IsWriteProtected(SonyDrive d)
        {
            if (BlockWriteCallback == null) return true;
            if (DeviceInfoCallback == null) return false;
            DeviceInfo? info = DeviceInfoCallback(ControllerId, d.StorageUnit);
            return info == null || info.IsReadOnly;
        }

        // LSTRB rose: write CA2 into the drive register addressed by CA1 CA0 SEL.
        private void StrobeDriveRegister(byte phases)
        {
            if (_enabledDrive < 0) return;
            int drive = _enabledDrive;
            SonyDrive d = _drives[drive];
            if (!d.Installed) return;
            bool value = (phases & 0x04) != 0;
            int index = ((phases & 0x02) << 1) | ((phases & 0x01) << 1) | (_headSelect ? 1 : 0);
            bool media = HasMedia(drive);
            DiagLastStrobe = (index << 1) | (value ? 1 : 0);
            DiagStrobeRing[DiagStrobeCount & 31] = (_lastSchedulerNs << 4) | (long)DiagLastStrobe;
            DiagStrobeCount++;
            switch (index)
            {
                case ControlDirection:
                    d.StepInward = !value;                 // 0 inward (to higher tracks), 1 outward
                    break;
                case ControlResetDiskSwitched:
                    if (value) d.DiskSwitched = false;
                    break;
                case ControlStep:
                    if (!value && d.StepRemainingNs <= 0)
                    {
                        d.Track = d.StepInward
                            ? Math.Min(d.Track + 1, MacGcrCodec.TracksPerSide - 1)
                            : Math.Max(d.Track - 1, 0);
                        d.StepRemainingNs = StepNs;
                    }
                    break;
                case ControlMotor:
                    if (!value)
                    {
                        DiagDataReadRingCount = 0;
                        DiagDiskByteRingCount = 0;
                        // The motor runs only while the drive is enabled and a disk is in place.
                        d.MotorRunning = media;
                    }
                    else
                    {
                        d.MotorRunning = false;
                    }
                    break;
                case ControlEject:
                    if (value && media)
                    {
                        d.ForgetStream();
                        d.DiskSwitched = false;
                        d.MotorRunning = false;
                        Logger.Log($"[SWIM1] Guest ejected the disk in drive {drive}", Logger.LogLevel.Device);
                        DiskEjected?.Invoke(drive);
                    }
                    break;
            }
        }

        #endregion Private methods: drives

        #region Private methods: ISM register set

        private void EnterIsm()
        {
            _ism = true;
            _ismMode = 0x40;
            _ismError = 0;
            _ismFifoCount = 0;
            _ismParamIndex = 0;
            // The phase lines keep their levels across the switch; the ISM drives them as outputs.
            _ismPhase = (byte)(0xF0 | (_phases & 0x0F));
            UpdateEnabledDrive();
        }

        private void LeaveIsm()
        {
            _ism = false;
            _phases = (byte)(_ismPhase & 0x0F);
            _knock = 0;
            UpdateEnabledDrive();
        }

        // Address bits A0-A3 pick the register: A3 = 0 is the write side, A3 = 1 the read side.
        private byte IsmAccess(int slot, bool isWrite, byte data, bool peek)
        {
            int register = slot & 0x07;
            bool readSide = (slot & 0x08) != 0;

            if (isWrite)
            {
                if (peek || readSide) return 0xFF;      // a write to a read register does nothing
                switch (register)
                {
                    case 0: IsmWriteData(data); break;
                    case 1: IsmWriteData(data); break;  // a mark byte: in GCR it goes to the disk as data
                    case 2:
                        // With ACTION set this is the CRC register (MFM only, not modelled);
                        // with ACTION clear it is the IWM configuration register.
                        if ((_ismMode & 0x08) == 0) _ismIwmConfig = data;
                        break;
                    case 3:
                        _ismParam[_ismParamIndex] = data;
                        _ismParamIndex = (_ismParamIndex + 1) & 0x0F;
                        break;
                    case 4: IsmWritePhases(data); break;
                    case 5: _ismSetup = data; break;
                    case 6: IsmClearModeBits(data); break;
                    case 7: IsmSetModeBits(data); break;
                }
                return 0xFF;
            }

            if (!readSide)
            {
                // A read of a write register: nothing is driven onto the bus.
                return 0xFF;
            }
            if (!peek)
            {
                DiagReadCount++;
                DiagIsmReads++;
                if (register == 7) DiagIsmHandshakeReads++;
            }
            switch (register)
            {
                case 0: return IsmReadData(peek, throughMarkRegister: false);
                case 1: return IsmReadData(peek, throughMarkRegister: true);
                case 2:
                    {
                        // Error register (address 1010): cleared by reading it (SWIM User's Reference p. 24).
                        byte v = _ismError;
                        if (!peek) _ismError = 0;
                        return v;
                    }
                case 3:
                {
                    byte v = _ismParam[_ismParamIndex];
                    if (!peek) _ismParamIndex = (_ismParamIndex + 1) & 0x0F;
                    return v;
                }
                case 4: return IsmReadPhases();
                case 5: return _ismSetup;
                case 6: return _ismMode;                 // status: the mode register read back
                case 7: return IsmReadHandshake(peek);
                default: return 0xFF;
            }
        }

        private void IsmWriteData(byte data)
        {
            if (_ismFifoCount >= 2)
            {
                _ismError |= 0x04;                       // overrun: written faster than the chip asks
                return;
            }
            _ismFifo[_ismFifoCount++] = data;
        }

        // Register 0 (data) and register 1 (mark) read the same FIFO; a mark byte taken through
        // the data register is an error (Error register bit 1), through the mark register it is not.
        private byte IsmReadData(bool peek, bool throughMarkRegister)
        {
            if (_ismFifoCount == 0) return 0xFF;
            byte v = _ismFifo[0];
            if (!peek)
            {
                if (_ismFifoMark[0] && !throughMarkRegister) _ismError |= 0x02;
                _ismFifo[0] = _ismFifo[1];
                _ismFifoMark[0] = _ismFifoMark[1];
                _ismFifoCount--;
                DiagIsmDataReads++;
                RecordServed(v);
            }
            return v;
        }

        private void IsmWritePhases(byte data)
        {
            bool strobeWas = (_ismPhase & 0x88) == 0x88;
            _ismPhase = data;
            bool strobeNow = (data & 0x88) == 0x88;      // LSTRB driven as an output and high
            if (strobeNow && !strobeWas) StrobeDriveRegister((byte)(data & 0x0F));
            LatchHeadFromAddressLines();
        }

        // The drive's head select. Register 1000 is RDDATA0, the lower head, 1001 RDDATA1, the
        // upper head, and addressing either configures the drive for that head (Parker; Inside
        // Macintosh III-35). The drive sees CA2 CA1 CA0 and SEL and nothing else, so the latch
        // happens whenever those lines spell 100x, not only when the processor samples SENSE.
        // The Plus ROM addresses it by sensing RDDATA0/1 before a read; the IIci ROM parks the
        // phase lines at 100 and drives SEL from VIA1 PA5 without ever sampling SENSE (measured
        // 2026-11-01: 0 sense reads of 1000/1001 in a whole floppy boot attempt).
        private void LatchHeadFromAddressLines()
        {
            if ((Phases & 0x07) != 0x04) return;
            if (_enabledDrive < 0) return;
            _drives[_enabledDrive].Head = _headSelect ? 1 : 0;
        }

        private byte IsmReadPhases()
        {
            // An output line reads back its set state; an input line reads the pin, and nothing
            // pulls the drive's state-control lines, so an input reads 1.
            int dir = _ismPhase >> 4;
            int state = _ismPhase & 0x0F;
            int pins = (state & dir) | (~dir & 0x0F);
            return (byte)((dir << 4) | pins);
        }

        private void IsmClearModeBits(byte data)
        {
            _ismParamIndex = 0;                          // any access to the mode-clear register resets the parameter counter
            byte before = _ismMode;
            _ismMode = (byte)(_ismMode & ~data);
            if ((before & 0x80) != 0 && (_ismMode & 0x80) == 0 && (_ismSetup & 0x80) != 0)
            {
                // The ISM's MotorOn timer: about half a second at 16 MHz.
                _ismMotorHoldNs = (long)((1L << 23) * NsPerSecond / ClockHz);
            }
            if ((data & 0x40) != 0)
            {
                LeaveIsm();
                return;
            }
            UpdateEnabledDrive();
        }

        private void IsmSetModeBits(byte data)
        {
            byte before = _ismMode;
            _ismMode = (byte)(_ismMode | data);
            if ((data & 0x01) != 0) _ismFifoCount = 0;  // clear FIFO (toggled high then low; the rising edge empties it)
            if ((data & 0x08) != 0 && (before & 0x08) == 0 && (_ismMode & 0x10) == 0)
            {
                // ACTION for a read: hunt for the sync field and the mark that follows it.
                _ismHunting = true;
                _ismSyncRun = 0;
            }
            if ((data & 0x80) != 0) _ismMotorHoldNs = 0;
            if ((data & 0x08) != 0 && (before & 0x08) == 0)
            {
                _byteNs = 0; // ACTION: the FIFO starts filling or draining
                if ((_ismMode & 0x10) == 0)
                {
                    DiagActionReads++;
                    if (DiagActionReads == 2) DiagActionSetAt = DiagAccessCount;
                }
            }
            UpdateEnabledDrive();
        }

        private byte IsmReadHandshake(bool peek)
        {
            int v = 0;
            if (_ismFifoCount > 0 && _ismFifoMark[0]) v |= 0x01;                 // next byte is the mark the chip found
            // bit 1: CRC error - MFM only, stays 0 for GCR
            SonyDrive? spinning = EnabledDriveWithSpinningDisk();
            if (spinning != null && spinning.InstantaneousReadData) v |= 0x04;   // RDDATA level
            if (SenseLine(peek)) v |= 0x08;                                       // SENSE level
            if ((_ismMode & 0x80) != 0 || _ismMotorHoldNs > 0) v |= 0x10;         // MotorOn set or its timer running
            if (_ismError != 0) v |= 0x20;
            bool writeMode = (_ismMode & 0x10) != 0;
            int available = writeMode ? 2 - _ismFifoCount : _ismFifoCount;        // bytes to read, or room to write
            if (available >= 2) v |= 0x40;
            if (available >= 1) v |= 0x80;
            return (byte)v;
        }

        #endregion Private methods: ISM register set

        #region Private methods: disk image

        // A byte the processor sent to the disk. Bytes are collected and parsed back into
        // sectors: an address field names the sector being written, a data field carries it.
        private void AcceptWrittenByte(SonyDrive drive, byte b)
        {
            if (_writeStreamLength >= _writeStream.Length) _writeStreamLength = 0;
            _writeStream[_writeStreamLength++] = b;

            int n = _writeStreamLength;
            // Address field complete: D5 AA 96 and five nibbles.
            if (n >= 8
                && _writeStream[n - 8] == MacGcrCodec.Mark1
                && _writeStream[n - 7] == MacGcrCodec.Mark2
                && _writeStream[n - 6] == MacGcrCodec.AddressMark3)
            {
                if (MacGcrCodec.DecodeAddressField(_writeStream.AsSpan(n - 5, 5), out int track, out int sector, out int side, out _))
                {
                    _writeAddressTrack = track;
                    _writeAddressSector = sector;
                    _writeAddressSide = side;
                }
                _writeStreamLength = 0;
                return;
            }
            // Data field complete: D5 AA AD, the sector nibble and the data nibbles.
            int dataLength = 3 + 1 + MacGcrCodec.DataFieldNibbles;
            if (n < dataLength) return;
            int start = n - dataLength;
            if (_writeStream[start] != MacGcrCodec.Mark1
                || _writeStream[start + 1] != MacGcrCodec.Mark2
                || _writeStream[start + 2] != MacGcrCodec.DataMark3)
            {
                return;
            }
            int sectorNibble = MacGcrCodec.Decode6(_writeStream[start + 3]);
            Span<byte> tags = stackalloc byte[MacGcrCodec.TagBytes];
            Span<byte> data = stackalloc byte[MacGcrCodec.SectorBytes];
            if (sectorNibble >= 0 && MacGcrCodec.DecodeDataField(_writeStream.AsSpan(start + 4, MacGcrCodec.DataFieldNibbles), tags, data))
            {
                int track = _writeAddressTrack >= 0 ? _writeAddressTrack : drive.Track;
                int side = _writeAddressTrack >= 0 ? _writeAddressSide : drive.Head;
                StoreSector(drive, track, side, sectorNibble, data, isFormatted: _writeAddressTrack >= 0);
            }
            _writeStreamLength = 0;
            _writeAddressTrack = -1;
            _writeAddressSector = -1;
        }

        private void StoreSector(SonyDrive drive, int track, int side, int sector, ReadOnlySpan<byte> data, bool isFormatted)
        {
            if (BlockWriteCallback == null || IsWriteProtected(drive)) return;
            if (track < 0 || track >= MacGcrCodec.TracksPerSide) return;
            if (sector < 0 || sector >= MacGcrCodec.SectorsPerTrack(track)) return;
            int sides = ImageSides(drive);
            if (side >= sides) return;
            long position = ((long)MacGcrCodec.SectorsBefore(track, side, sides) + sector) * MacGcrCodec.SectorBytes;
            BlockWriteCallback(ControllerId, drive.StorageUnit, position, data.ToArray());
            drive.MarkStreamStale();
            // A sector written with its own address field stands where the head is now, whatever was there
            // before. The ROM's driver starts to format a track anywhere, and then wants the first sector to
            // follow the last one it wrote.
            if (isFormatted) drive.StreamPosition = MacGcrCodec.LastDataNibble(track, sector);
        }

        private int ImageSides(SonyDrive drive)
        {
            if (DriveKind == SonyDriveKind.SingleSided400K) return 1;   // one head: an 800K image shows its first side only
            if (DeviceInfoCallback == null) return 2;
            DeviceInfo? info = DeviceInfoCallback(ControllerId, drive.StorageUnit);
            if (info == null) return 2;
            return info.Size >= TwoSidedImageBytes ? 2 : 1;
        }

        // Build the GCR byte stream of the track and side under the drive's head from the image.
        private void BuildStream(SonyDrive drive)
        {
            int sides = ImageSides(drive);
            int side = sides == 1 ? 0 : drive.Head;
            int track = drive.Track;
            int sectors = MacGcrCodec.SectorsPerTrack(track);
            byte[] tags = new byte[sectors * MacGcrCodec.TagBytes];
            byte[] data = new byte[sectors * MacGcrCodec.SectorBytes];
            if (BlockReadCallback != null)
            {
                long first = (long)MacGcrCodec.SectorsBefore(track, side, sides) * MacGcrCodec.SectorBytes;
                for (int s = 0; s < sectors; s++)
                {
                    byte[] block = BlockReadCallback(ControllerId, drive.StorageUnit, first + (long)s * MacGcrCodec.SectorBytes, MacGcrCodec.SectorBytes);
                    if (block == null) continue;
                    Array.Copy(block, 0, data, s * MacGcrCodec.SectorBytes, Math.Min(block.Length, MacGcrCodec.SectorBytes));
                }
            }
            byte format = sides == 2 ? MacGcrCodec.FormatTwoSided : MacGcrCodec.FormatOneSided;
            drive.StreamLength = MacGcrCodec.BuildTrack(track, side, format, tags, data, drive.Stream, drive.StreamIsSync);
            drive.StreamTrack = track;
            drive.StreamSide = side;
            drive.StreamHead = drive.Head;
            if (drive.StreamPosition >= drive.StreamLength) drive.StreamPosition = 0;
        }

        #endregion Private methods: disk image

        #region Nested types

        /// <summary>
        /// One Sony 800K drive: the mechanics behind the sense and control registers, and the
        /// head's position over the GCR byte stream of the current track.
        /// </summary>
        private sealed class SonyDrive
        {
            public bool Installed;
            public int StorageUnit;
            public int Track;
            public int Head;                // 0 lower, 1 upper; configured by sensing RDDATA0 or RDDATA1
            public bool StepInward = true;  // DIRTN 0 = inward, to higher tracks
            public long StepRemainingNs;
            public bool MotorRunning;
            public bool DiskSwitched;
            public bool TachHigh;
            public long TachToggles;
            public double SpeedControlRpm;  // 400K drive: the speed the board's pulse train sets; 0 until the board has sent a frame
            private long _tachNs;

            // The byte stream of the track under the head, and which of its bytes are self-sync
            // bytes (ten bits on the disk; a data $FF is eight).
            public readonly byte[] Stream = new byte[MacGcrCodec.MaxTrackBytes()];
            public readonly bool[] StreamIsSync = new bool[MacGcrCodec.MaxTrackBytes()];
            public int StreamLength;
            public int StreamPosition;
            public int StreamTrack = -1;
            public int StreamSide = -1;     // the image side in the stream (0 on a one-sided image whatever the head)
            public int StreamHead = -1;     // the head the stream was built for

            public SonyDrive(int storageUnit, bool installed)
            {
                StorageUnit = storageUnit;
                Installed = installed;
            }

            // The RDDATA line at this instant: shown as the top bit of the byte under the head,
            // which is 1 for every valid disk byte.
            public bool InstantaneousReadData => StreamLength > 0 && (Stream[StreamPosition] & 0x80) != 0;

            public void Reset()
            {
                StepRemainingNs = 0;
                MotorRunning = false;
                DiskSwitched = false;
                TachHigh = false;
                _tachNs = 0;
                ForgetStream();
            }

            public void ForgetStream()
            {
                StreamLength = 0;
                StreamTrack = -1;
                StreamSide = -1;
                StreamHead = -1;
                StreamPosition = 0;
            }

            /// <summary>
            /// Has the track built again from the image before its next byte is read, because a sector of it
            /// was written. The disk keeps turning meanwhile, so the head stays where it is on the track.
            /// </summary>
            public void MarkStreamStale()
            {
                StreamTrack = -1;
            }

            public void Advance(long ns, SonyDriveKind kind)
            {
                if (StepRemainingNs > 0)
                {
                    StepRemainingNs -= ns;
                    if (StepRemainingNs < 0) StepRemainingNs = 0;
                }
                if (!MotorRunning) return;
                // Tachometer: 60 pulses per rotation, so the line changes 120 times per rotation.
                // The 800K drive sets its own speed from the track: one rotation is the track's
                // byte count at the disk's byte rate. The 400K drive turns at whatever speed the
                // board's pulse train sets; with none yet (0 rpm) its tachometer stays still.
                long halfPulseNs;
                if (kind == SonyDriveKind.SingleSided400K)
                {
                    if (SpeedControlRpm <= 0) return;
                    halfPulseNs = Math.Max(1, (long)(60.0 * NsPerSecond / SpeedControlRpm / 120.0));
                }
                else
                {
                    int trackBytes = StreamLength > 0 ? StreamLength : MacGcrCodec.TrackBytes(MacGcrCodec.SectorsPerTrack(Track));
                    halfPulseNs = Math.Max(1, trackBytes * DiskByteNs / 120);
                }
                _tachNs += ns;
                while (_tachNs >= halfPulseNs)
                {
                    _tachNs -= halfPulseNs;
                    TachHigh = !TachHigh;
                    TachToggles++;
                }
            }

            public byte CurrentStreamByte(SWIM1Controller chip)
            {
                if (StreamTrack != Track || StreamHead != Head || StreamLength == 0)
                {
                    chip.BuildStream(this);
                }
                if (StreamLength == 0) return 0xFF;
                return Stream[StreamPosition];
            }

            // Is the byte under the head a self-sync byte? Valid after CurrentStreamByte.
            public bool CurrentStreamIsSync => StreamLength > 0 && StreamIsSync[StreamPosition];

            public void AdvanceStream()
            {
                if (StreamLength == 0) return;
                StreamPosition++;
                if (StreamPosition >= StreamLength) StreamPosition = 0;
            }
        }

        #endregion Nested types
    }
}
