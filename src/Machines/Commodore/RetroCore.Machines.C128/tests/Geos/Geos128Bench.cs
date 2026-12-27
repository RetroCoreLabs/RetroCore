//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// The GEOS 128 test bench: one helper every GEOS run of the C128 uses, so that the set-up (disk
// copies, real-ROM drive, typing the start command) and the record of the run (pictures of both
// displays, where the two processors are, what the serial bus does) are written once.
// How to get and install the disks, and what the boot does step by step: ../../GEOS128.md.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

using NUnit.Framework;

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Paths;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.IEC;
using RetroCore.Chips.MOS.CIA.MOS6526;
using RetroCore.Chips.MOS.Video.VDC;
using RetroCore.Devices.CommodoreExpansion;
using RetroCore.Devices.IEC;
using RetroCore.Devices.IEC.Lle;
using RetroCore.Machines.Base;
using RetroCore.Machines.Sun4m.Tests;
using RetroCore.Testing;

namespace RetroCore.Machines.C128.Tests.Geos
{
    /// <summary>
    /// Asked after every step of <see cref="Geos128Bench.RunSteps"/>: has the run reached what the
    /// test waits for?
    /// </summary>
    /// <param name="bench">The bench that is running.</param>
    /// <returns><c>true</c> to stop the run now.</returns>
    internal delegate bool Geos128StopCheck(Geos128Bench bench);

    /// <summary>
    /// Changes the copy of the boot disk before it is put in the drive (the original in the
    /// data folder is never touched).
    /// </summary>
    /// <param name="diskCopyPath">Full path of the copy.</param>
    internal delegate void Geos128DiskChange(string diskCopyPath);

    /// <summary>
    /// The settings of one GEOS 128 run.
    /// </summary>
    internal sealed class Geos128BenchOptions
    {
        /// <summary>80 for the VDC screen, 40 for the VIC screen: the position of the 40/80 key.</summary>
        public int Columns { get; set; } = 80;

        /// <summary>
        /// SHA-1 of the KERNAL the machine is to run (the installed file with that checksum,
        /// whatever its name), or null for the installed <c>kernal.bin</c>.
        /// </summary>
        public string? KernalSha1 { get; set; }

        /// <summary>
        /// Whether the fast serial (burst) lines between the machine and the drive are wired
        /// (<see cref="C128RealRomDriveSettings.WireBurst"/>).
        /// </summary>
        public bool WireBurst { get; set; } = true;

        /// <summary>The disk image of the GEOS disk set put in device 8.</summary>
        public string DiskFile { get; set; } = Geos128Bench.SystemDisk;

        /// <summary>
        /// The kind of real-ROM drive used as device 8: <see cref="IecDeviceFactory.KindLle1571"/>
        /// or <see cref="IecDeviceFactory.KindLle1541"/>.
        /// </summary>
        public string DriveKind { get; set; } = IecDeviceFactory.KindLle1571;

        /// <summary>
        /// A disk image put in a second real-ROM drive as device 9, or <c>null</c> for no
        /// second drive. A file of the disk set is copied like the boot disk; for a 1581 a
        /// name that is not in the set makes a new image with an empty CBM DOS format.
        /// </summary>
        public string? SecondDiskFile { get; set; }

        /// <summary>
        /// The kind of the second drive: <see cref="IecDeviceFactory.KindLle1571"/> or
        /// <see cref="IecDeviceFactory.KindLle1581"/>.
        /// </summary>
        public string SecondDriveKind { get; set; } = IecDeviceFactory.KindLle1571;

        /// <summary>
        /// More machine options, each as on the command line, for example
        /// <c>--expansion=reu1750</c>, <c>--vdc-ram=64</c> or <c>--mouse=none</c>.
        /// </summary>
        public string[] MachineArgs { get; set; } = Array.Empty<string>();

        /// <summary>
        /// The name of a file in the bench's folder that keeps the memory of the REU or geoRAM
        /// (the machine's <c>expansion-file</c> option), or <see langword="null"/> for none.
        /// The bench gives the machine the file's full path, which is only known once the
        /// folder is made. Give the expansion itself in <see cref="MachineArgs"/>.
        /// </summary>
        public string? ExpansionFileName { get; set; }

        /// <summary>Whether an MPS-803 printer is attached as device 4.</summary>
        public bool Printer { get; set; }

        /// <summary>
        /// Full path of a CMD HD disk file (a copy the test owns, with the drive's system and
        /// partitions on it), or <c>null</c> for no hard disk. The drive is attached by its
        /// kind and answers with the device number stored on its disk until the test presses
        /// one of its SWAP buttons (<see cref="Geos128Bench.CmdHd"/>).
        /// </summary>
        public string? HardDiskFile { get; set; }

        /// <summary>
        /// Called with the copy of the boot disk before it is mounted, or <c>null</c>. Not
        /// called when <see cref="UseFolder"/> is set: that folder's disks are used as they are.
        /// </summary>
        public Geos128DiskChange? PrepareDisk { get; set; }

        /// <summary>
        /// The folder of disk copies an earlier bench left behind (its
        /// <see cref="Geos128Bench.TempFolder"/>, with <see cref="KeepFolder"/> set there), or
        /// <c>null</c> to make fresh copies. This is how a test starts a second machine from
        /// the disks the first one wrote to.
        /// </summary>
        public string? UseFolder { get; set; }

        /// <summary>Whether Dispose leaves the folder of disk copies in place for a later bench.</summary>
        public bool KeepFolder { get; set; }

        /// <summary>
        /// Put in front of the names of the pictures and of the sample table, so a second
        /// machine of the same test does not write over the files of the first. Empty for the
        /// first machine.
        /// </summary>
        public string FileTag { get; set; } = string.Empty;

        /// <summary>
        /// What is typed at the BASIC prompt, without the RETURN. READ128.TXT, which comes with
        /// the disks, gives <c>RUN"GEOS128"</c>.
        /// </summary>
        public string Command { get; set; } = "RUN\"GEOS128\"";

        /// <summary>Emulated time of one step, in system clock ticks (one tick is one 1 MHz cycle).</summary>
        public long StepTicks { get; set; } = 2 * Geos128Bench.TicksPerSecond;

        /// <summary>Emulated time after which <see cref="Geos128Bench.RunSteps"/> gives up, in ticks.</summary>
        public long DeadlineTicks { get; set; } = 180 * Geos128Bench.TicksPerSecond;
    }

    /// <summary>
    /// What the bench wrote down at the end of one step.
    /// </summary>
    internal sealed class Geos128Sample
    {
        /// <summary>Step number, from 1.</summary>
        public int Step;

