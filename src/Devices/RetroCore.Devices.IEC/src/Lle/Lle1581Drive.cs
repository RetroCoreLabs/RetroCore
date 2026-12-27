//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.IEC;
using RetroCore.Chips.MOS.CIA.MOS6526;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;
using RetroCore.CPU.Base;
using RetroCore.CPU.MOS6502;
using RetroCore.Machines.Base.Scheduler;
using RetroCore.SystemBus;

namespace RetroCore.Devices.IEC.Lle
{
    /// <summary>
    /// The Commodore 1581 disk drive as its own computer running the real 32 KB drive ROM:
    /// a 6502 at 2 MHz, 8 KB of RAM, an 8520 CIA and a WD1772 floppy controller, with a
    /// <c>.d81</c> image as the 3.5 inch disk.
    /// </summary>
    /// <remarks>
    /// Sources. "ROM source" below is Commodore's own assembler source of DOS 1581
    /// (files <c>iodef.src</c>, <c>dskint.src</c>, <c>irq.src</c>, <c>sieee.src</c>,
    /// <c>msub.src</c>, <c>mrout.src</c>, <c>ram.src</c>); its first four bytes
    /// ($4D $19 $CD $01) are the first four bytes of ROM 318045-02, and the tests run that ROM.
    /// "Schematic" is schematic #252380 rev. 4 (PCB assembly #250471) in Commodore's 1581
    /// Service Manual, part number 314982-01, June 1987: sheet 1 on manual page 15, sheet 2 on
    /// page 16, sheet 3 on page 17. What neither shows is marked "our choice" or "not known".
    ///
    /// Memory map (address decoder: schematic sheet 1, U6 74LS139 with A15 on its enable and
    /// A14, A13 on its select inputs):
    ///  - $0000-$1FFF  8 KB RAM (decoder output 0). The ROM's power-on RAM test walks pages
    ///    $01-$1F (<c>dskint.src</c>, <c>ramtst</c>), the track cache is $0C00-$1FFF
    ///    (<c>equate.src</c>).
    ///  - $2000-$3FFF  nothing: decoder output 1 goes nowhere on the schematic.
    ///  - $4000-$5FFF  the 8520 CIA (decoder output 2, /6526SEL), its 16 registers repeating:
    ///    the chip's four register select pins are A0-A3 (schematic sheet 3). The ROM uses
    ///    $4000-$400F (<c>iodef.src</c>).
    ///  - $6000-$7FFF  the WD1770 or WD1772 (decoder output 3, /WDSEL), its 4 registers
    ///    repeating: the chip's two register select pins are A0 and A1 (schematic sheet 2).
    ///    The ROM uses $6000-$6003 (<c>iodef.src</c>).
    ///  - $8000-$FFFF  the ROM (its output enable is A15 together with read, sheet 1).
    ///
    /// CIA port A ($4000), from <c>iodef.src</c>, the routines named and schematic sheet 3:
    ///  - bit 0 out  SIDE SELECT: the ROM's side number (<c>msub.src</c> <c>sid_select</c>).
    ///    Side 0 holds DOS sectors 0-19 of a track, side 1 sectors 20-39 (<c>trans_ts</c>),
    ///    and the same number is written into the ID fields at format (<c>mrout.src</c>
    ///    <c>fmtrk</c>). The schematic calls the pin SIDE0 and passes it, not inverted
    ///    (U11 7407, sheet 2), to pin 32 of the disk drive connector; the ROM source's own
    ///    comments in <c>side_ctl</c> call bit 0 = 0 "side one" and bit 0 = 1 "side zero".
    ///    So the ROM's side 0 is the mechanism's side one. What pin 32 means to the
    ///    mechanism is not written on the schematic. None of this makes a difference to a
    ///    <c>.d81</c>, whose bytes are in DOS order: see <see cref="D81PhysicalDisk"/>.
    ///  - bit 1 in   /READY from the mechanism (connector pin 34, pulled up): 0 = ready
    ///    (<c>tstfoready</c>).
    ///  - bit 2 out  /MOTOR: 0 = motor on (<c>moton</c>, <c>motoff</c>).
    ///  - bits 3-4 in  device number switches SW1: 0-3 for device 8-11 (<c>dskint.src</c>
    ///    <c>restore</c>).
    ///  - bit 5 out  power LED, bit 6 out activity LED: 1 = lit (<c>end_ctl</c>, <c>pe30</c>).
    ///  - bit 7 in   /DISK CHANGE from the mechanism (connector pin 2, pulled up): 0 = the
    ///    disk was changed or none is in (<c>end_ctl</c>, <c>wait_mtr</c>).
    /// CIA port B ($4001), bit names from <c>iodef.src</c>, gates from schematic sheet 3:
    ///  - bit 0 in DATA, bit 2 in CLOCK, bit 7 in ATN: 1 = the bus line is pulled low (each
    ///    comes through a 74LS14 inverter, U9).
    ///  - bit 1 out DATA, bit 3 out CLOCK: 1 = the drive pulls the line low (7406 inverters,
    ///    U12; <c>sieee.src</c> <c>datlow</c>, <c>clklo</c>).
    ///  - bit 4 out ATNA. The board pulls DATA low by itself while ATN is pulled low and ATNA
    ///    is 1: a 74LS00 gate (U7, pins 9 and 10) takes ATNA and the inverted ATN line, and
    ///    its output drives DATA through a 7407 (U11). The ROM idles with ATNA = 1
    ///    (<c>idle.src</c>), so a drive that is busy still answers ATN at once; its ATN code
    ///    then holds DATA with bit 1 and writes ATNA = 0 "to release data line"
    ///    (<c>sieee.src</c>), and sets ATNA = 1 again when ATN is gone. With ATNA = 0 the
    ///    board never pulls DATA by itself, whatever ATN does; the GEOS drive code relies on
    ///    that (<c>drv/drv1581.s</c>, <c>E0402</c>: it writes 0 to port B with ATN released
    ///    and then reads DATA as an input for its two-line transfer). So this is not the
    ///    1571 board's gate (DATA pulled when ATN and ATNA differ).
    ///  - bit 5 out fast serial direction: 1 = the drive sends (<c>spout</c>).
    ///  - bit 6 in  write protect: 0 = protected (<c>mrout.src</c> <c>detwp_ctl</c>).
    /// CIA /FLAG = ATN: the pin gets the ATN line inverted twice (U9, then U7 pins 11-13,
    /// schematic sheet 3), so /FLAG falls when ATN is pulled low; the ROM's interrupt routine
    /// takes ICR bit 4 as "ATN came" (<c>irq.src</c>). CIA serial port = the fast serial
    /// lines: SP on DATA, CNT on SRQ. Sheet 3 has a 74LS241 (U13) between these two pins and
    /// the bus lines, with the direction bit on its enables; that part was not traced line by
    /// line, and the direction rule here is the one <see cref="Lle1571Drive"/> uses.
    /// CIA timer B is the controller's 10 ms interrupt ($4E20 counts at 2 MHz,
    /// <c>reset_ctl</c>).
    ///
    /// CIA TOD pin (schematic sheet 3, with its note 1): pulled up to +5 V through R5, and
    /// jumper J1 joins it to the 2 MHz PHI-2 clock; "J1 installed for WD1770 (U4). Removed
    /// for WD1772 (U4)." The ROM writes 0 to the TOD low byte and reads it 40 microseconds
    /// later (<c>reset_ctl</c>): a value that moved means WD1770 and the WD177x commands keep
    /// step rate code 0; a value that stayed 0 means WD1772 and the ROM adds 1 to each
    /// command (step rate code 1). This class is the board with the WD1772 and J1 removed:
    /// the TOD does not count, so the ROM uses code 1 (12 ms a step).
    ///
    /// Disk mechanism (our model, the ROM only sees the pins; the mechanism's own data sheet
    /// was not found, and neither the service manual nor the diagnostic manual 314854-04
    /// gives its timing):
    ///  - /READY: low while a disk is in, the motor is on and <see cref="SpinUpMilliseconds"/>
    ///    have passed since the motor came on. The ROM waits a fixed time after motor-on by
    ///    itself before it looks (<c>motoracc</c> = $50 ticks of the 10 ms interrupt; the
    ///    source's comment says "+700 mS"), because "ready from the drive is not reliable,
    ///    so a mandatory startup delay is needed" (<c>relnotes.src</c>); then it wants the
    ///    line low on 30 reads in a row (<c>tstfoready</c>).
    ///  - /DISK CHANGE: goes low at power-on, when a disk is put in and when it is taken out;
    ///    goes high again at the first head step with a disk in. The part "a step with a
    ///    disk in clears it" is what the ROM counts on: when it finds the line low it gives
    ///    one step in and one step out, waits 18 ms and reads the line again, and a line
    ///    still low means "no disk" (<c>msub.src</c> <c>wait_mtr</c>). When the line goes
    ///    low and how soon after the step it rises are not in any source read: our choice.
    ///  - Write protect follows the image: a read-only image file is a protected disk.
    ///  - The WD1772 is the shared <see cref="WD17XXFDC"/> in accurate timing, with Write
    ///    Track decoded as a format (<see cref="WD17XXFDC.WriteTrackDecodesFormat"/>). Sector
    ///    data comes from and goes to the image by position; where a sector is on the turn of
    ///    the disk is not modelled (a read starts one byte time after the command).
    ///
    /// Fast serial is off until a machine turns it on (<see cref="BurstWiringEnabled"/>), the
    /// same contract as <see cref="Lle1571Drive"/>: a machine that does not listen on the
    /// fast lines must not have a drive that thinks it does.
    /// </remarks>
    public sealed class Lle1581Drive : LleDriveBoard, ILleFastSerialDrive, IIecDriveStateSource
    {
        // ── Fields ──

