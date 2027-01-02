//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Machines.OperatorPanel;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.IEC;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Base;
using RetroCore.Chips.Intel.PPI;
using RetroCore.Chips.MOS.Rtc.RTC72421;
using RetroCore.Chips.MOS.VIA.MOS6522;
using RetroCore.CPU.Base;
using RetroCore.CPU.MOS6502;
using RetroCore.Machines.Base.Scheduler;
using RetroCore.SystemBus;

namespace RetroCore.Devices.IEC.Lle
{
    /// <summary>
    /// The CMD HD series hard drive (HD-20 to HD-200) as the real board: its own CPU running
    /// the real boot ROM, two 6522 VIAs, an 8255, the RTC-72421 clock and a SCSI hard disk
    /// that the ROM works by moving the SCSI lines by hand.
    /// </summary>
    /// <remarks>
    /// Where the facts come from. "ROM $xxxx" is an address in the boot ROM V2.80
    /// (cmd_hd_bootrom_v280.bin, SHA-1 defd8bc04a52904b8a3560f11c82126619513a10), read from a
    /// disassembly; the ROM is not in the repository. "Manual" is the CMD HD user's manual.
    /// "Not measured" marks what was not checked against the ROM or a real drive.
    ///
    /// Memory map:
    ///  - $0000-$7FFF RAM. $4000-$7FFF shows the RAM of $C000-$FFFF instead while 8255 port C
    ///    bit 1 is 0 (ROM $E022: the RAM test reaches $C000-$FFFF that way; ROM $DCAE: the
    ///    loader puts the top of the DOS there while the ROM is still switched in).
    ///  - $8000-$81FF VIA1, $8400-$85FF VIA2, $8800-$89FF 8255, $8C00-$8DFF clock chip
    ///    (ROM uses $8000-$800F, $8400-$840E, $8801-$8803, $8C00-$8C0F). That the chips
    ///    repeat through the rest of their block is not measured, and neither program we have
    ///    can settle it: counted in a run from power on with the system on the disk (boot ROM
    ///    V2.80, then HD DOS V1.92 starting, listing directories, changing partition, saving
    ///    files, SWAP 8, SWAP 9 and WRITE PROTECT), not one read or write reached
    ///    $8010-$81FF, $8410-$85FF, $8804-$89FF or $8C10-$8DFF.
    ///  - $8200-$83FF, $8600-$87FF, $8A00-$8BFF RAM between the chips (ROM $DCE7 keeps the
    ///    partition table there).
    ///  - $8F00 the lamp latch; the ROM reads it back (ROM $DDB6: LDA $8F00, AND #$DF,
    ///    STA $8F00), so a read gives the last value written. $8E00-$8EFF RAM that can always
    ///    be written (not measured: the same counted run had no read or write of $8E00-$8EFF
    ///    and none of $8F01-$8FFF, so what is there on the real drive is unknown).
    ///  - $9000-$BFFF RAM.
    ///  - $C000-$FFFF the 16 KB boot ROM while 8255 port C bit 0 is 1, RAM while it is 0
    ///    (ROM $E105: the stub that starts the DOS clears bit 0 and jumps through $FFFC).
    ///  - Writes into $8000-$FFFF reach the RAM only while latch bit 5 is 1 (ROM $DDC1 sets
    ///    it before a write to $9000 and ROM $DDB6 clears it after). That this also covers
    ///    $C000-$FFFF, and that the $4000 window is not covered, is not measured.
    ///
    /// IEC side, VIA1 port B (ROM $C5AB-$C76B): bit 0 DATA in, bit 2 CLK in, bit 7 ATN in,
    /// each 1 while the line is pulled low; bit 1 DATA out and bit 3 CLK out pull the line
    /// low when 1; bit 6 pulls ATN low when it is an output and 0 (ROM $CEF3, used to tell
    /// another drive its new number for SWAP); bit 4 is the gate that answers ATN: the board
    /// pulls DATA low while ATN is low and bit 4 is 1 (the ROM idles with $10 at $CECF and
    /// writes $02 at $C5B0 to take DATA over itself). CA1 is the ATN line itself: the ROM
    /// sets "falling edge" (PCR $00) and its interrupt must come when ATN goes low.
    /// Bit 5 (fast serial direction) and the VIA shift register pins CB1/CB2 are NOT wired
    /// to SRQ and DATA here: the drive never sees a fast host, so it always talks the plain
    /// slow protocol.
    ///
    /// SCSI side (ROM $D999-$DBD5): VIA2 port A is the data bus, inverted (the ROM does
    /// EOR #$FF on every byte). VIA2 port B in: bit 0 C/D, bit 1 MSG, bit 2 I/O, bit 5 BSY,
    /// bit 6 the ACK flip-flop, bit 7 REQ, each 1 while active. Port B out: bit 3 = 1 turns
    /// the data bus toward the VIA, 0 lets the VIA drive it; bit 4 = SEL. Every read or write
    /// of port A pulses CA2 (PCR $DB), which sets the ACK flip-flop; the flip-flop is held
    /// clear while REQ is off. 8255 port C: bit 2 ATN, bit 3 RST, bit 4 BSY out.
    /// The parity bit the ROM puts in latch bit 4 is not used: the SCSI bus here has no
    /// parity line. VIA2 CB2, which the ROM raises during selection (PCR $FB), is not wired
    /// to anything here: its job on the board is unknown.
    /// The disk is SCSI ID 0 (ROM $D1BA asks ID 0 first, and $D107 looks for the system area
    /// from ID 0 up); the drive itself is ID 7 (ROM $D267 puts $80 in $90E5).
    ///
    /// Front panel (ROM $DEE6, $CFD7): 8255 port B bit 1 SWAP 8, bit 2 SWAP 9, bit 3 WRITE
    /// PROTECT, 0 while pressed. Lamps: latch bit 0 ACTIVITY, bit 1 ERROR, bit 2 SWAP 8,
    /// bit 3 SWAP 9, bit 6 GEOS, bit 7 WRITE PROTECT, lit while 0 (bit numbers from the
    /// self test at ROM $DF4D, which lights one at a time). Which lamp is which bit: ERROR
    /// from ROM $D845, which flashes bit 1 after a failed boot; SWAP 8, SWAP 9 and WRITE
    /// PROTECT measured with HD DOS V1.92 running, which clears bit 2 after the SWAP 8
    /// button, bit 3 after SWAP 9 and bit 7 after WRITE PROTECT (C128CmdHdDosTests);
    /// ACTIVITY is bit 0 and GEOS bit 6: the self test lights the bits in the order 0, 1, 6, 2,
    /// 3, 7, and the manual (page 2-2) lists the lamps of that test in the order ACTIVITY,
    /// ERROR, GEOS, SWAP 8, SWAP 9, WRITE PROTECT.
    ///
    /// Device number: there are no jumpers. With no DOS on the disk, and in install or
    /// configuration mode, the boot ROM answers as device 30 (ROM $D27A). The DOS loaded
    /// from the disk answers as the number kept on the disk (12 after CREATE SYS, manual
    /// page 3-7). <see cref="IECDevice.DeviceNumber"/> is only the label the bus list shows.
    ///
    /// Speed: 2 MHz, the drive's own clock and not the computer's. No schematic or service manual
    /// of this drive was found, so the number is not proven; the ROM's serial timing loops fit it.
    /// </remarks>
    public sealed class CmdHdDrive : LleDriveBoard, IDisposable, IIecDriveStateSource, IIecFrontPanel
    {
        // One thing done to the front of the drive.
        private delegate void PanelPress();