        /// <summary>Emulated time since the reset, in ticks.</summary>
        public long Ticks;

        /// <summary>Address of the next 8502 instruction.</summary>
        public ushort HostPc;

        /// <summary>The 8502 addresses seen most often during the step (sampled, not every instruction).</summary>
        public string HostPcTop = string.Empty;

        /// <summary>MMU configuration register ($D500 / $FF00).</summary>
        public byte MmuCr;

        /// <summary>MMU mode configuration register ($D505); bit 7 is the 40/80 key.</summary>
        public byte MmuMcr;

        /// <summary>MMU RAM configuration register ($D506).</summary>
        public byte MmuRcr;

        /// <summary>VIC register $D030 bit 0: the 8502 runs at 2 MHz.</summary>
        public bool Fast;

        /// <summary>VDC registers 25, 26 and 28 as the chip reads them back.</summary>
        public byte Vdc25, Vdc26, Vdc28;

        /// <summary>The serial bus lines held low at the end of the step.</summary>
        public IECLine BusLines;

        /// <summary>Changes of the serial bus lines during the step.</summary>
        public long BusEdges;

        /// <summary>Bytes the bus sniffer could read during the step (KERNAL protocol only).</summary>
        public int BusBytes;

        /// <summary>The ATN commands the sniffer read during the step.</summary>
        public string BusCommands = string.Empty;

        /// <summary>Address of the next drive processor instruction.</summary>
        public ushort DrivePc;

        /// <summary>The drive addresses seen most often during the step (sampled).</summary>
        public string DrivePcTop = string.Empty;

        /// <summary>Track under the drive's head.</summary>
        public int DriveTrack;

        /// <summary>Whether the drive motor runs.</summary>
        public bool DriveMotor;

        /// <summary>Times the drive switched its head to writing during the step (VIA2 CB2 going low).</summary>
        public int DriveWriteSwitches;

        /// <summary>A checksum of the 40-column picture's pixels; two equal values mean the same picture.</summary>
        public uint VicChecksum;

        /// <summary>A checksum of the 80-column picture's pixels.</summary>
        public uint VdcChecksum;

        /// <summary>
        /// Whether the test's own check of the picture passed on this sample ("yes" / "no"),
        /// or empty when the test made no check. Filled in by the test, shown in the table.
        /// </summary>
        public string PictureCheck = string.Empty;

        /// <summary>Picture of the 40-column (VIC) display, full path, or <c>null</c>.</summary>
        public string? VicPicture;

        /// <summary>Picture of the 80-column (VDC) display, full path, or <c>null</c>.</summary>
        public string? VdcPicture;
    }

    /// <summary>
    /// Boots GEOS 128 on a C128 with a real-ROM disk drive and writes down what happens.
    /// </summary>
    /// <remarks>
    /// <para>The disks are read from <c>Machines/C128/Disks/GEOS128</c> in the user's data folder
    /// and copied to a temporary folder first; the originals are never mounted.</para>
    /// <para>The drive is the real-ROM 1571 (<see cref="IecDeviceFactory.KindLle1571"/>) as device
    /// 8, attached with the 8502 starting first and the KERNAL trap off, so every byte goes over
    /// the serial bus to the drive's own ROM, as GEOS's own disk code needs.</para>
    /// <para>Dispose the bench to delete the temporary folder.</para>
    /// </remarks>
    internal sealed partial class Geos128Bench : IDisposable
    {
        // ── Constants ──

        /// <summary>
        /// System clock ticks per second of emulated time. One scheduler tick is one cycle of the
        /// 1 MHz clock the VIC, CIAs and the serial bus run on; the PAL C128 has 985,248 of them a
        /// second (17.734472 MHz crystal / 18). The 8502 at 2 MHz makes two cycles per tick.
        /// </summary>
        public const long TicksPerSecond = 985248;

        /// <summary>The folder of the GEOS 128 disk set under <c>Machines/C128/Disks</c>.</summary>
        public const string DiskFolder = "GEOS128";

        /// <summary>The boot disk of the set.</summary>
        public const string SystemDisk = "GEOS128.D64";

        // The four disk images of the set; all are copied so a later test can swap disks.
        /// <summary>The applications disk of the set (geoWrite 128, geoPaint, desk accessories, fonts).</summary>
        public const string ApplicationsDisk = "APPS128.D64";

        private static readonly string[] s_diskFiles = { SystemDisk, ApplicationsDisk, "WRUTI128.D64", "SPELL128.D64" };

        // 8502 instructions run between two looks at the clock and the processor addresses.
        private const int InstructionsPerSlice = 2000;

        // How many of the most seen addresses of a step are written down.
        private const int TopAddresses = 4;

        // How many bytes of one message to the drive are kept for the command log; "M-W",
        // address, count and the first bytes are enough to tell what it is.
        private const int MessageBytesKept = 40;

        // One PAL frame in ticks (312 lines of 63 cycles), the unit of the key press times.
        private const int FrameTicks = 312 * 63;

        // ── Fields ──

        private readonly Geos128BenchOptions _options;
        private readonly string _tempFolder;
        private readonly string _pictureFolder;
        private readonly C128Machine _machine;
        private readonly LleGcrDriveBoard _drive;
        private readonly IecBusSniffer _sniffer = new IecBusSniffer();
        private readonly List<Geos128Sample> _samples = new List<Geos128Sample>();
        private readonly Dictionary<ushort, int> _hostPcSeen = new Dictionary<ushort, int>();
        private readonly Dictionary<ushort, int> _drivePcSeen = new Dictionary<ushort, int>();
        private readonly StringBuilder _busCommands = new StringBuilder();
        private readonly List<string> _driveCommands = new List<string>();
        private readonly byte[] _message = new byte[MessageBytesKept];
        private int _messageLength;
        private bool _listening;
        private int _memoryWrites;
        private int _memoryWriteFirst;
        private int _memoryWriteLast;
        private long _memoryWriteTicks;
        private long _busEdges;
        private long _busEdgesTotal;
        private int _busBytes;
        private int _driveWriteSwitches;
        private int _driveWriteSwitchesTotal;
        private long _firstWriteTicks = -1;
        private ushort _firstWriteDrivePc;
        private bool _disposed;
        private int _listenDevice = -1;

        // ── Constructors ──