        private readonly SystemBus.SystemBus _bus;
        private readonly CpuMOS6502 _cpu;
        private readonly MOS6526 _cia;
        private readonly WD17XXFDC _fdc;
        private readonly LleFdcMemoryWindow _fdcWindow;
        private readonly DeviceScheduler _scheduler;
        private readonly byte[] _ram;
        private readonly byte[] _rom;
        private readonly bool _hasRom;

        // The disk in the drive, or null.
        private D81PhysicalDisk? _disk;

        // Drive CPU cycles since the last reset: the board's clock for the mechanism.
        private long _cycles;

        // Motor (port A bit 2, active low) and the cycle count when it came on.
        private bool _motorOn;
        private long _motorOnAtCycle;

        // /DISK CHANGE is low (see the class remarks).
        private bool _diskChanged;

        // Where the head was at the last WD177x command, to tell a step from a command that
        // did not move the head.
        private int _lastHeadTrack;

        // Port A and port B pin levels as last written, and port B's direction register.
        private byte _portAPins;
        private byte _portBPins;
        private byte _portBDirection;

        // The CIA's /IRQ output level.
        private bool _ciaIrq;

        // Fast serial: what the CIA's SP and CNT output pins pull, and the slow lines.
        private bool _ciaSpPullsData;
        private bool _ciaCntPullsSrq;
        private IECLine _slowLines;

