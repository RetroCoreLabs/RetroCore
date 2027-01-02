//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Printing;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.IEC;
using RetroCore.Chips.Base;
using RetroCore.Chips.MOS.CIA.MOS6526;
using RetroCore.Chips.MOS.Sound.SID;
using RetroCore.Chips.MOS.Video.VICII;
using RetroCore.CPU.Base;
using RetroCore.CPU.MOS6502;
using RetroCore.Devices.CommodoreExpansion;
using RetroCore.Devices.IEC;
using RetroCore.Devices.IEC.Lle;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Scheduler;
using RetroCore.Machines.Base.Help;
using RetroCore.Machines.Base.Expansion;
using RetroCore.Machines.C64.Keyboard;
using RetroCore.SystemBus;

namespace RetroCore.Machines.C64
{
    /// <summary>
    /// Emulates the Commodore 64 (Commodore, 1982).
    /// </summary>
    /// <remarks>
    /// Where to read what:
    ///
    /// - <see cref="C64Board"/>: the chips and how they are connected. Start there.
    /// - <see cref="C64MemoryMap"/>: what the processor and the VIC-II see at each address.
    /// - <see cref="C64IoBlock"/>: the I/O chips at $D000-$DFFF.
    /// - <see cref="C64Cartridge"/> and <see cref="C64ExpansionPort"/>: what can be plugged in.
    /// - <see cref="C64KernalTraps"/> and <see cref="C64ProgramLoader"/>: the fast ways to load a file.
    /// - <see cref="C64Roms"/>: finding the ROMs.
    ///
    /// This class is the machine as the host sees it: running, reset, settings, screen, keyboard, sound,
    /// disk drives and printers.
    /// </remarks>
    [MachineHelp("C64", "Commodore")]
    [Machine(
        CpuClockHz = 985_248,
        FolderName = "C64",
        WindowTitle = "Commodore 64",
        Id = "c64",
        DisplayName = "Commodore 64",
        Description = "Commodore 64 — MOS 6510 @ 0.985 MHz (PAL), VIC-II video, SID audio, dual CIA (Commodore, 1982). Needs genuine BASIC/KERNAL/CHARGEN ROMs in the machine ROMs folder to boot.",
        Family = "6502",
        Vendor = "Commodore",
        Tags = new[] { "micro", "6502", "6510", "c64", "commodore", "home-computer", "1982" },
        ScreenWidth = 392, ScreenHeight = 272,
        XFactor = 2, YFactor = 2,
        // Commodore 1351 mouse in a control port (see the mouse option).
        Mouse = MouseType.Commodore1351)]
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "BASIC / KERNAL / CHARGEN ROM images")]
    [MediaDirectory(MachineMediaType.Disks, "Disks", "Disk images (.d64, .d71, .d81, .g64) and CMD HD hard disk files (.dhd)")]
    [MediaDirectory(MachineMediaType.Programs, "Programs", "Programs (.prg)")]
    [MediaDirectory(MachineMediaType.Cartridges, "Cartridges", "Cartridge images (.crt)")]
    [CartridgeSupport(SupportsHotSwap = false, RequiresReset = true, FileExtensions = ".crt")]
    // Declarative ROM slots so the host ROM Manager lists + can override the (Commodore-copyright,
    // not-shipped) BASIC / KERNAL / CHARGEN images. The parameterless ctor resolves these via
    // RomManager (override-aware), falling back to the legacy filename auto-load.
    [MachineRom("basic", Required = true,
        Description = "Commodore 64 BASIC V2 ROM (8 KB).",
        Files = new[] { "c64-basic.rom", "basic.901226-01.bin", "basic_generic.rom" }, Sizes = new[] { 0x2000 }, TestedMd5 = "57af4ae21d4b705c2991d98ed5c1f7b8")]
    [MachineRom("kernal", Required = true,
        Description = "Commodore 64 KERNAL ROM (8 KB).",
        Files = new[] { "c64-kernal.rom", "kernal.901227-03.bin", "kernal_generic.rom" }, Sizes = new[] { 0x2000 }, TestedMd5 = "39065497630802346bce17963f13c092")]
    [MachineRom("chargen", Required = true,
        Description = "Commodore 64 character generator ROM (4 KB).",
        Files = new[] { "c64-chargen.rom", "characters.901225-01.bin", "chargen_openroms.rom" }, Sizes = new[] { 0x1000 }, TestedMd5 = "12a4202f5331d45af846af6c58fba946")]
    // Free replacements written new by the MEGA65 project, one fixed version of 16 May 2026. Measured on
    // the files at these addresses, 2 January 2027.
    [MachineFreeRom("basic", "Open ROMs",
        License = "GNU LGPL version 3",
        ProjectUrl = "https://github.com/MEGA65/open-roms",
        Url = "https://raw.githubusercontent.com/MEGA65/open-roms/ad178dbe4d48cd6a317737a8e0e7e662f7e33d32/bin/basic_generic.rom",
        FileName = "basic_generic.rom",
        Size = 8192,
        Sha256 = "54a1464b4b27c9dc61bbd62a818fdd12ec99af9089111005a5add0ad0e6bd5ec")]
    [MachineFreeRom("kernal", "Open ROMs",
        License = "GNU LGPL version 3",
        ProjectUrl = "https://github.com/MEGA65/open-roms",
        Url = "https://raw.githubusercontent.com/MEGA65/open-roms/ad178dbe4d48cd6a317737a8e0e7e662f7e33d32/bin/kernal_generic.rom",
        FileName = "kernal_generic.rom",
        Size = 8192,
        Sha256 = "88e86ed3d0c710edab8f90ad146faa8de1ead11f43494b176c7b54724ca721c6")]
    [MachineFreeRom("chargen", "Open ROMs",
        License = "GNU LGPL version 3",
        ProjectUrl = "https://github.com/MEGA65/open-roms",
        Url = "https://raw.githubusercontent.com/MEGA65/open-roms/ad178dbe4d48cd6a317737a8e0e7e662f7e33d32/bin/chargen_openroms.rom",
        FileName = "chargen_openroms.rom",
        Size = 4096,
        Sha256 = "5e3451466841b93df7e01e4b635b07b8d8633351bae483b1961d96b3131186e7")]
    // The character ROM versions the machine knows, recognised by SHA-1 in any 4 KB file of the ROM
    // folder. The Commodore ones are listed on the zimmers.net C64 firmware page under the file name
    // given; the checksums were measured on those files 2026-11-17. The free replacement is the copy
    // in the repository's old ROM tree (Emulated.Machines/ROMS/C64_OpenRom/chargen_openroms.rom).
    // A version not listed here can still be used: name it c64-chargen.NAME.rom and it is offered
    // as NAME. See README.md, ROMs.
    [MachineRomVariant("chargen", "standard", Label = "Standard (901225-01)",
        Sha1 = "adc7c31e18c7c7413d54802ef2f4193da14711aa",
        Description = "The usual C64 character ROM (zimmers.net characters.901225-01.bin).")]
    [MachineRomVariant("chargen", "swedish", Label = "Swedish (325018-02)",
        Sha1 = "20df25e0ba1c88f31689c1521397c96968967fac",
        Description = "Character ROM from a Swedish C64 (zimmers.net characters.325018-02.bin).")]
    [MachineRomVariant("chargen", "swedish-c2g007", Label = "Swedish, labelled C2D007 (325018-02)",
        Sha1 = "446ae58f7110d74d434301491209299f66798d8a",
        Description = "Another Swedish C64 character ROM (zimmers.net characters.325018-02.C2G007.bin).")]
    [MachineRomVariant("chargen", "danish", Label = "Danish (901225-01-DK)",
        Sha1 = "41b2ee311b022980144cf8abbf74c00494f34265",
        Description = "Character ROM from a Danish C64 (zimmers.net characters.901225-01-DK.bin).")]
    [MachineRomVariant("chargen", "spanish", Label = "Spanish C64C (325056-03)",
        Sha1 = "4f57259fff9ef1963a4e87165a6f35ca23864c76",
        Description = "Character ROM from a Spanish C64C (zimmers.net characters.325056-03.bin).")]
    [MachineRomVariant("chargen", "japanese", Label = "Japanese (906143-02)",
        Sha1 = "0fad19dbcdb12461c99657b2979dbb5c2e47b527",
        Description = "Character ROM from a Japanese C64 (zimmers.net characters.906143-02.bin).")]
    [MachineRomVariant("chargen", "turkish", Label = "Turkish",
        Sha1 = "b6e04fc98061085f1020d505a3ce5b41ef8047cb",
        Description = "Character ROM from a Turkish C64 (zimmers.net characters.turkish.bin).")]
    [MachineRomVariant("chargen", "open-roms", Label = "Open ROMs (free replacement)",
        Sha1 = "466e399a5e994b52f6cef6019b32b9f6b504cd14",
        Description = "A free replacement character set from the MEGA65 open-roms project (github.com/MEGA65/open-roms).")]
    [MachineOption(Name = "character-rom", RomVariants = "chargen", Default = RomVariantCatalogue.DefaultChoice,
        Description = "Which character ROM the machine uses: the usual c64-chargen.rom, or another version found in the ROMs folder (recognised by its checksum, or named c64-chargen.NAME.rom). Applied at start. In an .ini script: machine.start c64 --args \"--character-rom=danish\".")]
    // The PAL C64 was sold with two versions of its video chip.
    [MachineOption(Name = VideoChipOption, Kind = MachineOptionKind.Enum, Default = FirstVideoChip, RequiresReset = false,
        Values = FirstVideoChip + "|" + LaterVideoChip,
        ValueLabels = FirstVideoChip + "=6569 (first C64)|" + LaterVideoChip + "=8565 (C64C)",
        Description = "Which PAL video chip the machine has. The 6569 is the one in the first C64. The 8565 of the C64C shows a light grey dot where a program writes a colour, and changes of the screen mode in the middle of a line a few dots later. In an .ini script: machine.start c64 --args \"--video-chip=8565\".")]
    // What is in the expansion port (CommodoreExpansionDevices has the names and makes the device).
    [MachineOption(Name = CommodoreExpansionDevices.OptionName, Kind = MachineOptionKind.Enum,
        Tab = MachineOptionTab.Cards, Default = CommodoreExpansionDevices.None,
        Values = CommodoreExpansionDevices.OptionValues,
        ValueLabels = CommodoreExpansionDevices.OptionValueLabels,
        Description = "What is plugged into the expansion port: nothing, a Commodore RAM Expansion Unit (1700, 1764, 1750) or a geoRAM. In an .ini script: machine.start c64 --args \"--expansion=reu1750\".")]
    // The Commodore 1351 mouse and the control port it is in (Commodore1351MouseOption has the texts).
    [MachineOption(Tab = MachineOptionTab.Controllers, Name = Commodore1351MouseOption.Name, Default = MouseDefault, RequiresReset = false,
        Values = Commodore1351MouseOption.Values, ValueLabels = Commodore1351MouseOption.Labels, ValueDescriptions = Commodore1351MouseOption.Descriptions,
        Description = Commodore1351MouseOption.Help)]
    public sealed class C64Machine : MachineBase, IGraphicsMachine, IInputMachine, IMatrixKeyboardMachine, IVirtualKeyboardMachine, IAudioMachine, IProgramLoadable, IProgramStartAddress, ICartridgeButtonMachine, IIecBusMachine, IIecTransportMachine, IPrinterMachine, IPrinterPortMachine, IConfigurableMachine, IScreenTextMachine, IPluggablePointerMachine, IDisposable
    {
        private const int AudioSampleRate = 44_100;

        // The disk drives are devices 8-11 on the serial bus. Unit 0 is device 8.
        private const int FirstDriveDevice = 8;
        private const int DriveCount = 4;

        // A new machine has one drive, on device 8; 9 to 11 are empty until the user attaches a device there,
        // as on the C128. Every drive on the bus answers ATN by pulling DATA low. A fast loader that uses ATN
        // as its clock (the demo Edge of Disgrace) then waits for ever for DATA to go high.
        private const int DrivesAtStart = 1;
        private const string DriveSlotId = "drive";

        // The mouse setting's default: no mouse. GEOS 64 reads its mouse in control port 1 (GEOS source
        // input/mse1351.s): --mouse=port1.
        private const string MouseDefault = Commodore1351MouseOption.None;

        // The video chip setting and its values.
        private const string VideoChipOption = "video-chip";
        private const string FirstVideoChip = "6569";
        private const string LaterVideoChip = "8565";

        // Command-line switches (ConfigureFromArgs).
        private const string VideoChipArg = "--" + VideoChipOption + "=";
        private const string CharacterRomArg = "--character-rom=";
        private const string ExpansionArg = "--" + CommodoreExpansionDevices.OptionName + "=";

        private readonly C64Board _board;
        private readonly C64Roms _roms;

        // The two parts of the board that Run needs in each clock.
        private readonly CpuMOS6502 _cpu;
        private readonly SpeedLimiter _speedLimiter;
        private readonly Vic2Base _vic;

        private readonly SoundMixer _mixer;

        // The disk drives and printers on the serial bus, and which device number has which.
        private readonly IecDriveBay _bay;
        private readonly C64KernalTraps _kernalTraps;
        private readonly C64ProgramStart _programStart;

        // The drives among them that run their own ROM (1541, 1571, 1581, CMD HD).
        private readonly IecRealRomDrives _realRomDrives;

        /// <summary>
        /// Builds a PAL Commodore 64 with the ROMs from the machine's ROMs folder. The host's machine list
        /// uses this constructor. A ROM that is missing is left empty, and <c>RomReport</c> says so.
        /// </summary>
        public C64Machine()
            : this(C64Roms.FromRomFolder())
        {
        }

        /// <summary>Builds a PAL Commodore 64 with the ROMs given.</summary>
        /// <param name="basicRom">8 KB BASIC ROM, or null for an empty one.</param>
        /// <param name="kernalRom">8 KB KERNAL ROM, or null for an empty one.</param>
        /// <param name="charGenRom">4 KB character ROM, or null for an empty one.</param>
        public C64Machine(byte[]? basicRom = null, byte[]? kernalRom = null, byte[]? charGenRom = null)
            : this(new C64Roms(basicRom, kernalRom, charGenRom))
        {
        }

        private C64Machine(C64Roms roms)
            : this(new C64Board(roms), roms)
        {
        }

        private C64Machine(C64Board board, C64Roms roms)
            : base(board.Bus, board.Cpu)
        {
            _board = board;
            _roms = roms;
            _cpu = board.Cpu;
            _speedLimiter = new SpeedLimiter(_cpu);
            _vic = board.Vic;
            SetRomReport(roms.Report);

            // ── Clocks and interrupt lines, as written in C64Board ──
            ConnectBoard();
            // The 6510 reports each bus access to the scheduler, which gives every chip that clock first.
            _cpu.AttachBusClock(new CpuAccessClock(DeviceScheduler!));
            board.Keyboard.MachineTicks = () => DeviceScheduler!.CurrentTick;

            // ── Control ports ──
            // The shared controller code puts the host's joysticks and keys on them.
            board.ConnectControlPorts(
                AddControllerPort(CommodoreControlPorts.Port1, _ => board.DriveControlPorts()),
                AddControllerPort(CommodoreControlPorts.Port2, _ => board.DriveControlPorts()));
            board.Mouse.Port = Commodore1351MouseOption.PortOf(MouseDefault);

            // ── Sound ──
            _mixer = new SoundMixer(AudioSampleRate, bufferSize: 512);
            board.Sid.SetSampleRate(AudioSampleRate);
            _mixer.AddChip(board.Sid);

            // ── Disk drives and printers ──
            DebugBuses.Register("IEC", BusKind.Iec, board.SerialBus);
            // The CMD HD makes its disk through the SCSI factory, which must know the disk model first.
            RetroCore.Devices.SCSI.SCSIConfigurableHDDRegistration.Register();
            _realRomDrives = new IecRealRomDrives(IecDeviceFactory.HighestDriveAddress - FirstDriveDevice + 1, RaiseStorageChanged);
            IecDriveBay.SpecialHooks realRomHooks = new IecDriveBay.SpecialHooks
            {
                OnAttachSpecial = AttachRealRomDrive,
                OnDetachUnit = (_, unit) => _realRomDrives.Remove(unit),
                IsSpecialUnit = _realRomDrives.Holds,
                MountSpecialUnit = _realRomDrives.Mount,
                MountSpecialStream = _realRomDrives.MountBytes,
                UnmountSpecialUnit = _realRomDrives.Unmount,
            };
            _bay = new IecDriveBay(
                board.SerialBus, FirstDriveDevice, DriveCount, DriveSlotId,
                "Commodore disk drives (devices 8-11)", new[] { ".d64", ".d71", ".d81", ".g64", ".dhd" },
                () => IecDeviceFactory.Catalogue, OnIecChanged, () => PrintersChanged?.Invoke(), realRomHooks, DrivesAtStart);
            _realRomDrives.UseBay(_bay);
            Storage.RegisterSlots(_bay);
            _kernalTraps = new C64KernalTraps(board, _bay, _realRomDrives, FirstDriveDevice);
            _programStart = new C64ProgramStart(board, roms.Kernal, PowerCycle);

            Reset();
        }

        /// <summary>Read a byte from the CPU's view of memory (honours the current banking).</summary>
        /// <param name="address">Address to read.</param>
        /// <returns>The byte the CPU would see.</returns>
        public byte Peek(uint address) => _board.Bus.ReadMemory(address);

        /// <summary>Write a byte to the CPU's view of memory (honours the current banking).</summary>
        /// <param name="address">Address to write.</param>
        /// <param name="value">Value to write.</param>
        public void Poke(uint address, byte value) => _board.Bus.WriteMemory(address, value);

        /// <summary>The current I/O-window mode (diagnostic).</summary>
        public C64IoMode IoMode => _board.IoBlock.Mode;

        /// <summary>The CPU program counter (diagnostic).</summary>
        public ushort ProgramCounter => (ushort)_cpu.Registers.State.PC;

        /// <summary>The 6510 CPU core, strongly typed (hides the base <see cref="MachineBase.Cpu"/> for diagnostic / debugger / test access).</summary>
        public new CpuMOS6502 Cpu => _cpu;

        /// <summary>The first HLE disk drive (device 8) serving <c>LOAD</c> requests (diagnostic / test access).</summary>
        public IECDiskDrive Drive => _bay.Drives[0];

        /// <summary>The IEC serial bus the CIA2 controller drives (diagnostic / test access).</summary>
        public IECBus IecBus => _board.SerialBus;

        /// <summary>The number of IEC disk drives the machine exposes (devices 8..11).</summary>
        public int DriveUnitCount => DriveCount;

        /// <summary>The IEC device number for a drive unit (unit 0 → device 8).</summary>
        /// <param name="unit">Drive unit index (0..<see cref="DriveUnitCount"/>-1).</param>
        /// <returns>The device number, or -1 when the unit is out of range.</returns>
        public int DeviceNumberForUnit(int unit) => _bay.DeviceNumberForUnit(unit);

        /// <summary>Get a drive by unit index (unit 0 → device 8), or <c>null</c> when out of range.</summary>
        /// <param name="unit">Drive unit index (0..<see cref="DriveUnitCount"/>-1).</param>
        /// <returns>The drive, or <c>null</c>.</returns>
        public IECDiskDrive? GetDrive(int unit) => _bay.GetDrive(unit);

        /// <summary>
        /// Whether the KERNAL <c>LOAD</c> trap (the HLE disk fast-path) is active.
        /// When off, loads fall through to the real KERNAL serial routines.
        /// </summary>
        public bool KernalTrapEnabled
        {
            get => _kernalTraps.Enabled;
            set => _kernalTraps.Enabled = value;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Backed by <see cref="KernalTrapEnabled"/>: the fast trap is the trap-enabled state,
        /// the authentic bit-level bus is the trap-disabled state. The C64 supports both.
        /// </remarks>
        public IecTransportMode IecTransportMode
        {
            get => _kernalTraps.Enabled ? IecTransportMode.FastKernalTrap : IecTransportMode.BitLevel;
            set
            {
                bool trap = value == IecTransportMode.FastKernalTrap;
                if (trap == _kernalTraps.Enabled)
                {
                    return;
                }
                _kernalTraps.Enabled = trap;
                MarkPersistentStateDirty();   // the choice is persisted (iec.transport), so save it
            }
        }

        /// <inheritdoc/>
        public bool SupportsFastKernalTrap => true;

        /// <summary>The VIC-II framebuffer (ARGB), or null before the first frame.</summary>
        public uint[]? Framebuffer => _vic.GetDisplayBuffer();

        /// <summary>
        /// The primary display chip (the VIC-II) the host UI renders.
        /// </summary>
        IDisplayChip IGraphicsMachine.Display => _vic;

        /// <summary>
        /// Reads the 40 x 25 text screen the VIC-II shows now (its video matrix, see
        /// <c>Vic2Base.ReadTextScreen</c>). Used by <c>machine.screen.text</c>.
        /// </summary>
        /// <returns>25 rows of 40 characters, or none while the VIC is in bitmap mode.</returns>
        public string[] ReadScreenText() => _vic.ReadTextScreen();

        /// <summary>
        /// The C64 keyboard matrix — call <see cref="IInputMachine.KeyDown"/> /
        /// <see cref="IInputMachine.KeyUp"/> on the machine, or drive it directly.
        /// </summary>
        public C64KeyboardMatrix Keyboard => _board.Keyboard;

        /// <summary>
        /// The paddle (POT) lines of the two control ports and the switch that connects one port
        /// at a time to the SID's POTX / POTY registers (<c>$D419</c> / <c>$D41A</c>), steered by
        /// CIA #1 port A bit 6 (port 1) and bit 7 (port 2). Set a port's two values with
        /// <see cref="CommodorePaddleSwitch.SetPort"/>; with nothing set every line reads
        /// <c>$FF</c>. This is where a paddle or a 1351 mouse will put its values.
        /// </summary>
        public CommodorePaddleSwitch Paddles => _board.Paddles;

        /// <summary>The Commodore 1351 mouse; <see cref="Commodore1351Mouse.Port"/> is 0 when the mouse setting is none.</summary>
        public Commodore1351Mouse Mouse => _board.Mouse;

        // ── IInputMachine / IMatrixKeyboardMachine / IVirtualKeyboardMachine ──

        /// <summary>Press a host key into the keyboard matrix.</summary>
        /// <param name="key">UI-neutral host key.</param>
        /// <remarks>
        /// Some keys of a PC are SHIFT and another key on a C64 (<see cref="KeyUnderShift"/>): the
        /// SHIFT cell goes down with the other one.
        /// </remarks>
        void IInputMachine.KeyDown(HostKey key)
        {
            HostKey? under = KeyUnderShift(key);
            if (under != null)
            {
                _board.Keyboard.KeyDown(HostKey.LeftShift);
                _board.Keyboard.KeyDown(under.Value);
                return;
            }
            switch (key)
            {
                case HostKey.PageUp:
                    // RESTORE - not a matrix key; it is wired straight to the CPU
                    // NMI line (RUN/STOP + RESTORE warm-starts BASIC).
                    _board.RestoreKey.Press();
                    break;
                case HostKey.RightAlt:
                    // Right Alt is AltGr. On Windows AltGr also injects a LeftCtrl,
                    // which would make Ctrl+key (a colour change) instead of the AltGr
                    // character — drop that spurious Ctrl from the matrix immediately.
                    _board.Keyboard.ForceKeyUp(HostKey.LeftCtrl);
                    break;
                default:
                    _board.Keyboard.KeyDown(key);
                    break;
            }
        }

        /// <summary>Release a host key from the keyboard matrix.</summary>
        /// <param name="key">UI-neutral host key.</param>
        void IInputMachine.KeyUp(HostKey key)
        {
            HostKey? under = KeyUnderShift(key);
            if (under != null)
            {
                _board.Keyboard.KeyUp(under.Value);
                _board.Keyboard.KeyUp(HostKey.LeftShift);
                return;
            }
            switch (key)
            {
                case HostKey.PageUp:
                    _board.RestoreKey.Release();
                    break;
                default:
                    _board.Keyboard.KeyUp(key);
                    break;
            }
        }

        // The C64 key that gives this PC key together with SHIFT, or null. A C64 has two cursor keys and
        // four function keys; SHIFT gives the other two and the other four.
        private static HostKey? KeyUnderShift(HostKey key) => key switch
        {
            HostKey.Left => HostKey.Right,
            HostKey.Up => HostKey.Down,
            HostKey.F2 => HostKey.F1,
            HostKey.F4 => HostKey.F3,
            HostKey.F6 => HostKey.F5,
            HostKey.F8 => HostKey.F7,
            _ => null
        };

        /// <summary>Queue one layout-correct character into the matrix (paste / live text-input path).</summary>
        /// <param name="c">Character as typed on the host.</param>
        void IMatrixKeyboardMachine.QueueChar(char c) => _board.Keyboard.QueueChar(c);

        /// <summary>The C64 keyboard projected as a virtual on-screen layout.</summary>
        /// <returns>A layout reproducing the C64 matrix.</returns>
        KeyboardLayout IVirtualKeyboardMachine.GetKeyboardLayout()
            => _board.Keyboard.BuildKeyboardLayout("Commodore 64");

        /// <summary>Map a host key to its on-screen matrix cell (for press highlighting).</summary>
        /// <param name="key">Host key to resolve.</param>
        /// <param name="matrixColumn">On success, the matrix column.</param>
        /// <param name="matrixRow">On success, the matrix row.</param>
        /// <returns><see langword="true"/> when the key has a matrix cell.</returns>
        bool IVirtualKeyboardMachine.TryGetKeyCell(HostKey key, out int matrixColumn, out int matrixRow)
        {
            RetroCore.Chips.Base.MatrixKey? cell = _board.Keyboard.GetKey(key);
            if (cell != null)
            {
                matrixColumn = cell.Column;
                matrixRow = cell.Row;
                return true;
            }
            matrixColumn = -1;
            matrixRow = -1;
            return false;
        }

        /// <summary>The SID sound mixer the host pulls audio samples from.</summary>
        ISoundMixer IAudioMachine.Mixer => _mixer;

        // ── IProgramLoadable ──

        /// <summary>Gets the program files this machine loads straight into memory (<c>.prg</c> and PC64 <c>.p00</c>-<c>.p99</c>).</summary>
        public string[] ProgramFileExtensions => C64ProgramLoader.FileExtensions;

        /// <summary>
        /// Loads a program file into memory, and starts it when it is a BASIC program and
        /// <paramref name="autoRun"/> is set (see <see cref="C64ProgramLoader"/>). When BASIC does not wait for a
        /// line, the C64 is switched off and on first (see <see cref="C64ProgramStart"/>).
        /// </summary>
        /// <param name="data">The file: two bytes load address, then the program.</param>
        /// <param name="autoRun">Start the program after loading (BASIC only).</param>
        /// <returns><c>true</c> when the program was loaded; <c>false</c> when the file was too short.</returns>
        public bool LoadProgram(byte[] data, bool autoRun) => _programStart.Load(data, autoRun);

        /// <inheritdoc/>
        bool IProgramStartAddress.TryFindProgramStart(string path, out uint address)
        {
            address = 0;
            try
            {
                return _programStart.TryFindStart(System.IO.File.ReadAllBytes(path), out address);
            }
            catch (System.Exception ex) when (ex is System.IO.IOException || ex is System.UnauthorizedAccessException)
            {
                // The load that follows gives the reason.
                return false;
            }
        }

        // Off and on for a program that is to start: a machine that ran goes on running.
        private void PowerCycle()
        {
            MachineRunState state = RunState;
            ColdReset();
            RunState = state;
        }

        // ── Disk mounting + IStorageMountable (forwarded to the shared IecDriveBay) ──

        /// <summary>Mounts a disk image or a host folder into the first drive (unit 0, device 8).</summary>
        /// <param name="path">Folder or disk-image path.</param>
        /// <returns><c>true</c> when mounted; <c>false</c> when the path could not be read.</returns>
        public bool MountDrive(string path) => _bay.MountDrive(0, path);

        /// <summary>Mounts a disk image or a host folder into a drive unit (unit 0 → device 8).</summary>
        /// <remarks>
        /// A folder is served live as a <see cref="FolderDiskImage"/> (its <c>.prg</c> files appear
        /// in the <c>LOAD"$"</c> directory); a file is parsed as a CBM image (<c>.d64</c> / <c>.d71</c>)
        /// or a 1581 image (<c>.d81</c>).
        /// </remarks>
        /// <param name="unit">Drive unit index (0..<see cref="DriveUnitCount"/>-1).</param>
        /// <param name="path">Folder or disk-image path.</param>
        /// <returns><c>true</c> when mounted; <c>false</c> when the unit is invalid or the path could not be read.</returns>
        public bool MountDrive(int unit, string path) => _bay.MountDrive(unit, path);

        /// <summary>Mounts a pre-built disk image into a drive unit (unit 0 → device 8).</summary>
        /// <param name="unit">Drive unit index (0..<see cref="DriveUnitCount"/>-1).</param>
        /// <param name="image">The image to serve, or <c>null</c> to unmount.</param>
        /// <param name="name">Display name for the mounted image.</param>
        public void MountDrive(int unit, IDiskImage? image, string name = "image") => _bay.MountDrive(unit, image, name);

        // The drive slot itself (list, mount, eject, mount info) is the bay's, registered into
        // MachineBase.Storage where the bay is built, so every caller sees it whatever type it
        // holds this machine as.

        // ── IEC device slots (IIecBusMachine, forwarded to the shared bay) ──

        /// <summary>Notify hosts and mark the persisted IEC map dirty after an attach/detach.</summary>
        private void OnIecChanged()
        {
            RaiseStorageChanged();
            MarkPersistentStateDirty();
        }

        /// <summary>
        /// Puts a drive that runs its own ROM in its place; the bay has already put it on the serial bus.
        /// Nothing else on the C64 changes: it has only the slow serial lines, and LOAD and SAVE go over
        /// the bus to such a drive (<see cref="C64KernalTraps"/>).
        /// </summary>
        private bool AttachRealRomDrive(int deviceNumber, IECDevice device, IecDeviceKindInfo info, int unit)
        {
            if (_realRomDrives.Holds(unit))
            {
                // Another drive takes the place of one that may still have writes to finish.
                _realRomDrives.Remove(unit);
            }
            if (device is not LleDriveBoard drive)
            {
                return false;
            }
            _realRomDrives.Add(unit, drive);
            return true;
        }

        /// <summary>The drive with its own ROM at a drive unit (unit 0 is device 8), for tests and debug views.</summary>
        /// <param name="unit">The device number counted from 8.</param>
        /// <returns>The drive, or <see langword="null"/> when the unit holds none.</returns>
        public LleDriveBoard? RealRomDrive(int unit) => _realRomDrives.At(unit);

        /// <summary>
        /// Lets the drives with their own ROM finish their writes, and saves what was written into the
        /// cartridge. The host calls it when it throws the machine away.
        /// </summary>
        public void Dispose()
        {
            _realRomDrives.SettleAll();
            _board.Cartridge.Save();
        }

        /// <inheritdoc/>
        IReadOnlyList<IecDeviceKindInfo> IIecBusMachine.AvailableIecKinds => _bay.AvailableIecKinds;

        /// <inheritdoc/>
        IReadOnlyList<IecDeviceSlotInfo> IIecBusMachine.IecDevices => _bay.IecDevices;

        /// <inheritdoc/>
        bool IIecBusMachine.AttachIecDevice(int deviceNumber, string kindId) => _bay.AttachIecDevice(deviceNumber, kindId);

        /// <inheritdoc/>
        bool IIecBusMachine.DetachIecDevice(int deviceNumber) => _bay.DetachIecDevice(deviceNumber);

        // Persisted-state key for the IEC transport mode. Not "iec.<n>", so the IecBusManager's
        // device-map reader (which parses the suffix as a device number) skips it cleanly.
        private const string IecTransportStateKey = "iec.transport";

        /// <inheritdoc/>
        protected override void WritePersistentState(IMachineStateWriter writer)
        {
            _bay.WriteState(writer);
            writer.Write(IecTransportStateKey, _kernalTraps.Enabled ? "fast" : "bitlevel");
        }

        /// <inheritdoc/>
        protected override void ReadPersistentState(IMachineStateReader reader)
        {
            _bay.ReadState(reader);
            if (reader.TryRead(IecTransportStateKey, out string mode) && !string.IsNullOrEmpty(mode))
            {
                _kernalTraps.Enabled = !string.Equals(mode, "bitlevel", System.StringComparison.OrdinalIgnoreCase);
            }
        }

        // ── IPrinterMachine (captured IEC printer output) ──

        /// <inheritdoc/>
        public event PrinterListChangedHandler? PrintersChanged;

        /// <inheritdoc/>
        IReadOnlyList<IPrinterDevice> IPrinterMachine.Printers => _bay.Printers;

        /// <inheritdoc/>
        IReadOnlyList<PortPrinter> IPrinterPortMachine.PrinterPorts => _bay.PrinterPorts;

        // ── ICartridgeMachine ──

        /// <inheritdoc/>
        public IReadOnlyList<CartridgeDescriptor> BuiltInCartridges => System.Array.Empty<CartridgeDescriptor>();

        /// <inheritdoc/>
        public string[] CartridgeFileExtensions => new[] { ".crt" };

        /// <inheritdoc/>
        public CartridgeInfo? CurrentCartridge =>
            _board.Cartridge.Name == null ? null : new CartridgeInfo(_board.Cartridge.Name, isBuiltIn: false, _board.Cartridge.Describe());

        /// <inheritdoc/>
        public IReadOnlyList<string> CartridgeButtons => _board.Cartridge.Buttons;

        /// <inheritdoc/>
        public bool PressCartridgeButton(string name) => _board.Cartridge.Press(name);

        /// <summary>The C64 bundles no built-in cartridges; this always returns <c>false</c>.</summary>
        /// <param name="id">
        /// Ignored.
        /// </param>
        /// <returns>
        /// Always <c>false</c>.
        /// </returns>
        public bool InsertBuiltInCartridge(string id) => false;

        /// <summary>
        /// Inserts a <c>.crt</c> cartridge image, driving the GAME/EXROM lines and
        /// mapping ROML/ROMH, then cold-reboots so the KERNAL runs its power-on
        /// cartridge probe (the CBM80 cold-start vector).
        /// </summary>
        /// <param name="path">
        /// Path to the <c>.crt</c> image.
        /// </param>
        /// <returns>
        /// <c>true</c> when inserted; <c>false</c> when the file is missing or not a valid <c>.crt</c>.
        /// </returns>
        public bool InsertCartridgeFromFile(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return false;
            }

            C64CrtImage? crt = ReadCrt(path);
            if (crt == null)
            {
                return false;
            }

            // The cartridge that is in the slot saves first: it may be this very file.
            _board.Cartridge.Save();

            // A copy with what a program wrote into the cartridge goes before the file itself.
            string savePath = C64CartridgeSave.PathFor(path);
            C64CrtImage? saved = File.Exists(savePath) ? ReadCrt(savePath) : null;
            if (saved != null && saved.HardwareType == crt.HardwareType)
            {
                crt = saved;
            }

            // The port holds one thing: a device plugged in by AttachExpansionDevice goes out.
            AttachExpansionDevice(null);

            _board.Cartridge.Insert(crt, Path.GetFileName(path), () => DeviceScheduler!.CurrentTime.Nanoseconds, savePath);
            ColdReset();
            return true;
        }

        // Null when the file cannot be read or is not a .crt file.
        private static C64CrtImage? ReadCrt(string path)
        {
            try
            {
                return new C64CrtImage(File.ReadAllBytes(path));
            }
            catch (Exception e) when (e is System.ArgumentException || e is IOException)
            {
                return null;
            }
        }

        /// <summary>
        /// Takes the cartridge out and switches the machine off and on.
        /// </summary>
        /// <returns>
        /// <c>true</c> when a cartridge was ejected; <c>false</c> when the slot was empty.
        /// </returns>
        public bool EjectCartridge()
        {
            if (!_board.Cartridge.Eject())
            {
                return false;
            }
            ColdReset();
            return true;
        }

        // ── IPointerInputMachine / IPluggablePointerMachine ──

        /// <summary>
        /// Gets a value indicating whether the 1351 mouse is in a control port (the mouse setting
        /// is not none). A host does not take the user's pointer for a machine with no mouse.
        /// </summary>
        public bool PointerPluggedIn => _board.Mouse.Port != 0;

        /// <summary>
        /// Host mouse movement and buttons into the 1351 mouse. One host pixel is one mouse count;
        /// the mouse turns the Y sign round itself. With the mouse setting at none the mouse is
        /// in no port and the machine sees nothing.
        /// </summary>
        /// <param name="deltaX">Host pixels to the right.</param>
        /// <param name="deltaY">Host pixels down.</param>
        /// <param name="button1">The left button (the FIRE line of the port).</param>
        /// <param name="button2">The right button (the UP line of the port).</param>
        public void MovePointer(int deltaX, int deltaY, bool button1, bool button2)
        {
            _board.Mouse.Move(deltaX, deltaY, button1, button2);
        }

        // ── IConfigurableMachine ──

        /// <summary>
        /// Applies command-line switches. Supports <c>--character-rom=NAME</c>, which picks the
        /// character ROM: <c>default</c> for the one the machine was built with, or a version found
        /// in the ROMs folder (the <c>character-rom</c> option), and <c>--mouse=none|port1|port2</c>,
        /// which plugs the 1351 mouse into that control port or pulls it out, at once, and
        /// <c>--expansion=NAME</c>, which plugs a new, empty device into the expansion port:
        /// <c>none</c>, a RAM Expansion Unit (<c>reu1700</c>, <c>reu1764</c>, <c>reu1750</c>) or a
        /// geoRAM (<c>georam512</c>, <c>georam1024</c>, <c>georam2048</c>).
        /// </summary>
        /// <param name="args">
        /// The switches the host forwarded (for example <c>machine.start c64 --args "--character-rom=danish"</c>).
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when the chosen character ROM is not in the ROMs folder (the message names the
        /// file), when <c>--video-chip</c> is not 6569 or 8565, when <c>--mouse</c> is not none, port1 or port2, when <c>--expansion</c> names no
        /// known device, or when a cartridge holds the expansion port.
        /// </exception>
        public void ConfigureFromArgs(string[] args)
        {
            if (args == null)
            {
                return;
            }
            for (int i = 0; i < args.Length; i++)
            {
                if (Commodore1351MouseOption.TryReadArg(args[i], out int mousePort))
                {
                    _board.Mouse.Port = mousePort;      // raises LinesChanged, which drives the ports again
                    continue;
                }
                if (args[i].StartsWith(ExpansionArg, StringComparison.OrdinalIgnoreCase))
                {
                    // Create throws ArgumentException for a name it does not know; "none" gives
                    // null, which empties the port.
                    string choice = args[i].Substring(ExpansionArg.Length).Trim();
                    if (!AttachExpansionDevice(CommodoreExpansionDevices.Create(choice)))
                    {
                        throw new ArgumentException("--" + CommodoreExpansionDevices.OptionName + "=" + choice
                            + ": a cartridge is in the expansion port. Take the cartridge out first; the port holds one thing.");
                    }
                    continue;
                }
                if (args[i].StartsWith(VideoChipArg, StringComparison.OrdinalIgnoreCase))
                {
                    SelectVideoChip(args[i].Substring(VideoChipArg.Length).Trim());
                    continue;
                }
                if (args[i].StartsWith(CharacterRomArg, StringComparison.OrdinalIgnoreCase))
                {
                    SelectCharacterRom(args[i].Substring(CharacterRomArg.Length).Trim());
                }
            }
        }

        private void SelectVideoChip(string choice)
        {
            if (choice != FirstVideoChip && choice != LaterVideoChip)
            {
                throw new ArgumentException(VideoChipArg + choice + ": the video chip is " + FirstVideoChip + " or " + LaterVideoChip + ".");
            }
            _vic.IsLaterChip = choice == LaterVideoChip;
        }

        /// <summary>
        /// Puts a version of the character ROM into the machine: the one it was built with
        /// (<c>default</c>), or a version found in the ROMs folder.
        /// </summary>
        /// <remarks>
        /// Writes the 4 KB the VIC, the I/O block and the on-screen keyboard read. The C64 copies
        /// nothing out of the character ROM at start (the VIC reads it on every character), so no
        /// restart is needed. Nothing is changed when the version cannot be found.
        /// </remarks>
        /// <param name="id">
        /// The version's short name, as listed by <see cref="RomVariantCatalogue.FindPresent"/>.
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when no file in the ROMs folder holds the version <paramref name="id"/>; the
        /// message names the file and the folders.
        /// </exception>
        public void SelectCharacterRom(string id)
        {
            _roms.SelectCharacterRom(id);
        }

        // ── MachineBase overrides ──

        /// <inheritdoc/>
        public override void Reset()
        {
            // The first reset is before the end of the constructor.
            _programStart?.Forget();
            _board.Reset();
            RunState = MachineRunState.Stopped;
        }

        // ── Expansion port ──

        /// <summary>The device on the expansion port, or <see langword="null"/>.</summary>
        public ICommodoreExpansionDevice? ExpansionDevice => _board.Expansion.Device;

        /// <summary>
        /// Plugs a device into the expansion port, or pulls the present one out
        /// (<see langword="null"/>). The device answers the I/O area <c>$DE00-$DFFF</c>, can read
        /// and write the machine's RAM, can pull IRQ and is told of every write to <c>$FF00</c>
        /// (see <see cref="ICommodoreExpansionDevice"/> and <see cref="C64ExpansionPort"/>).
        /// </summary>
        /// <remarks>
        /// The port holds one thing: with a cartridge inserted a device is refused, and inserting
        /// a cartridge pulls a device out. While a device is in the port the bus carries a
        /// listener for writes to <c>$FF00</c> (<see cref="MemoryWriteWatch"/>), which costs one
        /// extra call per memory access; with the port empty it is not there.
        /// </remarks>
        /// <param name="device">The device, or <see langword="null"/> for an empty port.</param>
        /// <returns><see langword="true"/> when done; <see langword="false"/> when a cartridge holds the port.</returns>
        public bool AttachExpansionDevice(ICommodoreExpansionDevice? device)
        {
            if (device != null && _board.Cartridge.Name != null)
            {
                return false;
            }
            _board.Expansion.Attach(device);
            return true;
        }

        /// <inheritdoc/>
        public override long Run(int maxInstructions)
        {
            long executed = RunScheduled(new BoardStep(this), maxInstructions);
            _board.Cartridge.SaveWhenQuiet(DeviceScheduler!.CurrentTime.Nanoseconds);
            return executed;
        }

        // One turn of the shared run loop (MachineBase.RunScheduled).
        private readonly struct BoardStep : IScheduledCpuStep
        {
            private readonly C64Machine _machine;

            public BoardStep(C64Machine machine) => _machine = machine;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Execute()
            {
                // The chips are advanced inside this call, one clock per bus access: the 6510 reports each
                // one to the scheduler.
                _machine._cpu.ExecuteOne();
                // The chips' clock, not the CPU's cycles: it goes on while the video chip holds the CPU.
                _machine._speedLimiter.FollowClock(_machine.DeviceScheduler!.CurrentTick);
            }
        }

        /// <inheritdoc/>
        public override void ColdReset()
        {
            // A power cycle: every byte of RAM gets its power-on value, so no program survives it.
            _board.Bus.ClearVolatileMemory();
            _board.Memory.FillAsAtPowerOn();
            Reset();
        }
    }
}