        /// <summary>
        /// Builds the machine, attaches the drive, mounts a copy of the disk and resets.
        /// Fails the test with the standard "not installed" text when a ROM or a disk is missing.
        /// </summary>
        /// <param name="options">The settings of the run.</param>
        public Geos128Bench(Geos128BenchOptions options)
        {
            _options = options;
            _columns = options.Columns;
            if (options.UseFolder != null)
            {
                _tempFolder = options.UseFolder;
                Assert.That(Directory.Exists(_tempFolder), Is.True, "the folder of disk copies of the earlier bench is gone: " + _tempFolder);
            }
            else
            {
                _tempFolder = Path.Combine(Path.GetTempPath(), "rc-geos128-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(_tempFolder);
            }
            try
            {
                if (options.UseFolder == null)
                {
                    CopyDisks(_tempFolder);
                    options.PrepareDisk?.Invoke(Path.Combine(_tempFolder, options.DiskFile));
                }
                TestRoms.Require(typeof(C128Machine));

                OsTestReport? report = OsTestReport.Current;
                _pictureFolder = report != null ? report.EnsureScreenshotFolder() : Path.Combine(_tempFolder, "pictures");
                Directory.CreateDirectory(_pictureFolder);

                // The machine's own ROM lookup, as machine.create uses it (checked above); or,
                // when the test names a KERNAL version, that KERNAL with the other installed ROMs.
                _machine = options.KernalSha1 == null ? new C128Machine() : C128TestSupport.BuildBootMachine(options.KernalSha1)!;

                // No speed limit: a test waits for emulated time, not for the wall clock, so
                // the limiter (which holds the machine to real time) only makes it longer.
                // The emulated machine does the same work either way.
                _machine.Cpu.TurboMode = true;
                report?.Note(options.KernalSha1 == null
                    ? "KERNAL: the installed kernal.bin, SHA-1 " + InstalledKernalSha1() + "."
                    : "KERNAL: asked for by checksum, SHA-1 " + options.KernalSha1 + ".");

                // 8502 first (GEOS is started from BASIC), the KERNAL talks to the drive's ROM over
                // the bus, and one reset at the end of the set-up below instead of one per change.
                _machine.RealRomDriveAttach.StartWithZ80 = false;
                _machine.RealRomDriveAttach.TurnKernalTrapOff = true;
                _machine.RealRomDriveAttach.WireBurst = options.WireBurst;
                _machine.RealRomDriveAttach.ResetMachine = false;

                IIecBusMachine iec = _machine;

                // The bench takes no drive off by hand: it relies on a new C128 having a drive
                // on device 8 and nothing on 9 to 11 (see the comment further down).
                Assert.That(iec.IecDevices.Count, Is.EqualTo(1), "a new C128 has one device on the serial bus");
                Assert.That(iec.IecDevices[0].DeviceNumber, Is.EqualTo(8), "the one drive of a new C128 is device 8");
                C128TestSupport.RequireDriveRom(options.DriveKind == IecDeviceFactory.KindLle1541 ? "1541" : "1571");
                Assert.That(iec.AttachIecDevice(8, options.DriveKind), Is.True, "the real-ROM drive " + options.DriveKind + " attaches as device 8");
                _drive = RequireDrive(0);

                IStorageMountable mount = _machine;
                string disk = Path.Combine(_tempFolder, options.DiskFile);
                Assert.That(mount.MountFile("drive", 0, disk, readOnly: false), Is.True, "the copy of " + options.DiskFile + " mounts in device 8");

                if (options.SecondDiskFile != null)
                {
                    bool second1581 = options.SecondDriveKind == IecDeviceFactory.KindLle1581;
                    C128TestSupport.RequireDriveRom(second1581 ? "1581" : "1571");
                    string second = Path.Combine(_tempFolder, options.SecondDiskFile);
                    if (second1581 && !File.Exists(second))
                    {
                        // An empty disk with the 1581's own format; GEOS has to make it a GEOS
                        // disk itself.
                        File.WriteAllBytes(second, D81PhysicalDisk.NewFormattedImage("SECOND", "RC"));
                    }

                    // The burst lines go to the drive attached last (C128Machine.WireLleBurst),
                    // so the second drive is attached with the switch off: device 8 keeps them
                    // and the KERNAL loads the boot file as fast as with one drive.
                    _machine.RealRomDriveAttach.WireBurst = false;
                    Assert.That(iec.AttachIecDevice(9, options.SecondDriveKind), Is.True, "the real-ROM drive " + options.SecondDriveKind + " attaches as device 9");
                    _secondDrive = _machine.RealRomDrive(1);
                    Assert.That(_secondDrive, Is.Not.Null, "no real-ROM drive at device 9 after the attach");
                    Assert.That(mount.MountFile("drive", 1, second, readOnly: false), Is.True, "the copy of " + options.SecondDiskFile + " mounts in device 9");
                }

                // A new C128 has one drive, on device 8; 9 to 11 hold nothing unless the test
                // names a second drive above. That matters to GEOS: with a RAM expansion its
                // deskTop opens device 10 when it starts and takes only "device not present" as
                // "no drive" (deskTop code at $277F to $278F: ramExpSize, SetDevice 10,
                // OpenDisk, CPX #$0D). A plain drive without a processor answering there got
                // GEOS's drive code (27 M-W, M-E $03E2) and never ran it, so GEOS waited for
                // ever at EntTur2 (drv/drv1571.s of the GEOS source, 8502 at $969F; measured
                // 2026-12-26 when a machine still started with a drive on every number).
                if (options.Printer)
                {
                    Assert.That(iec.AttachIecDevice(4, IecDeviceFactory.KindPrinterMps803), Is.True, "the MPS-803 attaches as device 4");
                }
                if (options.HardDiskFile != null)
                {
                    IecDeviceOptions hdOptions = new IecDeviceOptions();
                    hdOptions.RomBytes = C128CmdHdBench.RequireHdRom();
                    hdOptions.HardDiskPath = options.HardDiskFile;
                    Assert.That(_machine.AttachIecDevice(CmdHdDrive.DefaultDeviceNumber, IecDeviceFactory.KindCmdHd, hdOptions), Is.True, "the CMD HD attaches by its kind");
                    Assert.That(_machine.CmdHardDrive, Is.Not.Null, "the machine hands out no CMD HD after the attach");
                }

                int fileArgs = options.ExpansionFileName != null ? 1 : 0;
                string[] args = new string[options.MachineArgs.Length + 1 + fileArgs];
                args[0] = "--column=" + options.Columns.ToString(CultureInfo.InvariantCulture);
                Array.Copy(options.MachineArgs, 0, args, 1, options.MachineArgs.Length);
                if (options.ExpansionFileName != null)
                {
                    args[args.Length - 1] = "--" + CommodoreExpansionMemoryFile.OptionName + "=" + Path.Combine(_tempFolder, options.ExpansionFileName);
                }
                _machine.ConfigureFromArgs(args);
                _machine.Reset();

                // No real-time brake: the run is measured in emulated time, so it may go as fast as
                // the host can (both processors; CpuBase.DelayClockSpeedTicks does nothing then).
                _machine.ApplyRunSpeed(1.0, fullSpeed: true);

                _machine.IecBus.OnBusActivity += OnBusEdge;
                _machine.IecBus.AttachMonitor(_sniffer);
                _sniffer.OnCommand += OnBusCommand;
                _sniffer.OnData += OnBusData;
                _drive.Via2.OnCb2Output += OnDriveReadWriteLine;

                if (report != null)
                {
                    report.Option("Columns", options.Columns.ToString(CultureInfo.InvariantCulture));
                    // Only a 1571 has burst lines; the machine wires them for no other drive
                    // (C128Machine.AttachLleSpecial).
                    bool burst = options.WireBurst && _drive is Lle1571Drive;
                    report.Option("Drive, device 8", options.DriveKind + ", burst lines " + (burst ? "wired" : "not wired"));
                    if (options.SecondDiskFile != null)
                    {
                        report.Option("Drive, device 9", options.SecondDriveKind + " with " + options.SecondDiskFile);
                    }
                    if (options.Printer)
                    {
                        report.Option("Printer, device 4", IecDeviceFactory.KindPrinterMps803);
                    }
                    if (options.HardDiskFile != null)
                    {
                        report.Option("CMD HD", "boot ROM from the data folder, a disk file with the system and partitions the test made");
                    }
                    if (options.MachineArgs.Length > 0)
                    {
                        report.Option("Machine options", string.Join(" ", options.MachineArgs));
                    }
                    if (options.UseFolder != null)
                    {
                        report.Option("Disks", "the copies an earlier machine of this test wrote to, not fresh ones");
                    }
                    report.Option("Start", "8502 first, KERNAL trap off");
                    report.Option("Typed", options.Command);
                    report.Media("boot disk (a copy is mounted)", Path.Combine(DiskSetFolder(), options.DiskFile));
                }
            }
            catch
            {
                // A missing disk or ROM, or a drive that does not attach, fails the test from
                // inside this constructor, so Dispose never runs: take the temporary folder
                // away here (not one that an earlier bench handed over; its test owns it).
                if (options.UseFolder == null)
                {
                    DeleteTempFolder();
                }
                throw;
            }
        }

        // ── Properties ──

        /// <summary>Gets the machine.</summary>
        public C128Machine Machine => _machine;

        /// <summary>Gets the real-ROM drive at device 8.</summary>
        public LleGcrDriveBoard Drive => _drive;

        /// <summary>Gets the temporary folder holding the disk copies.</summary>
        public string TempFolder => _tempFolder;

        /// <summary>Gets the folder the pictures are written to.</summary>
        public string PictureFolder => _pictureFolder;

        /// <summary>Gets every sample taken so far, in order.</summary>
        public IReadOnlyList<Geos128Sample> Samples => _samples;

        /// <summary>
        /// Gets the messages the machine sent to the drive with the KERNAL's serial routines
        /// (LISTEN ... UNLISTEN), in order, each with its time: the DOS commands such as
        /// <c>M-W</c>, <c>M-E</c> and <c>M-R</c>. A run of <c>M-W</c> is one line.
        /// GEOS's own fast protocol is not in here: it does not use LISTEN.
        /// </summary>
        public IReadOnlyList<string> DriveCommands => _driveCommands;

        /// <summary>Gets the emulated time since the reset, in ticks.</summary>
        public long Ticks => _machine.DeviceScheduler!.CurrentTick;

        /// <summary>Gets how often the drive has switched its head to writing since the reset.</summary>
        public int DriveWriteSwitches => _driveWriteSwitchesTotal;

        /// <summary>Gets the emulated time of the first switch to writing, or -1 when there was none.</summary>
        public long FirstWriteTicks => _firstWriteTicks;

        /// <summary>Gets the drive processor address at the first switch to writing.</summary>
        public ushort FirstWriteDrivePc => _firstWriteDrivePc;

        // ── Public methods ──

        /// <summary>
        /// Gives the folder the GEOS 128 disk set is read from: <c>Machines/C128/Disks/GEOS128</c>
        /// in the data folder in use (<see cref="RetroCorePaths.GetRoot"/>, the same folder the
        /// ROMs are read from). The folder need not be there: the bench's "not installed" text
        /// names it.
        /// </summary>
        /// <returns>The full path.</returns>
        public static string DiskSetFolder()
        {
            return Path.Combine(
                RetroCorePaths.GetRoot(),
                RetroCorePaths.MachinesSubfolder,
                RetroCorePaths.GetMachineFolderName(typeof(C128Machine)),
                "Disks",
                DiskFolder);
        }

        /// <summary>
        /// Runs the machine for a length of emulated time.
        /// </summary>
        /// <param name="ticks">How long, in ticks.</param>
        public void RunTicks(long ticks)
        {
            long target = Ticks + ticks;
            while (Ticks < target)
            {
                _machine.Run(InstructionsPerSlice);
                Count(_hostPcSeen, _machine.ProgramCounter);
                Count(_drivePcSeen, _drive.ProgramCounter);
            }
        }

        /// <summary>
        /// Runs until a text shows on the screen the 40/80 key chose, or the time is up.
        /// </summary>
        /// <param name="text">The text to wait for, in upper case.</param>
        /// <param name="timeoutTicks">The longest emulated time to wait.</param>
        /// <returns><c>true</c> when the text showed.</returns>
        public bool WaitForText(string text, long timeoutTicks)
        {
            long deadline = Ticks + timeoutTicks;
            while (Ticks < deadline)
            {
                if (ScreenHas(text))
                {
                    return true;
                }
                RunTicks(FrameTicks);
            }
            return ScreenHas(text);
        }

        /// <summary>
        /// Reads the text screen the 40/80 key chose: the VIC's for 40 columns, the VDC's for 80.
        /// </summary>
        /// <returns>One string per screen row; empty when the screen is not in text mode.</returns>
        public string[] ReadTextScreen()
        {
            if (_columns == 40)
            {
                return _machine.ReadScreenText();
            }
            return ReadVdcTextScreen();
        }

        /// <summary>
        /// Types text on the keyboard, one key at a time, each held for three frames and then
        /// let go for three, which the KERNAL's key scan (once a frame) reads as one press.
        /// </summary>
        /// <param name="text">Upper case letters, digits, space, comma, double quote; '\r' is RETURN.</param>
        public void Type(string text)
        {
            IInputMachine input = _machine;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                bool shift;
                HostKey key = KeyFor(c, out shift);
                if (shift)
                {
                    input.KeyDown(HostKey.LeftShift);
                    RunTicks(FrameTicks);
                }
                input.KeyDown(key);
                RunTicks(3 * FrameTicks);
                input.KeyUp(key);
                if (shift)
                {
                    input.KeyUp(HostKey.LeftShift);
                }
                RunTicks(3 * FrameTicks);
            }
        }