        // ── Constants ──

        /// <summary>Device number when none is given.</summary>
        public const int DefaultDeviceNumber = 8;

        /// <summary>
        /// Time from motor-on until the mechanism reports ready, in milliseconds. Our choice:
        /// the real figure of the 1581's mechanism is not in the DOS source, the service
        /// manual or the diagnostic manual. It has to be below the time the ROM waits before
        /// it tests the line (<c>motoracc</c>, $50 ticks of 10 ms).
        /// </summary>
        public const int SpinUpMilliseconds = 300;

        private const int MinDeviceNumber = 8;
        private const int MaxDeviceNumber = 11;

        private const int DriveRamSize = 0x2000;
        private const uint RamBase = 0x0000;
        private const uint RamEnd = 0x1FFF;
        private const uint CiaBase = 0x4000;
        private const uint CiaEnd = 0x5FFF;
        private const uint FdcBase = 0x6000;
        private const uint FdcEnd = 0x7FFF;
        private const uint RomBase = 0x8000;
        private const uint RomEnd = 0xFFFF;
        private const int RomSize = 0x8000;

        // The drive CPU clock: 2 MHz, from the drive's own 16 MHz crystal module Y1. It enters counter
        // U10 (74LS93) at input B, and PHI 0 leaves at output QD, divided by 8 (1581 service manual
        // 314982-01, June 1987, schematic 252380; QB, divided by 2, clocks the floppy controller).
        private const int DriveClockMegahertz = 2;
        private const double DriveClockHz = 2_000_000.0;
        private const long DriveCyclesPerMillisecond = 2000;

        // How long the activity light must stay out before SettleWrites() takes the drive
        // as done. Our choice: three of the ROM's 10 ms interrupts, so a light the ROM is
        // about to put on (its interrupt code copies the wanted state to the port) is seen.
        private const long LightOutMilliseconds = 30;

        private const uint CiaRegDdrB = CiaBase + 3;

        // CIA port A bits (iodef.src).
        private const byte PaSideSelect = 0x01;
        private const byte PaNotReady = 0x02;
        private const byte PaMotorOff = 0x04;
        private const int PaDeviceShift = 3;
        private const byte PaPowerLed = 0x20;
        private const byte PaActivityLed = 0x40;
        private const byte PaNoDiskChange = 0x80;

        // CIA port B bits (iodef.src).
        private const byte PbDataIn = 0x01;
        private const byte PbDataOut = 0x02;
        private const byte PbClockIn = 0x04;
        private const byte PbClockOut = 0x08;
        private const byte PbAtna = 0x10;
        private const byte PbFastOut = 0x20;
        private const byte PbNotProtected = 0x40;
        private const byte PbAtnIn = 0x80;