        // ── Fields ──

        private readonly SystemBus.SystemBus _bus;
        private readonly CpuMOS6502 _cpu;
        private readonly MOS6522VIA _via1;
        private readonly MOS6522VIA _via2;
        private readonly I8255PPI _ppi;
        private readonly RTC72421 _rtc;
        private readonly DeviceScheduler _scheduler;
        private readonly SCSIBus _scsiBus;
        private readonly ScsiLineHost _scsiHost;
        private readonly SCSIFullDevice _scsiDisk;
        private readonly UpperMemory _upper;

        private readonly byte[] _ramLow = new byte[LowRamSize];
        private readonly byte[] _ramIoGaps = new byte[IoBlockSize];
        private readonly byte[] _ramMid = new byte[MidRamSize];
        private readonly byte[] _ramHigh = new byte[HighRamSize];
        private readonly byte[] _rom = new byte[RomSize];
        private readonly bool _hasRom;

        private CmdHdDiskImage? _image;

        // The lamp latch at $8F00 as last written.
        private byte _latch;

        // The 8255 port C pins as the board sees them.
        private byte _portCPins;

        // Front panel buttons, true while held down.
        private bool _swap8Down;
        private bool _swap9Down;
        private bool _writeProtectDown;

        // Drive cycles left until the buttons held by a press are let go; 0 = no press running.
        private long _buttonReleaseCycles;

        // True from ResetHolding until the ROM first reads the buttons: the countdown to
        // letting them go starts at that read.
        private bool _releaseAfterPanelRead;

        // The clock chip's time: the moment given at the start plus the drive time run since.
        private DateTime _clockStart;
        private long _clockCycles;

        // SCSI: the ACK flip-flop, and whether the data bus points at the VIA.
        private bool _ackFlipFlop;
        private bool _ackReleasePending;
        private bool _scsiBusToVia;

        // ── Constants ──

        /// <summary>
        /// The device number the boot ROM itself answers as (ROM $D27A).
        /// </summary>
        public const int BootRomDeviceNumber = 30;

        /// <summary>
        /// The device number of a drive fresh from CREATE SYS (manual page 3-7: "CREATE SYS
        /// sets these defaults to 12 and 1").
        /// </summary>
        public const int DefaultDeviceNumber = 12;

        /// <summary>
        /// The SCSI ID of the hard disk (ROM $D1BA).
        /// </summary>
        public const byte DiskScsiId = 0;

        /// <summary>
        /// The SCSI ID of the drive's own controller (ROM $D267).
        /// </summary>
        public const byte HostScsiId = 7;

        /// <summary>
        /// Drive CPU cycles per second.
        /// </summary>
        public const int CpuHz = 2_000_000;

        /// <summary>
        /// How long <see cref="PressSwap8"/> and the like hold a button: a quarter of a second
        /// of drive time. Our choice: long enough for the ROM's button poll and its wait for
        /// the button to be let go ($CFD7, $D060), short for a finger.
        /// </summary>
        public const long ButtonPressCycles = CpuHz / 4;

        private const int LowestLabelNumber = 8;

        private const int HighestLabelNumber = 30;

        private const int LowRamSize = 0x8000;

        private const int IoBlockSize = 0x1000;

        private const int MidRamSize = 0x3000;

        private const int HighRamSize = 0x4000;

        private const int RomSize = 0x4000;

        /// <summary>
        /// Size of the boot ROM file in bytes: the 16 KB ROM twice.
        /// </summary>
        public const int RomImageSize = 0x8000;

        // Heads and sectors a track of the disk as FORMAT UNIT and MODE SENSE see it: our choice.
        private const int DiskHeads = 16;

        private const int DiskSectorsPerTrack = 32;

        private const uint WindowBase = 0x4000;

        private const uint WindowEnd = 0x7FFF;

        private const uint IoBase = 0x8000;

        private const uint MidBase = 0x9000;

        private const uint MidEnd = 0xBFFF;

        private const uint HighBase = 0xC000;

        private const uint HighEnd = 0xFFFF;

        private const uint Via1Base = 0x8000;

        private const uint Via2Base = 0x8400;

        private const uint PpiBase = 0x8800;

        /// <summary>
        /// The drive's name, as the message about a missing ROM gives it.
        /// </summary>
        public const string DriveDisplayName = "CMD HD hard drive";

        private const string DriveFolder = "CMDHD";

        private static readonly string[] s_romFileNames =
        {
            "cmd_hd_bootrom_v280.bin",
        };

        private const string WindowOverlay = "CMDHD-C000-RAM-AT-4000";

        private const string RomOverlay = "CMDHD-ROM";

        private const string MidReadOverlay = "CMDHD-RAM-9000";

        private const string HighReadOverlay = "CMDHD-RAM-C000";

        // VIA1 port B (ROM $C5AB-$C76B).
        private const byte Pb0DataIn = 0x01;
        private const byte Pb1DataOut = 0x02;
        private const byte Pb2ClkIn = 0x04;
        private const byte Pb3ClkOut = 0x08;
        private const byte Pb4AtnGate = 0x10;
        private const byte Pb6AtnOut = 0x40;
        private const byte Pb7AtnIn = 0x80;

        // VIA1 port A: bit 6 in = the bus RESET line (1 = not pulled), bit 5 out = let a bus
        // RESET reset the drive. Not measured. What the ROM itself shows: at $DE76-$DE7D it
        // writes $FF to the port ($800F) and $3A to its direction register ($8003), so bit 5
        // is an output at 1 and bit 6 an input, which fits this wiring but does not prove it;
        // the ROM never reads the port.
        private const byte Pa5BusResetEnable = 0x20;
        private const byte Pa6BusResetIn = 0x40;

        // VIA2 port B (ROM $D9EB-$DBCC).
        private const byte ScsiPbCd = 0x01;
        private const byte ScsiPbMsg = 0x02;
        private const byte ScsiPbIo = 0x04;
        private const byte ScsiPbBusToVia = 0x08;
        private const byte ScsiPbSelOut = 0x10;
        private const byte ScsiPbBsy = 0x20;
        private const byte ScsiPbAck = 0x40;
        private const byte ScsiPbReq = 0x80;