        /// <summary>
        /// Holds the joystick in control port 1 (the port the GEOS joystick driver reads:
        /// it writes $FF to $DC00 and reads $DC01, see GEOS128.md) in a position for a length
        /// of emulated time, then lets it go.
        /// </summary>
        /// <param name="directions">The directions held.</param>
        /// <param name="fire">Whether the button is held.</param>
        /// <param name="ticks">How long, in ticks.</param>
        public void HoldJoystick(ControllerDirections directions, bool fire, long ticks)
        {
            ControllerPort? port = _machine.ControllerPorts.Find(CommodoreControlPorts.Port1Id);
            Assert.That(port, Is.Not.Null, "the machine has control port 1");
            port!.Set(new ControllerPortState(directions, fire ? 1 : 0, 0, 0));
            RunTicks(ticks);
            port.Release();
        }

        /// <summary>
        /// Waits for the BASIC prompt, types the start command, checks that it stands on the
        /// screen as typed, and presses RETURN. Fails the test when the prompt does not come or
        /// the typed line is not on the screen.
        /// </summary>
        public void StartGeosFromBasic()
        {
            bool ready = WaitForText("READY.", 20 * TicksPerSecond);
            Geos128Sample atPrompt = TakeSample("BASIC prompt");
            OsTestReport.Current?.Step(string.Empty, ready ? "READY. on the " + _options.Columns + "-column screen" : "no READY.", PictureOfChosenScreen(atPrompt));
            if (!ready)
            {
                Assert.Fail("The BASIC prompt READY. did not show on the " + _options.Columns + "-column screen within 20 s of emulated time. Screen:\n" + string.Join("\n", ReadTextScreen()));
            }

            Type(_options.Command);
            bool typed = ScreenHas(_options.Command);
            Geos128Sample afterTyping = TakeSample("command typed");
            OsTestReport.Current?.Step(_options.Command, typed ? "the line is on the screen" : "the line is NOT on the screen", PictureOfChosenScreen(afterTyping));
            if (!typed)
            {
                Assert.Fail("Typed " + _options.Command + " but the screen does not show it. Screen:\n" + string.Join("\n", ReadTextScreen()));
            }
            Type("\r");
        }