        // The CIA is the only chip on the board's interrupt line.
        private const int CiaIrqSource = 0;

        /// <summary>
        /// How long a Restore, Seek or Step that moves the head 0 tracks keeps BUSY set, in
        /// nanoseconds. The ROM waits for BUSY to read 1 after every command it writes
        /// (<c>msub.src</c> <c>wdbusy</c>), a few microseconds after the write. How long the
        /// real chip stays busy in that case is not in the data sheet; 1 ms is our choice.
        /// </summary>
        private const long FdcShortestBusyNs = 1_000_000;

        private const string DriveFolder = "1581";
        private const string StorageId = "lle1581";
        private const string MemoryImageName = "memory.d81";

        // Only ROM 318045-02 has been run with this class.
        private static readonly string[] s_romFileNames =
        {
            "1581-rom.318045-02.bin",
        };

        // ── Events ──

        /// <summary>Diagnostic: the drive CPU's program counter before each instruction.</summary>
        public event DriveStepObserved? OnDriveStep;

        // ── Constructors ──

        /// <summary>Builds a 1581 as device 8 with the ROM from the user's data folder.</summary>
        public Lle1581Drive()
            : this(ResolveDefaultRom(), DefaultDeviceNumber)
        {
        }

        /// <summary>Builds a 1581 at a device number.</summary>
        /// <param name="romImage">
        /// The 32 KB ROM, or <see langword="null"/> (or a wrong size) for a board without ROM:
        /// it is built, <see cref="HasRom"/> is false and its CPU runs nothing useful.
        /// </param>
        /// <param name="deviceNumber">Device 8-11 (the jumpers have two bits); other numbers are pulled into that range.</param>
        public Lle1581Drive(byte[]? romImage, int deviceNumber)
            : base(deviceNumber, MinDeviceNumber, MaxDeviceNumber)
        {
            ClockMultiplier = DriveClockMegahertz;

            _ram = new byte[DriveRamSize];
            _hasRom = romImage != null && romImage.Length == RomSize;
            _rom = new byte[RomSize];
            if (_hasRom)
            {
                Array.Copy(romImage!, _rom, RomSize);
            }

            _cia = new MOS6526("1581-CIA");
            _cia.SetAddressRange(CiaBase, CiaEnd);

            _fdc = new WD17XXFDC((ushort)FdcBase, 4, "1581-WD1772", ChipType.WD1772);
            _fdc.TimingMode = FdcTimingMode.Accurate;
            _fdc.MinType1BusyHoldNs = FdcShortestBusyNs;
            // The stepper works with no disk in; the ROM steps to clear /DISK CHANGE.
            _fdc.SetAllowEmptyDrivePresent(true);
            _fdc.WriteTrackDecodesFormat = true;
            _fdc.WireStorageCallbacks(StorageId, ReadDiskBlock, WriteDiskBlock, IsDiskMounted, DescribeDisk);
            _fdc.OnCommandTrace += OnFdcCommand;
            _fdcWindow = new LleFdcMemoryWindow(_fdc, FdcBase, FdcEnd, "1581-WD1772-window");

            _bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.MOS6502)
                .Memory()
                    .Ram(RamBase, RamEnd, _ram, "1581-RAM")
                    .Chip(_cia, "1581-CIA")
                    .Chip(_fdcWindow, "1581-WD1772")
                .Build();
            _bus.InstallOverlay(RomBase, RomEnd, _rom, readOnly: true, "1581-ROM", enabled: true);

            _cpu = new CpuMOS6502(_bus);

            // Both chips are clocked once per drive CPU cycle by the board's own scheduler
            // (house rule: a chip's Tick() is called by a DeviceScheduler only); the WD1772
            // takes its time (BUSY, the byte rate) from the nanoseconds the scheduler hands it.
            _scheduler = new DeviceScheduler(DriveClockHz);
            _scheduler.RegisterDeviceByInterval(_cia, 1, "1581-CIA");
            _scheduler.RegisterDeviceByInterval(_fdc, 1, "1581-WD1772");

            _cia.OnPortWrite += OnCiaPortWrite;
            _cia.OnPortRead += OnCiaPortRead;
            _cia.OnInterruptChanged += OnCiaIrq;
            _cia.OnSpOutput += OnCiaSpOutput;
            _cia.OnCntOutput += OnCiaCntOutput;

            Reset();
        }

        // ── Properties ──

        /// <summary>True when a 32 KB ROM image was given.</summary>
        public bool HasRom => _hasRom;