        // 8255 port B in (ROM $DEE6) and port C out (ROM $DE47, $DB3E, $E105).
        private const byte PanelSwap8 = 0x02;
        private const byte PanelSwap9 = 0x04;
        private const byte PanelWriteProtect = 0x08;
        private const byte PanelScsiSelIn = 0x10;
        private const byte PortCRomIn = 0x01;
        private const byte PortCOwnRamAt4000 = 0x02;
        private const byte PortCScsiAtn = 0x04;
        private const byte PortCScsiRst = 0x08;
        private const byte PortCScsiBsy = 0x10;

        // 8255 control word bits that make a half of port C an input.
        private const byte PpiPortCUpperIn = 0x08;
        private const byte PpiPortCLowerIn = 0x01;
        private const uint PpiPortBRegister = 1;
        private const uint PpiPortCRegister = 2;
        private const uint PpiControlRegister = 3;
        private const byte PpiModeSetFlag = 0x80;

        // Lamp latch bits ($8F00).
        private const byte LatchActivity = 0x01;
        private const byte LatchError = 0x02;
        private const byte LatchSwap8 = 0x04;
        private const byte LatchSwap9 = 0x08;
        private const byte LatchRamWritable = 0x20;
        private const byte LatchGeos = 0x40;
        private const byte LatchWriteProtect = 0x80;

        // The latch after a reset: lamps off, RAM writable. Our choice: the ROM writes the
        // latch ($DEAD) before anything depends on it, so the real state cannot be seen.
        private const byte LatchAfterReset = 0xFF;

        private const int Via1IrqSource = 0;
        private const int Via2IrqSource = 1;

        // ── Events ──

        /// <summary>
        /// Raised before each drive CPU instruction with its address. For traces.
        /// </summary>
        public event DriveStepObserved? OnDriveStep;

        // ── Constructors ──

        /// <summary>
        /// Makes a drive with the boot ROM from the data folder and no disk.
        /// </summary>
        public CmdHdDrive()
            : this(FindRom(), null, DefaultDeviceNumber)
        {
        }

        /// <summary>
        /// Makes a drive.
        /// </summary>
        /// <param name="romImage">
        /// The boot ROM: the 32768-byte file (the 16 KB ROM twice) or the 16 KB alone. Null or
        /// another size gives a board with no ROM, whose CPU runs nothing useful.
        /// </param>
        /// <param name="image">
        /// The hard disk, or null for a drive with no disk mounted.
        /// </param>
        /// <param name="labelDeviceNumber">
        /// The number shown for the drive in the bus list.
        /// </param>
        public CmdHdDrive(byte[]? romImage, CmdHdDiskImage? image, int labelDeviceNumber = DefaultDeviceNumber)
            : base(labelDeviceNumber, LowestLabelNumber, HighestLabelNumber)
        {
            ClockMultiplier = CpuHz / 1_000_000;

            if (romImage != null && romImage.Length == RomImageSize)
            {
                // The file holds the 16 KB ROM twice; the board sees the upper half.
                Array.Copy(romImage, RomImageSize - RomSize, _rom, 0, RomSize);
                _hasRom = true;
            }
            else if (romImage != null && romImage.Length == RomSize)
            {
                Array.Copy(romImage, _rom, RomSize);
                _hasRom = true;
            }

            _via1 = new MOS6522VIA("CMDHD-VIA1-IEC");
            _via1.SetAddressRange(Via1Base, Via1Base + 0x0F);
            _via2 = new MOS6522VIA("CMDHD-VIA2-SCSI");
            _via2.SetAddressRange(Via2Base, Via2Base + 0x0F);
            _ppi = new I8255PPI(PpiBase, 4, "CMDHD-8255");
            _clockStart = DateTime.Now;
            _rtc = new RTC72421(ClockTime, "CMDHD-RTC");

            _upper = new UpperMemory(this);
            _bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.MOS6502)
                .Memory()
                    .Ram(0x0000, 0x7FFF, _ramLow, "CMDHD-RAM-0000")
                    .Device(_upper, "CMDHD-8000-FFFF")
                .Build();

            // Reads of the RAM and ROM above $8FFF come from overlays, so the DOS runs from
            // plain arrays; writes pass through them to UpperMemory, which knows the write
            // lock. The first overlay that covers an address wins, so the ROM goes in before
            // the RAM it hides.
            _bus.InstallOverlay(WindowBase, WindowEnd, _ramHigh, readOnly: false, WindowOverlay, enabled: false);
            _bus.InstallOverlay(HighBase, HighEnd, _rom, readOnly: true, RomOverlay, enabled: true);
            _bus.InstallOverlay(HighBase, HighEnd, _ramHigh, readOnly: true, HighReadOverlay, enabled: true);
            _bus.InstallOverlay(MidBase, MidEnd, _ramMid, readOnly: true, MidReadOverlay, enabled: true);

            // The boot ROM has no 65C02-only instruction in the code reached from its three
            // vectors (checked in the disassembly), so the ROM does not prove the CPU type.
            // The 65C02 is not measured.
            _cpu = new CpuMOS6502(_bus, CpuLevel6502.CMOS_65C02);

            _scheduler = new DeviceScheduler(CpuHz);
            _scheduler.RegisterDeviceByInterval(_via1, 1, "CMDHD-VIA1");
            _scheduler.RegisterDeviceByInterval(_via2, 1, "CMDHD-VIA2");

            _via1.OnPortBOutput += OnVia1PortBOutput;
            _via1.OnInterruptChanged += OnVia1Irq;
            _via2.OnInterruptChanged += OnVia2Irq;
            _via2.OnPortAOutput += OnVia2PortAOutput;
            _via2.OnPortBOutput += OnVia2PortBOutput;
            _via2.OnCa2Output += OnVia2Ca2Output;
            _ppi.OnPortCChanged += OnPpiPortCChanged;

            // The SCSI bus inside the box: the hard disk and the drive's own port pins.
            // The disk is made through the factory of the SCSI bus package, so this package
            // needs no reference to the package that holds the disk model (two device
            // packages do not reference each other). The program that uses the drive must
            // have that package loaded; the factory says so when it is not.
            _scsiBus = new SCSIBus();
            _scsiHost = new ScsiLineHost(_scsiBus, HostScsiId, "CMDHD-SCSI-HOST");
            _scsiHost.OnLinesChanged += OnScsiLinesChanged;
            _scsiDisk = SCSIDeviceFactory.Create(_scsiBus, DiskScsiId, CpuHz, BuildDiskConfig(image));
            _scsiDisk.BlockReadCallback = ReadDisk;
            _scsiDisk.BlockWriteCallback = WriteDisk;
            _scsiDisk.IsMountedCallback = IsDiskMounted;
            _scsiDisk.DeviceInfoCallback = DescribeDisk;