        /// <summary>
        /// Runs in steps of emulated time until the check says stop or the deadline is reached,
        /// taking a sample (with a picture of both displays) after every step.
        /// </summary>
        /// <param name="stop">Asked after every step; <c>null</c> runs to the deadline.</param>
        /// <returns><c>true</c> when the check stopped the run; <c>false</c> at the deadline.</returns>
        public bool RunSteps(Geos128StopCheck? stop)
        {
            long deadline = Ticks + _options.DeadlineTicks;
            while (Ticks < deadline)
            {
                RunTicks(_options.StepTicks);
                Geos128Sample sample = TakeSample("step");
                TestContext.Progress.WriteLine(Describe(sample));
                if (stop != null && stop(this))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Tells whether the machine has come to rest: over the last steps both pictures stayed
        /// the same and no serial bus line changed. True both for a deskTop waiting for the user
        /// and for a boot that has stopped; the caller tells the two apart by the picture.
        /// </summary>
        /// <param name="steps">How many steps in a row must be alike.</param>
        /// <returns><c>true</c> when the last <paramref name="steps"/> samples show no change.</returns>
        public bool AtRest(int steps)
        {
            if (_samples.Count < steps + 1)
            {
                return false;
            }
            Geos128Sample before = _samples[_samples.Count - steps - 1];
            for (int i = _samples.Count - steps; i < _samples.Count; i++)
            {
                Geos128Sample s = _samples[i];
                if (s.BusEdges != 0 || s.VicChecksum != before.VicChecksum || s.VdcChecksum != before.VdcChecksum)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Writes down where the machine is now and saves a picture of both displays.
        /// </summary>
        /// <param name="what">A word for the picture file names.</param>
        /// <returns>The sample, also added to <see cref="Samples"/>.</returns>
        public Geos128Sample TakeSample(string what)
        {
            Geos128Sample s = new Geos128Sample();
            s.Step = _samples.Count + 1;
            s.Ticks = Ticks;
            s.HostPc = _machine.ProgramCounter;
            s.HostPcTop = Top(_hostPcSeen);
            s.MmuCr = _machine.Mmu.ConfigurationRegister();
            s.MmuMcr = _machine.Mmu.ModeConfigurationRegister();
            s.MmuRcr = _machine.Mmu.RAMConfigurationRegister();
            s.Fast = _machine.Fast;
            s.Vdc25 = VdcRegisterValue(25);
            s.Vdc26 = VdcRegisterValue(26);
            s.Vdc28 = VdcRegisterValue(28);
            s.BusLines = _machine.IecBus.BusState;
            s.BusEdges = _busEdges;
            s.BusBytes = _busBytes;
            s.BusCommands = _busCommands.ToString();
            s.DrivePc = _drive.ProgramCounter;
            s.DrivePcTop = Top(_drivePcSeen);
            s.DriveTrack = _drive.CurrentTrack;
            s.DriveMotor = _drive.MotorOn;
            s.DriveWriteSwitches = _driveWriteSwitches;

            string stem = _options.FileTag + s.Step.ToString("D3", CultureInfo.InvariantCulture) + "-" + OsTestReport.SafeFileName(what);
            s.VicPicture = SavePicture(VicDisplay(), stem + "-vic40.png", out s.VicChecksum);
            _machine.Vdc.RenderFrame();
            s.VdcPicture = SavePicture(_machine.Vdc, stem + "-vdc80.png", out s.VdcChecksum);

            _busEdges = 0;
            _busBytes = 0;
            _busCommands.Clear();
            _driveWriteSwitches = 0;
            _hostPcSeen.Clear();
            _drivePcSeen.Clear();
            _samples.Add(s);
            return s;
        }

        /// <summary>
        /// Gives a copy of the picture on the 40-column (VIC) display.
        /// </summary>
        /// <param name="width">Pixels per row.</param>
        /// <param name="height">Rows.</param>
        /// <returns>The pixels, or <c>null</c> when the display has no frame.</returns>
        public uint[]? CaptureVic(out int width, out int height)
        {
            return Capture(VicDisplay(), out width, out height);
        }

        /// <summary>
        /// Draws and gives a copy of the picture on the 80-column (VDC) display.
        /// </summary>
        /// <param name="width">Pixels per row.</param>
        /// <param name="height">Rows.</param>
        /// <returns>The pixels, or <c>null</c> when the display has no frame.</returns>
        public uint[]? CaptureVdc(out int width, out int height)
        {
            _machine.Vdc.RenderFrame();
            return Capture(_machine.Vdc, out width, out height);
        }

        /// <summary>
        /// Reads one VDC register as the chip gives it back, without touching the register number
        /// the running program has selected.
        /// </summary>
        /// <param name="register">Register number, 0 to 36.</param>
        /// <returns>The value.</returns>
        public byte VdcRegisterValue(int register)
        {
            return _machine.Vdc.PeekRegister(register);
        }

        /// <summary>
        /// Puts every sample into the test report as a table, and the same table as a file next
        /// to the report. Call once at the end of the run, pass or fail.
        /// </summary>
        /// <summary>The CMD HD of the machine (its front panel buttons), or null without one.</summary>
        public CmdHdDrive? CmdHd => _machine.CmdHardDrive;

        private static string InstalledKernalSha1()
        {
            string folder = TestRoms.MachineRomFolder(typeof(C128Machine), "kernal.bin");
            byte[] kernal = File.ReadAllBytes(Path.Combine(folder, "kernal.bin"));
            return Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(kernal)).ToLowerInvariant();
        }

        public void WriteSamplesToReport()
        {
            StringBuilder table = new StringBuilder(8192);
            table.Append("| Step | Time s | 8502 PC | 8502 most seen | CR | $D505 | $D506 | 2 MHz | VDC 25/26/28 | Bus lines low | Bus edges | Bus bytes | ATN commands | Drive PC | Drive most seen | Track | Motor | Write switches | Picture check | VIC picture | VDC picture |\n");
            table.Append("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|\n");
            for (int i = 0; i < _samples.Count; i++)
            {
                Geos128Sample s = _samples[i];
                table.Append("| ").Append(s.Step)
                    .Append(" | ").Append(Seconds(s.Ticks))
                    .Append(" | $").Append(s.HostPc.ToString("X4", CultureInfo.InvariantCulture))
                    .Append(" | ").Append(s.HostPcTop)
                    .Append(" | $").Append(s.MmuCr.ToString("X2", CultureInfo.InvariantCulture))
                    .Append(" | $").Append(s.MmuMcr.ToString("X2", CultureInfo.InvariantCulture))
                    .Append(" | $").Append(s.MmuRcr.ToString("X2", CultureInfo.InvariantCulture))
                    .Append(" | ").Append(s.Fast ? "yes" : "no")
                    .Append(" | $").Append(s.Vdc25.ToString("X2", CultureInfo.InvariantCulture))
                    .Append(" $").Append(s.Vdc26.ToString("X2", CultureInfo.InvariantCulture))
                    .Append(" $").Append(s.Vdc28.ToString("X2", CultureInfo.InvariantCulture))
                    .Append(" | ").Append(s.BusLines)
                    .Append(" | ").Append(s.BusEdges)
                    .Append(" | ").Append(s.BusBytes)
                    .Append(" | ").Append(s.BusCommands)
                    .Append(" | $").Append(s.DrivePc.ToString("X4", CultureInfo.InvariantCulture))
                    .Append(" | ").Append(s.DrivePcTop)
                    .Append(" | ").Append(s.DriveTrack)
                    .Append(" | ").Append(s.DriveMotor ? "on" : "off")
                    .Append(" | ").Append(s.DriveWriteSwitches)
                    .Append(" | ").Append(s.PictureCheck)
                    .Append(" | ").Append(s.VicPicture == null ? "none" : Path.GetFileName(s.VicPicture))
                    .Append(" | ").Append(s.VdcPicture == null ? "none" : Path.GetFileName(s.VdcPicture))
                    .Append(" |\n");
            }

            OsTestReport? report = OsTestReport.Current;
            if (report == null)
            {
                TestContext.Out.WriteLine(table.ToString());
                return;
            }
            Directory.CreateDirectory(report.FilesFolder);
            string file = Path.Combine(report.FilesFolder, _options.FileTag + "samples.md");
            File.WriteAllText(file, "# Samples of the GEOS 128 run\n\nPictures are in `" + _pictureFolder + "`.\n\n" + table);
            report.Log(file, "every sample of the run as a table: processor addresses, MMU, VDC, serial bus, drive");
            FlushMemoryWrites();
            StringBuilder commands = new StringBuilder();
            for (int i = 0; i < _driveCommands.Count; i++)
            {
                commands.Append(_driveCommands[i]).Append('\n');
            }
            report.ScreenText("Messages sent to the drive with the KERNAL's serial routines (time in s, then the message)", commands.Length == 0 ? "(none)" : commands.ToString());
            if (_firstWriteTicks >= 0)
            {
                report.Note("The drive first switched its head to writing at " + Seconds(_firstWriteTicks) + " s, drive PC $"
                    + _firstWriteDrivePc.ToString("X4", CultureInfo.InvariantCulture) + "; " + _driveWriteSwitchesTotal + " switches in all.");
            }
            else
            {
                report.Note("The drive never switched its head to writing.");
            }
            if (_samples.Count > 0)
            {
                Geos128Sample last = _samples[_samples.Count - 1];
                report.Note("Last sample: " + Describe(last));
                if (last.VicPicture != null)
                {
                    report.Picture(last.VicPicture, "40-column (VIC) display at the end");
                }
                if (last.VdcPicture != null)
                {
                    report.Picture(last.VdcPicture, "80-column (VDC) display at the end");
                }
            }
        }

        /// <summary>
        /// Gives one sample as a line of text.
        /// </summary>
        /// <param name="s">The sample.</param>
        /// <returns>The line.</returns>
        public static string Describe(Geos128Sample s)
        {
            return "step " + s.Step.ToString(CultureInfo.InvariantCulture)
                + " t=" + Seconds(s.Ticks) + "s"
                + " 8502 PC=$" + s.HostPc.ToString("X4", CultureInfo.InvariantCulture) + " (" + s.HostPcTop + ")"
                + " CR=$" + s.MmuCr.ToString("X2", CultureInfo.InvariantCulture)
                + " D505=$" + s.MmuMcr.ToString("X2", CultureInfo.InvariantCulture)
                + " D506=$" + s.MmuRcr.ToString("X2", CultureInfo.InvariantCulture)
                + (s.Fast ? " 2MHz" : " 1MHz")
                + " VDC25/26/28=$" + s.Vdc25.ToString("X2", CultureInfo.InvariantCulture)
                + "/$" + s.Vdc26.ToString("X2", CultureInfo.InvariantCulture)
                + "/$" + s.Vdc28.ToString("X2", CultureInfo.InvariantCulture)
                + " bus low=" + s.BusLines + " edges=" + s.BusEdges.ToString(CultureInfo.InvariantCulture)
                + " bytes=" + s.BusBytes.ToString(CultureInfo.InvariantCulture)
                + (s.BusCommands.Length > 0 ? " atn=[" + s.BusCommands + "]" : string.Empty)
                + " drive PC=$" + s.DrivePc.ToString("X4", CultureInfo.InvariantCulture) + " (" + s.DrivePcTop + ")"
                + " track=" + s.DriveTrack.ToString(CultureInfo.InvariantCulture)
                + " motor=" + (s.DriveMotor ? "on" : "off")
                + " writes=" + s.DriveWriteSwitches.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Takes the hooks off the machine and deletes the temporary folder with the disk copies.
        /// </summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            _machine.IecBus.OnBusActivity -= OnBusEdge;
            _machine.IecBus.AttachMonitor(null);
            _drive.Via2.OnCb2Output -= OnDriveReadWriteLine;

            // Lets a real-ROM 1581 write what its ROM still holds (C128Machine.Dispose).
            _machine.Dispose();
            if (!_options.KeepFolder)
            {
                DeleteTempFolder();
            }
        }

        // ── Private methods ──

        // Deletes the temporary folder with the disk copies (and the pictures of a run that
        // has no report). A folder that cannot be deleted is left: it is in the temp folder.
        private void DeleteTempFolder()
        {
            try
            {
                Directory.Delete(_tempFolder, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        // Copies the disk set from the user's data folder into the temporary folder, and fails
        // the test with the standard text when the boot disk is not installed.
        private static void CopyDisks(string tempFolder)
        {
            string source = DiskSetFolder();
            for (int i = 0; i < s_diskFiles.Length; i++)
            {
                string from = Path.Combine(source, s_diskFiles[i]);
                if (!File.Exists(from))
                {
                    Assert.Fail("Disk not installed. Machine: Commodore 128. File " + s_diskFiles[i] + " not found in: " + source
                        + ". " + TestRoms.ClosingSentence + " Where to get it: GEOS128.md in the C128 package.");
                }
                File.Copy(from, Path.Combine(tempFolder, s_diskFiles[i]), overwrite: true);
            }
        }

        // The real-ROM drive the machine holds at a unit. (That its ROM is installed was checked
        // before the attach, C128TestSupport.RequireDriveRom.)
        private LleGcrDriveBoard RequireDrive(int unit)
        {
            LleGcrDriveBoard? drive = _machine.RealRomDrive(unit) as LleGcrDriveBoard;
            Assert.That(drive, Is.Not.Null, "no real-ROM 1541 or 1571 at unit " + unit.ToString(CultureInfo.InvariantCulture) + " after the attach");
            return drive!;
        }

        private IDisplayChip VicDisplay()
        {
            return ((IGraphicsMachine)_machine).Display;
        }

        private static uint[]? Capture(IDisplayChip display, out int width, out int height)
        {
            uint[]? frame = display.GetDisplayBuffer();
            width = display.Capabilities.Width;
            height = display.Capabilities.Height;
            if (frame == null || width <= 0 || height <= 0 || frame.Length < width * height)
            {
                return null;
            }
            uint[] copy = new uint[width * height];
            Array.Copy(frame, copy, copy.Length);
            return copy;
        }

        private string? SavePicture(IDisplayChip display, string fileName, out uint checksum)
        {
            int width;
            int height;
            uint[]? pixels = Capture(display, out width, out height);
            checksum = 0;
            if (pixels == null)
            {
                return null;
            }
            // FNV-1a over the pixels (offset 2166136261, prime 16777619): only used to tell
            // "same picture as the step before" from "changed".
            checksum = 2166136261;
            for (int i = 0; i < pixels.Length; i++)
            {
                checksum = (checksum ^ pixels[i]) * 16777619;
            }
            string path = Path.Combine(_pictureFolder, fileName);
            FrameProof.WritePng(path, pixels, width, height);
            return path;
        }

        private string? PictureOfChosenScreen(Geos128Sample s)
        {
            return _columns == 40 ? s.VicPicture : s.VdcPicture;
        }

        private bool ScreenHas(string text)
        {
            string[] rows = ReadTextScreen();
            for (int i = 0; i < rows.Length; i++)
            {
                if (rows[i].Contains(text, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        // Reads the VDC text screen: 25 rows of 80 screen codes from the address in registers
        // 12/13. Empty when the chip is in bitmap mode (register 25 bit 7), as GEOS sets it.
        private string[] ReadVdcTextScreen()
        {
            if ((VdcRegisterValue(25) & 0x80) != 0)
            {
                return Array.Empty<string>();
            }
            int start = (VdcRegisterValue(12) << 8) | VdcRegisterValue(13);
            ReadOnlySpan<byte> ram = _machine.Vdc.VideoRam;
            string[] rows = new string[25];
            char[] line = new char[80];
            for (int row = 0; row < 25; row++)
            {
                for (int col = 0; col < 80; col++)
                {
                    int address = _machine.Vdc.MapVideoRamAddress(start + row * 80 + col);
                    line[col] = ScreenCodeToChar(ram[address]);
                }
                rows[row] = new string(line);
            }
            return rows;
        }

        // Commodore screen codes of the upper case set: 0 is '@', 1-26 are A-Z, 32-63 are the
        // same as ASCII. Everything else (graphics, reversed) reads as '?'; a space stays a space.
        private static char ScreenCodeToChar(byte code)
        {
            code &= 0x7F;
            if (code == 0)
            {
                return '@';
            }
            if (code <= 26)
            {
                return (char)('A' + code - 1);
            }
            if (code >= 32 && code <= 63)
            {
                return (char)code;
            }
            return '?';
        }

        private static HostKey KeyFor(char c, out bool shift)
        {
            shift = false;
            if (c >= 'A' && c <= 'Z')
            {
                return (HostKey)((int)HostKey.A + (c - 'A'));
            }
            if (c >= '0' && c <= '9')
            {
                return (HostKey)((int)HostKey.D0 + (c - '0'));
            }
            switch (c)
            {
                case ' ': return HostKey.Space;
                case ',': return HostKey.OemComma;
                case '\r': return HostKey.Return;
                case '"':
                    // Shift + 2 on the C128 keyboard (C128KeyboardMatrix: the 2 key carries '"').
                    shift = true;
                    return HostKey.D2;
                default:
                    throw new ArgumentException("The bench cannot type the character '" + c + "'.");
            }
        }

        private static void Count(Dictionary<ushort, int> seen, ushort address)
        {
            int count;
            seen.TryGetValue(address, out count);
            seen[address] = count + 1;
        }

        // The addresses seen most often, as "$XXXX x count", most seen first.
        private static string Top(Dictionary<ushort, int> seen)
        {
            StringBuilder text = new StringBuilder();
            ushort[] taken = new ushort[TopAddresses];
            for (int n = 0; n < TopAddresses; n++)
            {
                int best = 0;
                ushort bestAddress = 0;
                Dictionary<ushort, int>.Enumerator all = seen.GetEnumerator();
                while (all.MoveNext())
                {
                    bool used = false;
                    for (int k = 0; k < n; k++)
                    {
                        if (taken[k] == all.Current.Key)
                        {
                            used = true;
                        }
                    }
                    if (!used && all.Current.Value > best)
                    {
                        best = all.Current.Value;
                        bestAddress = all.Current.Key;
                    }
                }
                if (best == 0)
                {
                    break;
                }
                taken[n] = bestAddress;
                if (n > 0)
                {
                    text.Append(' ');
                }
                text.Append('$').Append(bestAddress.ToString("X4", CultureInfo.InvariantCulture)).Append('x').Append(best.ToString(CultureInfo.InvariantCulture));
            }
            return text.ToString();
        }

        private static string Seconds(long ticks)
        {
            return ((double)ticks / TicksPerSecond).ToString("F2", CultureInfo.InvariantCulture);
        }

        private void OnBusEdge(IECLine previous, IECLine current)
        {
            _busEdges++;
            _busEdgesTotal++;
        }

        private void OnBusCommand(IECCommandInfo command, byte rawByte)
        {
            // A message to a device is the data bytes between LISTEN and UNLISTEN. Messages to
            // every device number are kept, also to one that is not there: GEOS talks to
            // drive B and C by their numbers.
            if (command.Command == IECCommand.Listen)
            {
                if (command.Address != _listenDevice)
                {
                    FlushMemoryWrites();
                }
                _listening = true;
                _listenDevice = command.Address;
                _messageLength = 0;
            }
            else if (command.Command == IECCommand.Unlisten)
            {
                if (_listening && _messageLength > 0)
                {
                    NoteMessage();
                }
                _listening = false;
                _messageLength = 0;
            }

            // Kept short: a long run of commands would bury the table.
            if (_busCommands.Length < 200)
            {
                if (_busCommands.Length > 0)
                {
                    _busCommands.Append(' ');
                }
                _busCommands.Append(command.Command).Append(':').Append(command.Address.ToString(CultureInfo.InvariantCulture));
            }
        }

        private void OnBusData(byte data, IecByteDirection direction, bool eoi)
        {
            _busBytes++;
            if (_listening && direction == IecByteDirection.ControllerToDevice && _messageLength < _message.Length)
            {
                _message[_messageLength++] = data;
            }
        }

        // Writes one finished message into the command log. "M-W" (memory write: address low,
        // address high, count, bytes) comes in long runs, so a run is kept as one line.
        private void NoteMessage()
        {
            // "M-E" is 5 bytes (address low, high); "M-R" and "M-W" have a count as byte 6.
            bool memory = _messageLength >= 5 && _message[0] == (byte)'M' && _message[1] == (byte)'-';
            bool counted = _messageLength >= 6;
            if (memory && counted && _message[2] == (byte)'W')
            {
                int address = _message[3] | (_message[4] << 8);
                if (_memoryWrites == 0)
                {
                    _memoryWriteFirst = address;
                    _memoryWriteTicks = Ticks;
                }
                _memoryWrites++;
                _memoryWriteLast = address + _message[5] - 1;
                return;
            }
            FlushMemoryWrites();

            StringBuilder line = new StringBuilder();
            line.Append(Seconds(Ticks)).Append("  ");
            if (memory && _message[2] == (byte)'E')
            {
                line.Append("M-E $").Append((_message[3] | (_message[4] << 8)).ToString("X4", CultureInfo.InvariantCulture)).Append("  (run drive code at that address)");
            }
            else if (memory && counted && _message[2] == (byte)'R')
            {
                line.Append("M-R $").Append((_message[3] | (_message[4] << 8)).ToString("X4", CultureInfo.InvariantCulture))
                    .Append(", ").Append(_message[5].ToString(CultureInfo.InvariantCulture)).Append(" bytes  (read drive memory)");
            }
            else
            {
                for (int i = 0; i < _messageLength; i++)
                {
                    byte b = _message[i];
                    if (b >= 0x20 && b < 0x7F)
                    {
                        line.Append((char)b);
                    }
                    else
                    {
                        line.Append("<$").Append(b.ToString("X2", CultureInfo.InvariantCulture)).Append('>');
                    }
                }
            }
            line.Append(DeviceNote());
            _driveCommands.Add(line.ToString());
        }

        // Names the device a message went to when it is not the boot drive.
        private string DeviceNote()
        {
            return _listenDevice == _drive.DeviceNumber ? string.Empty : "  [to device " + _listenDevice.ToString(CultureInfo.InvariantCulture) + "]";
        }

        private void FlushMemoryWrites()
        {
            if (_memoryWrites == 0)
            {
                return;
            }
            _driveCommands.Add(Seconds(_memoryWriteTicks) + "  M-W x" + _memoryWrites.ToString(CultureInfo.InvariantCulture)
                + ", drive memory $" + _memoryWriteFirst.ToString("X4", CultureInfo.InvariantCulture)
                + "-$" + _memoryWriteLast.ToString("X4", CultureInfo.InvariantCulture) + "  (drive code sent)" + DeviceNote());
            _memoryWrites = 0;
        }

        // VIA2 CB2 of the drive: high = the head reads, low = the head writes (Lle1571Drive.OnVia2Cb2Output).
        private void OnDriveReadWriteLine(bool reading)
        {
            if (reading)
            {
                return;
            }
            _driveWriteSwitches++;
            _driveWriteSwitchesTotal++;
            if (_firstWriteTicks < 0)
            {
                _firstWriteTicks = Ticks;
                _firstWriteDrivePc = _drive.ProgramCounter;
            }
        }
    }
}