        /// <inheritdoc/>
        public override CpuMOS6502 Cpu => _cpu;

        /// <summary>The drive CPU's program counter (diagnostic).</summary>
        public ushort ProgramCounter => _cpu.Registers.State.PC;

        /// <summary>The 8520 CIA at $4000 (diagnostic and test access; a machine wires burst through it).</summary>
        public MOS6526 Cia => _cia;

        /// <summary>The WD1772 at $6000 (diagnostic and test access).</summary>
        public WD17XXFDC Fdc => _fdc;

        /// <summary>The disk in the drive, or <see langword="null"/>.</summary>
        public D81PhysicalDisk? Disk => _disk;

        /// <summary>True while the ROM has the motor on.</summary>
        public bool MotorOn => _motorOn;

        /// <summary>The side the ROM has selected, 0 or 1 (CIA port A bit 0).</summary>
        public int SelectedSide => _portAPins & PaSideSelect;

        /// <summary>True while the green activity LED is lit.</summary>
        public bool ActivityLed => (_portAPins & PaActivityLed) != 0;

        /// <summary>True while the power LED is lit (the ROM blinks it on an error).</summary>
        public bool PowerLed => (_portAPins & PaPowerLed) != 0;

        /// <inheritdoc/>
        public IecDriveState ReadDriveState()
        {
            return new IecDriveState
            {
                // The controller counts cylinders from 0, the DOS calls the same place track 1.
                Track = _disk == null ? null : _fdc.HeadTrack + 1,
                Side = _disk == null ? null : SelectedSide,
                MotorOn = _motorOn,
                LightOn = ActivityLed,
            };
        }

        /// <summary>True while the /DISK CHANGE line is low: the ROM has not yet stepped the head since the disk was changed.</summary>
        public bool DiskChangeLine => _diskChanged;

        /// <summary>True while the mechanism reports ready (disk in, motor on, spun up).</summary>
        public bool DriveReady => _disk != null && _motorOn
            && _cycles - _motorOnAtCycle >= SpinUpMilliseconds * DriveCyclesPerMillisecond;

        /// <summary>
        /// Turns the fast serial wiring on: the CIA's SP and CNT pins drive DATA and SRQ when
        /// the ROM sends, and the bus is put on them when it receives. Off by default; the
        /// machine turns it on when its own side listens on the fast lines.
        /// </summary>
        public bool BurstWiringEnabled { get; set; }

        /// <summary>
        /// With <see cref="BurstWiringEnabled"/>: whole bytes go from CIA to CIA through the
        /// machine (<see cref="MOS6526.OnSdrWrite"/> and <see cref="MOS6526.DeliverFastSerialByte"/>)
        /// in place of bit by bit over DATA and SRQ. The same switch as on
        /// <see cref="Lle1571Drive"/>, for the same machine wiring.
        /// </summary>
        public bool BurstReceiveWholeByte { get; set; }

        /// <inheritdoc/>
        public override bool IsHalted =>
            (_cpu.Registers.State.stopMode & (StopMode.STOP | StopMode.HALT | StopMode.CRASHED)) != 0;

        // ── Public methods ──

        /// <summary>The drive's name for a message to the user.</summary>
        public const string DriveDisplayName = "Commodore 1581 disk drive";

        /// <summary>The drive's folder name under <c>&lt;RetroCore root&gt;/Drives</c>.</summary>
        public const string DriveFolderName = DriveFolder;

        /// <summary>The size of a good 1581 ROM file, in bytes (32 KB).</summary>
        public const int RomImageSize = RomSize;

        /// <summary>The ROM file names the drive accepts, in the order it tries them.</summary>
        public static IReadOnlyList<string> RomFileNames => s_romFileNames;

        /// <summary>
        /// The folder the drive's ROM is looked for in:
        /// <c>&lt;RetroCore root&gt;/Drives/1581/ROMs</c> under the data folder in use.
        /// </summary>
        public static string RomFolder => LleDriveRoms.RomFolder(DriveFolder);

        /// <summary>
        /// Says in plain words that the drive's ROM is not installed: the drive, the file names
        /// wanted, the size and the folder searched. For the error a caller gives when it will
        /// not build a drive without its ROM (<c>IecDeviceFactory</c>).
        /// </summary>
        /// <returns>The text.</returns>
        public static string DescribeMissingRom()
        {
            return LleDriveRoms.DescribeMissingRom(DriveDisplayName, DriveFolder, s_romFileNames, RomSize);
        }

        /// <summary>Reads the 1581 ROM from <c>&lt;RetroCore root&gt;/Drives/1581/ROMs</c>.</summary>
        /// <returns>The 32 KB ROM, or <see langword="null"/> when it is not there.</returns>
        public static byte[]? ResolveDefaultRom()
        {
            return LleDriveRoms.Find(DriveFolder, s_romFileNames, RomSize);
        }