            // The SCSI bus runs on the clock of the board, after the VIAs had that clock. The CPU reports its
            // clocks to the board's scheduler before each access to data, so a port of a VIA and a line of the SCSI
            // bus are read and written in the clock of the instruction in which the 65C02 does it.
            _scheduler.RegisterDeviceByInterval(new ScsiBusClock(_scsiBus), 1, "CMDHD-SCSI-bus");
            _cpu.AttachAccessClock(new CpuAccessClock(_scheduler));
            _image = image;

            FrontPanel = BuildFrontPanel();
            PowerOn();
        }

        // ── Properties ──

        /// <summary>
        /// True when a boot ROM of the right size was given.
        /// </summary>
        public bool HasRom => _hasRom;

        /// <summary>
        /// The drive CPU's program counter.
        /// </summary>
        public ushort ProgramCounter => _cpu.Registers.State.PC;

        /// <inheritdoc/>
        public override CpuMOS6502 Cpu => _cpu;

        /// <summary>
        /// VIA1 at $8000: the IEC side.
        /// </summary>
        public MOS6522VIA Via1 => _via1;

        /// <summary>
        /// VIA2 at $8400: the SCSI side.
        /// </summary>
        public MOS6522VIA Via2 => _via2;

        /// <summary>
        /// The 8255 at $8800.
        /// </summary>
        public I8255PPI Ppi => _ppi;

        /// <summary>
        /// The clock chip at $8C00.
        /// </summary>
        public RTC72421 Clock => _rtc;

        /// <summary>
        /// The SCSI bus inside the drive.
        /// </summary>
        public SCSIBus ScsiBus => _scsiBus;

        /// <summary>
        /// The hard disk on the SCSI bus (its <c>OnCommand</c> event shows each command).
        /// </summary>
        public SCSIFullDevice ScsiDisk => _scsiDisk;

        /// <summary>
        /// The mounted disk file, or null.
        /// </summary>
        public CmdHdDiskImage? Image => _image;

        /// <summary>
        /// The lamp latch at $8F00 as last written (a lamp is lit while its bit is 0).
        /// </summary>
        public byte LampLatch => _latch;

        /// <summary>
        /// The ACTIVITY lamp.
        /// </summary>
        public bool ActivityLamp => (_latch & LatchActivity) == 0;

        /// <summary>
        /// The ERROR lamp.
        /// </summary>
        public bool ErrorLamp => (_latch & LatchError) == 0;

        /// <inheritdoc/>
        public IReadOnlyList<OperatorPanelElement> FrontPanel { get; }

        /// <inheritdoc/>
        public IecDriveState ReadDriveState()
        {
            return new IecDriveState { LightOn = ActivityLamp, ErrorLightOn = ErrorLamp };
        }

        /// <summary>
        /// The SWAP 8 lamp.
        /// </summary>
        public bool Swap8Lamp => (_latch & LatchSwap8) == 0;

        /// <summary>
        /// The SWAP 9 lamp.
        /// </summary>
        public bool Swap9Lamp => (_latch & LatchSwap9) == 0;

        /// <summary>
        /// The GEOS lamp.
        /// </summary>
        public bool GeosLamp => (_latch & LatchGeos) == 0;

        /// <summary>
        /// The WRITE PROTECT lamp.
        /// </summary>
        public bool WriteProtectLamp => (_latch & LatchWriteProtect) == 0;

        /// <summary>
        /// True while the boot ROM is switched in at $C000-$FFFF; false once the DOS runs from RAM.
        /// </summary>
        public bool RomSwitchedIn => (_portCPins & PortCRomIn) != 0;

        /// <summary>
        /// True while the SWAP 8 button is held down.
        /// </summary>
        public bool Swap8Down => _swap8Down;

        /// <summary>
        /// True while the SWAP 9 button is held down.
        /// </summary>
        public bool Swap9Down => _swap9Down;

        /// <summary>
        /// True while the WRITE PROTECT button is held down.
        /// </summary>
        public bool WriteProtectDown => _writeProtectDown;

        /// <inheritdoc/>
        public override bool IsHalted =>
            (_cpu.Registers.State.stopMode & (StopMode.STOP | StopMode.HALT | StopMode.CRASHED)) != 0;

        // ── Public methods ──

        /// <summary>
        /// Finds the boot ROM file in the data folder (<c>Drives/CMDHD/ROMs</c>).
        /// </summary>
        /// <returns>
        /// The file's bytes, or null when it is not there.
        /// </returns>
        public static byte[]? FindRom()
        {
            return LleDriveRoms.Find(DriveFolder, s_romFileNames, RomImageSize);
        }

        /// <summary>
        /// Says in plain words that the boot ROM is not installed: the drive, the file name wanted, the
        /// size and the folder searched.
        /// </summary>
        /// <returns>
        /// The text.
        /// </returns>
        public static string DescribeMissingRom()
        {
            return LleDriveRoms.DescribeMissingRom(DriveDisplayName, DriveFolder, s_romFileNames, RomImageSize);
        }

        /// <summary>
        /// Whether the disk in the drive is this file.
        /// </summary>
        /// <param name="path">
        /// A file.
        /// </param>
        /// <returns>
        /// <c>true</c> when it is.
        /// </returns>
        public bool HoldsFile(string path)
        {
            return _image?.FilePath != null && System.IO.Path.GetFullPath(_image.FilePath) == System.IO.Path.GetFullPath(path);
        }

        /// <summary>
        /// Reads a byte of the drive's memory as its CPU sees it.
        /// </summary>
        /// <param name="address">
        /// The address.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        public byte Peek(uint address) => _bus.ReadMemory(address & 0xFFFF);

        /// <summary>
        /// Writes a byte of the drive's memory as its CPU would.
        /// </summary>
        /// <param name="address">
        /// The address.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void Poke(uint address, byte value) => _bus.WriteMemory(address & 0xFFFF, value);