        /// <summary>Reads a byte of the drive's memory without side effects on RAM and ROM.</summary>
        /// <param name="address">Address, $0000-$FFFF.</param>
        /// <returns>The byte.</returns>
        public byte Peek(uint address) => _bus.ReadMemory(address & 0xFFFF);

        /// <summary>Writes a byte of the drive's memory (the ROM does not change).</summary>
        /// <param name="address">Address, $0000-$FFFF.</param>
        /// <param name="value">The byte.</param>
        public void Poke(uint address, byte value) => _bus.WriteMemory(address & 0xFFFF, value);

        /// <summary>
        /// Resets the board as power-on does: chips, CPU (it starts at the ROM's reset
        /// vector), mechanism state. The disk stays in; /DISK CHANGE goes low.
        /// </summary>
        public override void Reset()
        {
            _cia.Reset();
            _fdc.Reset();
            _scheduler.ResetScheduling();
            _cpu.Reset();
            _cpu.RaiseInterrupt(IrqType.RESET);
            _cpu.ClearInterrupt(IrqType.IRQ);
            ResetSharedState();

            _cycles = 0;
            _motorOn = false;
            _motorOnAtCycle = 0;
            _diskChanged = true;
            _lastHeadTrack = _fdc.HeadTrack;
            _ciaIrq = false;
            _ciaSpPullsData = false;
            _ciaCntPullsSrq = false;
            _slowLines = IECLine.None;
            // All CIA pins are inputs after reset and read high.
            _portAPins = 0xFF;
            _portBPins = 0xFF;
            _portBDirection = 0x00;

            ReleaseAllBusLines();
            PresentBus();
        }

        /// <summary>Puts an image file in the drive (taking out the disk that is in first).</summary>
        /// <param name="path">The <c>.d81</c> file.</param>
        /// <param name="readOnly">True to mount write protected whatever the file allows.</param>
        public void MountFile(string path, bool readOnly = false)
        {
            MountDisk(D81PhysicalDisk.OpenFile(path, readOnly));
        }

        /// <summary>Puts image bytes in the drive (taking out the disk that is in first).</summary>
        /// <param name="image">819200 bytes, or 822400 with the error map. The array is used as it is.</param>
        /// <param name="readOnly">True for a write protected disk.</param>
        public void MountBytes(byte[] image, bool readOnly = false)
        {
            MountDisk(D81PhysicalDisk.FromBytes(image, readOnly));
        }

        /// <summary>
        /// Puts a disk in the drive, or takes the disk out with <see langword="null"/>. The
        /// disk that was in is first given the time the ROM needs to write its track cache
        /// (<see cref="SettleWrites"/>). /DISK CHANGE goes low either way, which is how the ROM
        /// learns of it.
        /// </summary>
        /// <param name="disk">The disk, or <see langword="null"/> for none.</param>
        public void MountDisk(D81PhysicalDisk? disk)
        {
            if (_disk != null)
            {
                SettleWrites();
                _disk.Flush();
                _fdc.RemoveFloppy();
            }
            _disk = disk;
            _diskChanged = true;
            if (disk != null)
            {
                _fdc.InsertMountedFloppy(disk.IsReadOnly);
            }
            _fdc.SetWriteProtect(disk != null && disk.IsReadOnly);
        }

        /// <summary>Takes the disk out (see <see cref="MountDisk"/>).</summary>
        public void Eject()
        {
            MountDisk(null);
        }

        /// <summary>
        /// Lets the drive finish what it has to write: runs the drive's CPU by itself until
        /// the ROM has put the green activity light out (or has turned the motor off), at
        /// most <paramref name="maxDriveMilliseconds"/> of drive time. Call it before the
        /// drive is taken off the bus or the machine is thrown away; <see cref="MountDisk"/>
        /// and <see cref="Eject"/> call it themselves.
        /// </summary>
        /// <remarks>
        /// <para>The ROM keeps the last track it touched in RAM and writes changed data to
        /// the disk only later: 320 ms after the serial bus was last used (its track cache;
        /// DOS source <c>idle.src</c> <c>ieeedumptrk</c>, <c>dskint.src</c> sets
        /// <c>sieeeset</c> to 32 ticks of 10 ms). On a real 1581 that is why the disk must
        /// stay in while the green light is on. Every sector the ROM writes is in the image
        /// file at once (<see cref="D81PhysicalDisk.Write"/>); what could be lost is only
        /// the data still in the ROM's cache.</para>
        /// <para>The sign used is the same one the user of a real drive has. The ROM's idle
        /// loop (<c>idle.src</c>) keeps the light on while the cache holds unwritten data,
        /// while a job is in its queue or while a file is open, and the command code lights
        /// it when a command starts (<c>parsex.src</c> <c>setlds</c>). The light must be
        /// out for <see cref="LightOutMilliseconds"/> in one stretch. With a file left open
        /// the light never goes out; then the motor going off (about 10 s after the last
        /// job, <c>msub.src</c>) ends the wait, and the data of the open file that the ROM
        /// still holds in its channel buffer is not on the disk, as on the real drive.</para>
        /// <para>The host does not run meanwhile; the bus lines stay as they are.</para>
        /// </remarks>
        /// <param name="maxDriveMilliseconds">The longest drive time to run.</param>
        /// <returns>True when the light is out or the motor is off; false when the time ran out.</returns>
        public bool SettleWrites(int maxDriveMilliseconds = 20000)
        {
            long limit = _cycles + maxDriveMilliseconds * DriveCyclesPerMillisecond;
            long lightLastOn = _cycles;
            while (_cycles < limit && !IsHalted)
            {
                if (!_motorOn)
                {
                    return true;
                }
                if (ActivityLed)
                {
                    lightLastOn = _cycles;
                }
                else if (_cycles - lightLastOn >= LightOutMilliseconds * DriveCyclesPerMillisecond)
                {
                    return true;
                }
                Step();
            }
            return !_motorOn;
        }

        /// <summary>Runs one drive CPU instruction (or one interrupt entry) and clocks the chips for its cycles.</summary>
        /// <returns>The drive CPU cycles it took.</returns>
        public override int Step()
        {
            // The 6502's IRQ input works on the level; the CPU core drops its request when it
            // takes the interrupt. So the level of the CIA's /IRQ is put on again before each
            // instruction (as Lle1571Drive does for its VIA).
            if (_ciaIrq)
            {
                _cpu.RaiseInterrupt(IrqType.IRQ);
            }

            OnDriveStep?.Invoke(_cpu.Registers.State.PC);
            int cycles = _cpu.ExecuteOne();
            for (int c = 0; c < cycles; c++)
            {
                _scheduler.ProcessTick();
            }
            _cycles += cycles;
            return cycles;
        }

        // ── Protected methods ──