        /// <summary>
        /// Puts a disk in the drive, or takes it out with null. The disk that was mounted is
        /// closed. The drive is not reset: do that with <see cref="PressReset"/>.
        /// </summary>
        /// <param name="image">
        /// The disk file, or null.
        /// </param>
        public void MountImage(CmdHdDiskImage? image)
        {
            if (_image != null && !ReferenceEquals(_image, image))
            {
                _image.Dispose();
            }
            _image = image;
            // FORMAT UNIT goes by the cylinders, so they follow the size of the new disk.
            (_scsiDisk as ISCSIConfigurable)?.SetConfigValue("Cylinders", CylindersOf(image).ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// Power off and on: the RAM is cleared, so the ROM finds no warm-start mark and runs
        /// its whole self test (ROM $DEBD, $DF4D). No button is held.
        /// </summary>
        public void PowerOn()
        {
            Array.Clear(_ramLow);
            Array.Clear(_ramIoGaps);
            Array.Clear(_ramMid);
            Array.Clear(_ramHigh);
            _swap8Down = false;
            _swap9Down = false;
            _writeProtectDown = false;
            _buttonReleaseCycles = 0;
            _rtc.Reset();
            Reset();
        }

        /// <summary>
        /// The RESET button: the board is reset with the RAM kept, and with the other buttons
        /// as they are held at this moment (the ROM reads them at $DEE6).
        /// </summary>
        public void PressReset()
        {
            Reset();
        }

        /// <summary>
        /// Holds buttons down, presses RESET, and lets the buttons go a quarter of a second
        /// of drive time (<see cref="ButtonPressCycles"/>) after the ROM has read them: the
        /// way the manual says to reach the special modes.
        /// </summary>
        /// <remarks>
        /// The ROM reads the buttons once, at $DEE6: after the self test when the power was
        /// off (measured: 7,884,000 drive cycles after the reset, close to 4 seconds), at
        /// once after a reset with the RAM kept. Install mode then waits for the buttons to
        /// be let go, and starts a disk test instead when the clock's seconds digit has
        /// moved on by 5 before that (ROM $D0DE-$D103). A hold of a fixed time from the reset
        /// cannot be right for both cases, so the hold is counted from the ROM's read. Our
        /// choice, standing in for a person who lets go when the drive has started.
        /// </remarks>
        /// <param name="swap8">
        /// Hold SWAP 8.
        /// </param>
        /// <param name="swap9">
        /// Hold SWAP 9.
        /// </param>
        /// <param name="writeProtect">
        /// Hold WRITE PROTECT.
        /// </param>
        public void ResetHolding(bool swap8, bool swap9, bool writeProtect)
        {
            _swap8Down = swap8;
            _swap9Down = swap9;
            _writeProtectDown = writeProtect;
            Reset();
            _releaseAfterPanelRead = true;
        }

        /// <summary>
        /// Install mode (manual page 3-6): hold SWAP 8 and SWAP 9, press RESET. The boot ROM
        /// then answers as device 30 without looking for a DOS on the disk (ROM $D0DB).
        /// </summary>
        public void ResetIntoInstallMode()
        {
            ResetHolding(swap8: true, swap9: true, writeProtect: false);
        }

        /// <summary>
        /// Configuration mode (manual page 3-6): hold WRITE PROTECT, press RESET. The boot
        /// ROM finds the system area on the disk and then answers as device 30 (ROM $D0C2).
        /// </summary>
        public void ResetIntoConfigurationMode()
        {
            ResetHolding(swap8: false, swap9: false, writeProtect: true);
        }

        /// <summary>
        /// Holds or lets go of the SWAP 8 button.
        /// </summary>
        /// <param name="down">
        /// True = held down.
        /// </param>
        public void SetSwap8Button(bool down)
        {
            _swap8Down = down;
            PresentPanel();
        }

        /// <summary>
        /// Holds or lets go of the SWAP 9 button.
        /// </summary>
        /// <param name="down">
        /// True = held down.
        /// </param>
        public void SetSwap9Button(bool down)
        {
            _swap9Down = down;
            PresentPanel();
        }

        /// <summary>
        /// Holds or lets go of the WRITE PROTECT button.
        /// </summary>
        /// <param name="down">
        /// True = held down.
        /// </param>
        public void SetWriteProtectButton(bool down)
        {
            _writeProtectDown = down;
            PresentPanel();
        }

        /// <summary>
        /// Presses SWAP 8 and lets it go after <see cref="ButtonPressCycles"/>.
        /// </summary>
        public void PressSwap8()
        {
            SetSwap8Button(true);
            _buttonReleaseCycles = ButtonPressCycles;
        }

        /// <summary>
        /// Presses SWAP 9 and lets it go after <see cref="ButtonPressCycles"/>.
        /// </summary>
        public void PressSwap9()
        {
            SetSwap9Button(true);
            _buttonReleaseCycles = ButtonPressCycles;
        }

        /// <summary>
        /// Presses WRITE PROTECT and lets it go after <see cref="ButtonPressCycles"/>. The
        /// program in the drive turns write protection on or off on each press (ROM $CFD9).
        /// </summary>
        public void PressWriteProtect()
        {
            SetWriteProtectButton(true);
            _buttonReleaseCycles = ButtonPressCycles;
        }

        /// <summary>
        /// Resets the board: chips, CPU, SCSI lines. The RAM and the buttons are left as they
        /// are (the RESET button and a reset from the IEC bus do this).
        /// </summary>
        public override void Reset()
        {
            _via1.Reset();
            _via2.Reset();
            _ppi.Reset();
            _scheduler.ResetScheduling();
            ResetSharedState();

            _latch = LatchAfterReset;
            _ackFlipFlop = false;
            _ackReleasePending = false;
            _scsiBusToVia = false;
            _buttonReleaseCycles = 0;
            _releaseAfterPanelRead = false;
            _scsiHost.ReleaseAll();

            // The 8255 comes out of reset with every port an input; the board then sees
            // port C as all ones, which is what puts the ROM at $C000 for the reset vector.
            ApplyPortCPins();
            PresentPanel();
            PresentScsi();

            _cpu.Reset();
            _cpu.RaiseInterrupt(IrqType.RESET);
            _cpu.ClearInterrupt(IrqType.IRQ);

            // CA1 is the ATN line, high while nobody pulls it. The VIA must know that level to see
            // the first ATN as a falling edge.
            _via1.SetCa1(true);
            ReleaseAllBusLines();
            PresentBus();
        }

        // The SCSI bus as a part on the board's scheduler: it runs for each clock of the board.
        private sealed class ScsiBusClock : ISchedulableDevice
        {
            private readonly SCSIBus _bus;

            public ScsiBusClock(SCSIBus bus) => _bus = bus;

            public void Clock(in SchedulerTick tick) => _bus.Run(tick.Clocks);
        }

        /// <inheritdoc/>
        public override int Step()
        {
            if (_ackReleasePending)
            {
                // The target took REQ away during the last instruction: let go of ACK now,
                // outside the target's own handling of the ACK edge.
                _ackReleasePending = false;
                _scsiHost.SetControl(0, SCSIControl.Acknowledge);
            }

            // The IRQ input of the CPU is the level of the line: low while a VIA asks, high when both let go.
            if (_via1.InterruptAck(0) || _via2.InterruptAck(0))
            {
                _cpu.RaiseInterrupt(IrqType.IRQ);
            }
            else
            {
                _cpu.ClearInterrupt(IrqType.IRQ);
            }

            // The chips and the SCSI bus get their clocks inside the instruction: the CPU reports its clocks to
            // the board's scheduler before each access to data and at the end.
            OnDriveStep?.Invoke(_cpu.Registers.State.PC);
            int cycles = _cpu.ExecuteOne();
            _clockCycles += cycles;

            if (_buttonReleaseCycles > 0)
            {
                _buttonReleaseCycles -= cycles;
                if (_buttonReleaseCycles <= 0)
                {
                    _buttonReleaseCycles = 0;
                    _swap8Down = false;
                    _swap9Down = false;
                    _writeProtectDown = false;
                    PresentPanel();
                }
            }
            return cycles;
        }

        /// <summary>
        /// Sets the clock chip's time source to count on from a given moment. Without this
        /// the clock starts at the host's time when the drive was made. In both cases the
        /// clock then runs on drive time (one second each <see cref="CpuHz"/> cycles), not on
        /// the host's clock, so the clock chip and the drive's CPU never drift apart: the ROM
        /// times a held button by the seconds digit (ROM $D0DE).
        /// </summary>
        /// <param name="start">
        /// The time the clock shows now.
        /// </param>
        public void SetClockStart(DateTime start)
        {
            _clockStart = start;
            _clockCycles = 0;
        }

        /// <summary>
        /// Closes the mounted disk file.
        /// </summary>
        public void Dispose()
        {
            if (_image != null)
            {
                _image.Dispose();
                _image = null;
            }
        }

        // ── Protected methods ──

        /// <inheritdoc/>
        protected override void OnBusChanged(IECLine busState)
        {
            if ((busState & IECLine.Reset) != 0)
            {
                // A RESET on the IEC bus resets the drive only while VIA1 port A bit 5 is an
                // output and 1 (not measured; see Pa5BusResetEnable).
                if ((_via1.PortAOutputRegister & _via1.PortADirection & Pa5BusResetEnable) != 0)
                {
                    Reset();
                }
                return;
            }
            PresentBus();
        }

        /// <inheritdoc/>
        protected override void PresentBus()
        {
            bool atn = Reads(IECLine.Atn);
            byte pb = 0;
            if (Reads(IECLine.Data))
            {
                pb |= Pb0DataIn;
            }
            if (Reads(IECLine.Clk))
            {
                pb |= Pb2ClkIn;
            }
            if (atn)
            {
                pb |= Pb7AtnIn;
            }
            _via1.SetPortBInput(pb);
            // Nobody pulls a pin of this port low; bit 6 is the bus RESET line (Pa6BusResetIn).
            _via1.SetPortAInput(0xFF);

            if (AtnChanged(atn))
            {
                // CA1 is the ATN line itself: low while ATN is pulled.
                _via1.SetCa1(!atn);
            }
            RecomputeIecOutput(_via1.PortBOutputRegister, _via1.PortBDirection);
        }

        /// <inheritdoc/>
        protected override void SetCpuIrq(bool asserted)
        {
            if (asserted)
            {
                _cpu.RaiseInterrupt(IrqType.IRQ);
            }
            else
            {
                _cpu.ClearInterrupt(IrqType.IRQ);
            }
        }

        // ── Private methods ──

        // The front of the drive (manual pages 3-1 to 3-6). The two modes are RESET with other buttons held,
        // which one click of a mouse cannot do. Lamp colours: the manual says green for ACTIVITY (page 3-3)
        // and red for SWAP (3-1) and WRITE PROTECT (3-2). It names none for ERROR and GEOS: red is our choice.
        private OperatorPanelElement[] BuildFrontPanel()
        {
            return new OperatorPanelElement[]
            {
                Button("reset", "RESET", "Starts the drive again. It loads its system from its disk and answers as the number kept there.", PressReset),
                Button("swap8", "SWAP 8", "Makes the drive number 8, and gives a drive that was 8 this one's number. Press again to change back.", PressSwap8),
                Button("swap9", "SWAP 9", "Makes the drive number 9, and gives a drive that was 9 this one's number. Press again to change back.", PressSwap9),
                Button("writeprotect", "WRITE PROTECT", "Stops all writing to the disk, or allows it again.", PressWriteProtect),
                Button("install", "Install mode", "RESET with SWAP 8 and SWAP 9 held: the drive answers as number 30, for LLFORMAT and CREATE SYS on a disk without a system.", ResetIntoInstallMode),
                Button("configure", "Configuration mode", "RESET with WRITE PROTECT held: the drive answers as number 30, for HD-TOOLS (partitions, default number) and REWRITE DOS.", ResetIntoConfigurationMode),
                Lamp("activity", "ACTIVITY", "The drive is at work.", OperatorLampColour.Green, () => ActivityLamp),
                Lamp("error", "ERROR", "The last command went wrong.", OperatorLampColour.Red, () => ErrorLamp),
                Lamp("geos", "GEOS", "The GEOS lamp of the drive.", OperatorLampColour.Red, () => GeosLamp),
                Lamp("swap8lamp", "SWAP 8", "The drive answers as number 8.", OperatorLampColour.Red, () => Swap8Lamp),
                Lamp("swap9lamp", "SWAP 9", "The drive answers as number 9.", OperatorLampColour.Red, () => Swap9Lamp),
                Lamp("writeprotectlamp", "WRITE PROTECT", "Nothing can be written to the disk.", OperatorLampColour.Red, () => WriteProtectLamp),
            };
        }

        private static OperatorKey Button(string name, string label, string help, PanelPress press)
        {
            return new OperatorKey(name, label, help, _ =>
            {
                press();
                return label + " pressed.";
            });
        }

        private static OperatorLamp Lamp(string name, string label, string help, OperatorLampColour colour, OperatorLampState state)
        {
            return new OperatorLamp(name, label, help, state) { Colour = colour };
        }

        private DateTime ClockTime()
        {
            return _clockStart.AddTicks(_clockCycles * (TimeSpan.TicksPerSecond / CpuHz));
        }

        // The ROM has read the buttons: a hold from ResetHolding now runs out.
        private void OnPanelRead()
        {
            if (_releaseAfterPanelRead)
            {
                _releaseAfterPanelRead = false;
                _buttonReleaseCycles = ButtonPressCycles;
            }
        }

        // What the disk tells a program that asks (INQUIRY, MODE SENSE). The boot ROM asks
        // neither. The maker and product texts are our own: the manual does not name the
        // disk mechanisms CMD fitted.
        private static SCSIDeviceConfig BuildDiskConfig(CmdHdDiskImage? image)
        {
            return new SCSIDeviceConfig
            {
                DeviceType = SCSIDeviceType.HardDisk,
                Removable = false,
                Cylinders = CylindersOf(image),
                Heads = DiskHeads,
                SectorsPerTrack = DiskSectorsPerTrack,
                SectorBytes = CmdHdDiskImage.SectorSize,
                Vendor = "RETROCOR",
                Product = "CMD HD DISK",
                Revision = "1.00",
                // READ CAPACITY gives the size of the file, not of the made-up geometry.
                CapacityFromImage = true,
            };
        }

        // FORMAT UNIT in the disk model walks cylinders x heads x sectors, so the three must cover
        // every sector of the file: a cylinder count rounded up does, and the part past the end of
        // the file is refused by WriteDisk.
        private static ushort CylindersOf(CmdHdDiskImage? image)
        {
            long sectors = image != null ? image.SectorCount : CmdHdDiskImage.SectorsOf(CmdHdModel.Hd200);
            const int perCylinder = DiskHeads * DiskSectorsPerTrack;
            return (ushort)Math.Min((sectors + perCylinder - 1) / perCylinder, ushort.MaxValue);
        }

        private byte[] ReadDisk(string controllerId, int deviceNum, long position, int count)
        {
            if (_image == null)
            {
                throw new System.IO.IOException("No disk in the CMD HD.");
            }
            return _image.Read(position, count);
        }

        private void WriteDisk(string controllerId, int deviceNum, long position, byte[] data)
        {
            if (_image == null)
            {
                throw new System.IO.IOException("No disk in the CMD HD.");
            }
            _image.Write(position, data);
        }

        private bool IsDiskMounted(string controllerId, int deviceNum)
        {
            return _image != null;
        }

        private DeviceInfo? DescribeDisk(string controllerId, int deviceNum)
        {
            if (_image == null)
            {
                return null;
            }
            return new DeviceInfo
            {
                FilePath = _image.FilePath ?? string.Empty,
                Size = _image.LengthInBytes,
                IsReadOnly = _image.IsReadOnly,
            };
        }

        private void OnVia1Irq(bool asserted)
        {
            SetIrqSource(Via1IrqSource, asserted);
        }

        private void OnVia2Irq(bool asserted)
        {
            SetIrqSource(Via2IrqSource, asserted);
        }

        private void OnVia1PortBOutput(byte data, byte ddr)
        {
            RecomputeIecOutput(data, ddr);
        }

        // Works out which IEC lines the board pulls low from VIA1 port B.
        private void RecomputeIecOutput(byte orb, byte ddr)
        {
            byte driven = (byte)(orb & ddr);
            IECLine lines = IECLine.None;

            // The gate that answers ATN before the ROM does: DATA is pulled while ATN is low
            // and port B bit 4 is 1 (ROM $CECF idles with $10; ROM $C5B0 writes $02).
            bool atnGate = Reads(IECLine.Atn) && (driven & Pb4AtnGate) != 0;
            if ((driven & Pb1DataOut) != 0 || atnGate)
            {
                lines |= IECLine.Data;
            }
            if ((driven & Pb3ClkOut) != 0)
            {
                lines |= IECLine.Clk;
            }
            // ATN out works the other way round: pulled while the pin is an output and 0
            // (ROM $CEFA: port B = $00, then DDRB = $7A, to send; $CF8D: bit 6 back to 1).
            if ((ddr & Pb6AtnOut) != 0 && (orb & Pb6AtnOut) == 0)
            {
                lines |= IECLine.Atn;
            }
            SetOutput(lines);
        }

        private void OnVia2PortAOutput(byte data, byte ddr)
        {
            DriveScsiData();
        }

        private void OnVia2PortBOutput(byte data, byte ddr)
        {
            byte driven = (byte)(data & ddr);
            _scsiBusToVia = (driven & ScsiPbBusToVia) != 0;
            DriveScsiData();
            _scsiHost.SetControl((driven & ScsiPbSelOut) != 0 ? SCSIControl.Select : 0, SCSIControl.Select);
        }

        // Puts VIA2 port A on the SCSI data lines. The bus is inverted between the VIA and
        // the SCSI connector (the ROM does EOR #$FF on every byte), and a pin that is an
        // input pulls nothing. The byte is read from the VIA's register, which is new before the
        // VIA pulses CA2 (ACK): the target must find the new byte at that ACK.
        private void DriveScsiData()
        {
            byte driven = (byte)(~_via2.PortAOutputRegister & _via2.PortADirection);
            _scsiHost.SetData(_scsiBusToVia ? (byte)0 : driven);
        }

        private void OnVia2Ca2Output(bool state)
        {
            // The low going edge of the CA2 pulse the VIA makes for every read or write of
            // port A sets the ACK flip-flop. The flip-flop is held clear while REQ is off:
            // the ROM writes port A during selection ($DB90) and must not find ACK set when
            // the command phase starts ($DA9A waits for bit 6 to be 0 before the first REQ).
            if (state || _ackFlipFlop)
            {
                return;
            }
            if ((_scsiHost.Control & SCSIControl.Request) == 0)
            {
                return;
            }
            _ackFlipFlop = true;
            _ackReleasePending = false;
            DriveScsiData();
            PresentScsi();
            _scsiHost.SetControl(SCSIControl.Acknowledge, SCSIControl.Acknowledge);
        }

        private void OnScsiLinesChanged(SCSIControl control, byte data)
        {
            if ((control & SCSIControl.Request) == 0 && _ackFlipFlop)
            {
                // REQ went away: the flip-flop clears. The ACK line is let go at the start of
                // the next instruction (see Step).
                _ackFlipFlop = false;
                _ackReleasePending = true;
            }
            PresentScsi();
        }

        // Puts the SCSI lines on the pins that read them.
        private void PresentScsi()
        {
            SCSIControl control = _scsiHost.Control;
            byte pb = 0;
            if ((control & SCSIControl.Control) != 0)
            {
                pb |= ScsiPbCd;
            }
            if ((control & SCSIControl.Message) != 0)
            {
                pb |= ScsiPbMsg;
            }
            if ((control & SCSIControl.Input) != 0)
            {
                pb |= ScsiPbIo;
            }
            if ((control & SCSIControl.Busy) != 0)
            {
                pb |= ScsiPbBsy;
            }
            if (_ackFlipFlop)
            {
                pb |= ScsiPbAck;
            }
            if ((control & SCSIControl.Request) != 0)
            {
                pb |= ScsiPbReq;
            }
            _via2.SetPortBInput(pb);
            if ((control & SCSIControl.Request) != 0)
            {
                // The byte is taken while REQ is on. The target may let go of the data lines once
                // REQ is off, so the pins keep the byte of the last REQ.
                _via2.SetPortAInput((byte)~_scsiHost.Data);
            }
            PresentPanel();
        }

        // Puts the buttons and the SCSI SEL line on 8255 port B. Bits 0, 5, 6 and 7 are the
        // parallel port inputs; nothing is plugged in there and they read 0 (not measured).
        private void PresentPanel()
        {
            byte pb = 0;
            if (!_swap8Down)
            {
                pb |= PanelSwap8;
            }
            if (!_swap9Down)
            {
                pb |= PanelSwap9;
            }
            if (!_writeProtectDown)
            {
                pb |= PanelWriteProtect;
            }
            if ((_scsiHost.Control & SCSIControl.Select) != 0)
            {
                pb |= PanelScsiSelIn;
            }
            _ppi.SetPortBInput(pb);
        }

        private void OnPpiPortCChanged(byte value)
        {
            ApplyPortCPins();
        }

        // Works out the port C pins and what they switch. A half of port C that is an input
        // (as after reset) is seen as ones by the board: the ROM must be at $C000 when the
        // CPU fetches the reset vector, before the ROM has set the 8255 up.
        private void ApplyPortCPins()
        {
            byte control = _ppi.PeekPort(PpiBase + PpiControlRegister);
            byte latch = _ppi.PeekPort(PpiBase + PpiPortCRegister);
            bool lowerIn = (control & PpiPortCLowerIn) != 0;
            bool upperIn = (control & PpiPortCUpperIn) != 0;
            byte pins = (byte)((lowerIn ? 0x0F : (latch & 0x0F)) | (upperIn ? 0xF0 : (latch & 0xF0)));
            _portCPins = pins;

            _bus.SetOverlayEnabled(RomOverlay, (pins & PortCRomIn) != 0);
            _bus.SetOverlayEnabled(WindowOverlay, (pins & PortCOwnRamAt4000) == 0);

            // The SCSI lines are driven only while the pins are outputs. What the board does
            // with them while they are inputs is unknown; our choice is to leave the lines
            // alone, so a reset of the drive does not also reset the disk.
            SCSIControl lines = 0;
            if (!lowerIn)
            {
                if ((pins & PortCScsiAtn) != 0)
                {
                    lines |= SCSIControl.Attention;
                }
                if ((pins & PortCScsiRst) != 0)
                {
                    lines |= SCSIControl.Reset;
                }
            }
            if (!upperIn && (pins & PortCScsiBsy) != 0)
            {
                lines |= SCSIControl.Busy;
            }
            _scsiHost.SetControl(lines, SCSIControl.Attention | SCSIControl.Reset | SCSIControl.Busy);
        }

        // ── Nested types ──

        /// <summary>
        /// The drive's address space from $8000 up as the CPU's writes and the chip reads see
        /// it: the four chips, the lamp latch, and the RAM with its write lock.
        /// </summary>
        [ChipRegisterMap(typeof(CmdHdLatchRegister))]
        private sealed class UpperMemory : ChipBase, IMemoryDevice
        {
            private readonly CmdHdDrive _drive;

            // Within $8000-$8FFF: bits 11-10 pick the chip, bit 9 = 1 is RAM instead.
            private const uint BlockMask = 0x0E00;
            private const uint Via1Block = 0x0000;
            private const uint Via2Block = 0x0400;
            private const uint PpiBlock = 0x0800;
            private const uint RtcBlock = 0x0C00;
            private const uint FreeRamBlock = 0x0E00;
            private const uint LatchPage = 0x0F00;
            private const uint PageMask = 0x0F00;
            private const uint ViaRegisterMask = 0x000F;
            private const uint PpiRegisterMask = 0x0003;

            public UpperMemory(CmdHdDrive drive)
            {
                _drive = drive;
                Name = "CMDHD-8000-FFFF";
            }

            public uint StartAddress => IoBase;

            public uint EndAddress => HighEnd;

            public uint Size => HighEnd - IoBase + 1;

            public ushort MemoryType { get; set; }

            public bool IsMappedAddress(uint address) => address >= IoBase && address <= HighEnd;

            public override void Reset()
            {
            }

            public byte ReadByte(uint address) => Read(address, peek: false);

            public override byte PeekByte(uint address) => Read(address, peek: true);

            public void WriteByte(uint address, byte value)
            {
                CmdHdDrive drive = _drive;
                bool writable = (drive._latch & LatchRamWritable) != 0;

                if (address >= HighBase)
                {
                    if (writable)
                    {
                        drive._ramHigh[address - HighBase] = value;
                    }
                    return;
                }
                if (address >= MidBase)
                {
                    if (writable)
                    {
                        drive._ramMid[address - MidBase] = value;
                    }
                    return;
                }

                uint offset = address - IoBase;
                switch (offset & BlockMask)
                {
                    case Via1Block:
                        drive._via1.WriteByte(Via1Base | (offset & ViaRegisterMask), value);
                        return;
                    case Via2Block:
                        drive._via2.WriteByte(Via2Base | (offset & ViaRegisterMask), value);
                        return;
                    case PpiBlock:
                        WritePpi(offset & PpiRegisterMask, value);
                        return;
                    case RtcBlock:
                        drive._rtc.Write((int)offset, value);
                        return;
                    case FreeRamBlock:
                        // $8E00-$8FFF is written whatever the lock says: the ROM changes the
                        // lock bit itself by reading $8F00 back while the lock is on.
                        drive._ramIoGaps[offset] = value;
                        if ((offset & PageMask) == LatchPage)
                        {
                            drive._latch = value;
                        }
                        return;
                    default:
                        if (writable)
                        {
                            drive._ramIoGaps[offset] = value;
                        }
                        return;
                }
            }

            private byte Read(uint address, bool peek)
            {
                CmdHdDrive drive = _drive;
                if (address >= HighBase)
                {
                    return drive.RomSwitchedIn ? drive._rom[address - HighBase] : drive._ramHigh[address - HighBase];
                }
                if (address >= MidBase)
                {
                    return drive._ramMid[address - MidBase];
                }

                uint offset = address - IoBase;
                switch (offset & BlockMask)
                {
                    case Via1Block:
                        return peek
                            ? drive._via1.PeekByte(Via1Base | (offset & ViaRegisterMask))
                            : drive._via1.ReadByte(Via1Base | (offset & ViaRegisterMask));
                    case Via2Block:
                        return peek
                            ? drive._via2.PeekByte(Via2Base | (offset & ViaRegisterMask))
                            : drive._via2.ReadByte(Via2Base | (offset & ViaRegisterMask));
                    case PpiBlock:
                        if (peek)
                        {
                            return drive._ppi.PeekPort(PpiBase | (offset & PpiRegisterMask));
                        }
                        if ((offset & PpiRegisterMask) == PpiPortBRegister)
                        {
                            drive.OnPanelRead();
                        }
                        return drive._ppi.ReadPort(PpiBase | (offset & PpiRegisterMask));
                    case RtcBlock:
                        // The clock chip drives 4 data lines; the upper 4 read 0 here (not
                        // measured; the ROM masks them off at $E415).
                        return drive._rtc.Read((int)offset);
                    default:
                        return drive._ramIoGaps[offset];
                }
            }

            // A mode word clears the 8255's output latches (Intel 8255A data sheet, "Mode
            // Selection": "When the mode is changed, all output registers ... are reset").
            // The chip model keeps them, so it is done here; the ROM depends on it (the stub
            // at $0002 exists because the mode write takes the ROM away for a moment).
            private void WritePpi(uint register, byte value)
            {
                CmdHdDrive drive = _drive;
                drive._ppi.WritePort(PpiBase | register, value);
                if (register == PpiControlRegister && (value & PpiModeSetFlag) != 0)
                {
                    drive._ppi.WritePort(PpiBase | PpiPortCRegister, 0);
                    drive.ApplyPortCPins();
                }
            }
        }
    }
}