        /// <inheritdoc/>
        protected override void PresentBus()
        {
            bool atnAsserted = Reads(IECLine.Atn);
            if (AtnChanged(atnAsserted))
            {
                // /FLAG follows ATN: it falls when ATN is pulled low (class remarks).
                _cia.SetFlagInput(!atnAsserted);
            }
            RecomputeSlowLines();
            PresentFastInputs();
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

        // The CIA wrote a port (or its direction register): take the new pin levels.
        private void OnCiaPortWrite(PortType port, byte value)
        {
            if (port == PortType.PORT_A)
            {
                _portAPins = value;
                _fdc.SetSide(value & PaSideSelect);
                bool motorOn = (value & PaMotorOff) == 0;
                if (motorOn && !_motorOn)
                {
                    _motorOnAtCycle = _cycles;
                }
                _motorOn = motorOn;
                return;
            }

            _portBPins = value;
            _portBDirection = _cia.PeekByte(CiaRegDdrB);
            RecomputeSlowLines();
            PresentFastInputs();
        }

        // The ROM reads a port: put the input pins on it.
        private void OnCiaPortRead(PortType port, ref byte value)
        {
            if (port == PortType.PORT_A)
            {
                byte pins = (byte)(0xFF & ~(PaNotReady | PaNoDiskChange | (3 << PaDeviceShift)));
                pins |= (byte)(DeviceJumperValue << PaDeviceShift);
                if (!DriveReady)
                {
                    pins |= PaNotReady;
                }
                if (!_diskChanged)
                {
                    pins |= PaNoDiskChange;
                }
                value = pins;
                return;
            }

            byte b = (byte)(0xFF & ~(PbDataIn | PbClockIn | PbAtnIn | PbNotProtected));
            if (Reads(IECLine.Data))
            {
                b |= PbDataIn;
            }
            if (Reads(IECLine.Clk))
            {
                b |= PbClockIn;
            }
            if (Reads(IECLine.Atn))
            {
                b |= PbAtnIn;
            }
            if (_disk == null || !_disk.IsReadOnly)
            {
                b |= PbNotProtected;
            }
            value = b;
        }

        private void OnCiaIrq(bool asserted)
        {
            _ciaIrq = asserted;
            SetIrqSource(CiaIrqSource, asserted);
        }

        // True when the ROM has the fast serial drivers turned towards the bus.
        private bool FastOut => (_portBPins & _portBDirection & PbFastOut) != 0;

        // What the drive pulls on DATA and CLOCK from port B, and the ATN gate.
        private void RecomputeSlowLines()
        {
            // A pin the ROM has not made an output does not pull the bus. What the board's
            // drivers do with a pin that is still an input (between reset and the ROM's first
            // port writes) is not known; "nothing" is our choice, as in Lle1571Drive. ATNA
            // then reads as 1, which with ATN released is the idle state.
            byte driven = (byte)(_portBPins & _portBDirection);
            bool atna = (_portBPins & PbAtna) != 0;
            bool atnAsserted = Reads(IECLine.Atn);

            IECLine lines = IECLine.None;
            // The board's own answer to ATN: DATA is pulled while ATN is low and ATNA is 1
            // (class remarks). Not LleDriveBoard.AtnAckPullsData: that is the 1571's gate.
            if ((driven & PbDataOut) != 0 || (atnAsserted && atna))
            {
                lines |= IECLine.Data;
            }
            if ((driven & PbClockOut) != 0)
            {
                lines |= IECLine.Clk;
            }
            _slowLines = lines;
            CombineAndSetOutput();
        }

        // CIA SP pin in output mode: low pulls DATA (fast serial data bit).
        private void OnCiaSpOutput(bool level)
        {
            _ciaSpPullsData = !level;
            CombineAndSetOutput();
        }

        // CIA CNT pin in output mode: low pulls SRQ (fast serial clock).
        private void OnCiaCntOutput(bool level)
        {
            _ciaCntPullsSrq = !level;
            CombineAndSetOutput();
        }

        // Puts DATA and SRQ on the CIA's SP and CNT input pins. While the ROM sends, or with
        // whole-byte hand-over, the pins are held high so the bus cannot clock the shift
        // register. SP is set before CNT: the CIA takes the SP level on the rising CNT edge.
        private void PresentFastInputs()
        {
            if (!BurstWiringEnabled)
            {
                return;
            }
            if (BurstReceiveWholeByte)
            {
                _cia.SetSpInput(true);
                _cia.SetCntInput(true);
                return;
            }
            bool fastOut = FastOut;
            _cia.SetSpInput(fastOut || !Reads(IECLine.Data));
            _cia.SetCntInput(fastOut || !Reads(IECLine.Srq));
        }

        // Everything the drive pulls low: the slow lines, and DATA and SRQ from the CIA's
        // serial port while the ROM sends fast.
        private void CombineAndSetOutput()
        {
            IECLine lines = _slowLines;
            bool sending = BurstWiringEnabled && FastOut && !BurstReceiveWholeByte;
            if (sending && _ciaSpPullsData)
            {
                lines |= IECLine.Data;
            }
            if (sending && _ciaCntPullsSrq)
            {
                lines |= IECLine.Srq;
            }
            SetOutput(lines);
        }

        // A WD177x command was taken: a head step with a disk in ends /DISK CHANGE.
        private void OnFdcCommand(byte command, byte track, byte sector, byte status)
        {
            int headTrack = _fdc.HeadTrack;
            // Commands $20-$7F are Step, Step In and Step Out: always one step pulse. Restore
            // and Seek ($00-$1F) give pulses only when the head moves.
            bool stepped = (command >= 0x20 && command < 0x80) || headTrack != _lastHeadTrack;
            _lastHeadTrack = headTrack;
            if (stepped && _disk != null)
            {
                _diskChanged = false;
            }
        }

        // ── The image as the WD1772's storage ──

        private byte[] ReadDiskBlock(string controllerId, int deviceNum, long position, int count)
        {
            return _disk != null ? _disk.Read(position, count) : new byte[count];
        }

        private void WriteDiskBlock(string controllerId, int deviceNum, long position, byte[] data)
        {
            _disk?.Write(position, data);
        }

        private bool IsDiskMounted(string controllerId, int deviceNum)
        {
            return deviceNum == 0 && _disk != null;
        }

        private DeviceInfo? DescribeDisk(string controllerId, int deviceNum)
        {
            if (deviceNum != 0 || _disk == null)
            {
                return null;
            }
            // The size is the disk data only (without an error map), which is what tells the
            // WD177x code the layout: 80 cylinders, 2 sides, 10 sectors of 512 bytes.
            return new DeviceInfo
            {
                FilePath = _disk.FilePath ?? MemoryImageName,
                Size = D81PhysicalDisk.ImageBytes,
                IsReadOnly = _disk.IsReadOnly,
            };
        }
    }
}
