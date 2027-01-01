//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Printing;
using RetroCore.Abstractions.Storage;
using RetroCore.Chips.Base;
using RetroCore.Chips.GeneralInstruments;
using RetroCore.Common;
using RetroCore.Chips.WesternDigital.HardDrive.WD1010;
using RetroCore.Chips.Zilog;
using RetroCore.Chips.Zilog.SIO;
using RetroCore.CPU.Z80;
using RetroCore.Machines.Base.Help;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Storage;
using RetroCore.Machines.Tiki100.Keyboard;
using RetroCore.Machines.Tiki100.Video;
using RetroCore.SystemBus;

namespace RetroCore.Machines.Tiki100
{
    /// <summary>
    /// TIKI-100 — the Norwegian Z80 CP/M machine launched in 1984 — on the
    /// new RetroCoreLabs NuGet stack.
    ///
    /// <para><b>Memory map</b></para>
    /// <list type="bullet">
    ///   <item><description><c>0x0000</c>..<c>0x1FFF</c> — 8 KB KONTIKI boot ROM, installed as a toggleable overlay. Enabled at reset; system register port <c>0x1C</c> bit 2 selects ROM vs. RAM at this range.</description></item>
    ///   <item><description><c>0x0000</c>..<c>0x7FFF</c> — 32 KB video RAM (TikiDisplay) memory-mapped when system register bit 3 (GFX) is set.</description></item>
    ///   <item><description><c>0x0000</c>..<c>0x7FFF</c> — 32 KB main RAM (lower) when neither ROM nor GFX overlay is active.</description></item>
    ///   <item><description><c>0x8000</c>..<c>0xFFFF</c> — 32 KB main RAM (upper), always visible.</description></item>
    /// </list>
    ///
    /// <para><b>I/O map</b></para>
    /// <list type="bullet">
    ///   <item><description>Ports <c>0x00</c>..<c>0x03</c> — keyboard matrix.</description></item>
    ///   <item><description>Ports <c>0x08</c>..<c>0x0B</c> — Z80 PIO Centronics printer port (HLE capture via <see cref="Peripherals.TikiCentronicsPort"/>).</description></item>
    ///   <item><description>Ports <c>0x0C</c>..<c>0x0F</c> — video mode register (write-only).</description></item>
    ///   <item><description>Ports <c>0x10</c>..<c>0x13</c> — WD1797 floppy controller (via <see cref="TikiFloppySetup"/>).</description></item>
    ///   <item><description>Ports <c>0x14</c>..<c>0x17</c> — AY-3-8912 sound + palette register.</description></item>
    ///   <item><description>Ports <c>0x18</c>..<c>0x1B</c> — Z80 CTC timer.</description></item>
    ///   <item><description>Ports <c>0x1C</c>..<c>0x1F</c> — system control register (write-only).</description></item>
    ///   <item><description>Ports <c>0x24</c>..<c>0x27</c> — WD1010 hard disk controller (optional).</description></item>
    /// </list>
    ///   <item><description>Ports <c>0x04</c>..<c>0x07</c> — Z80 SIO/2 (Z8440) dual-channel serial (via <see cref="Z80SIO2"/>).</description></item>
    ///
    /// <para><b>Deferred for follow-up</b></para>
    /// <list type="bullet">
    ///   <item><description>Parallel (Z80 PIO) status/handshake — printer-facing bits are captured; the full PIO (interrupts, port B tape bits) is not modelled.</description></item>
    ///   <item><description>8088 expansion — ports <c>0x7C</c>..<c>0x7F</c> unwired (optional co-processor).</description></item>
    /// </list>
    /// </summary>
    [Machine(
        FolderName = "Tiki100",
        CpuClockHz = 4_000_000,
        WindowTitle = "TIKI 100 Emulator",
        Description = "TIKI-100 — Norwegian Z80 CP/M machine (1984) on the new NuGet stack.",
        ScreenWidth = 1024,
        ScreenHeight = 256,
        XFactor = 1,
        YFactor = 2,
        Id = "tiki100",
        DisplayName = "TIKI-100",
        Family = "Z80",
        Vendor = "Tiki Data",
        Tags = new[] { "micro", "z80", "cp/m", "norwegian", "1984" })]
    [MediaDirectory(MachineMediaType.Disks, "Disks", "Tiki 100 floppy disk images (.dsk, .tiki)")]
    [MediaDirectory(MachineMediaType.HardDisks, "HardDisks", "Hard disk images (.img, .hdd)")]
    [MediaDirectory(MachineMediaType.Programs, "Programs", "CP/M and KP/M programs (.com, .kpm)")]
    [MediaDirectory(MachineMediaType.SaveStates, "SaveStates", "Save state files")]
    [MediaDirectory(MachineMediaType.Screenshots, "Screenshots", "Screenshot files")]
    // REQUIRED boot-ROM slot: the machine holds no ROM bytes of its own. The KONTIKI boot ROM is a
    // file in the ROMs folder (or one picked in the ROM Manager). With no good file the machine is
    // built with an empty ROM region, the slot is reported missing in the ROM report, and the host
    // tells the user which file to put where. Only the size is checked (no checksum), so any
    // KONTIKI version can be the usual file. 0x4000 is the 16 KB HD monitor: only its first 8 KB
    // can be seen at 0x0000-0x1FFF (see MapSystemRom).
    [MachineRom("system", Required = true,
        Description = "KONTIKI boot ROM (8 KB), mapped at 0x0000-0x1FFF.",
        Files = new[] { "kontiki.rom", "tiki100.rom", "tiki.rom", "kontiki203w.rom", "kontiki130.rom" },
        Sizes = new[] { 0x2000, 0x4000 },
        TestedMd5 = "1549272878e212cf7a24fe50f904be08")]
    // REQUIRED PROM slot: the 256 bytes Reset copies to 0x0100, where the boot ROM reads them.
    [MachineRom("prom", Required = true,
        Description = "53LS140 PROM (256 bytes); copied to 0x0100 at reset, where the boot ROM reads it.",
        Files = new[] { "53ls140.u4" },
        Sizes = new[] { 0x100 },
        Md5 = new[] { "91e34be8926e5d1a95c5ceb27bafe8aa" })]
    // The boot ROM versions the machine knows, recognised by SHA-1 in any file of an accepted size
    // in the ROM folder, whatever its name. The checksums were measured on the ROM files on
    // 2026-12-26; they are the same bytes the code held as arrays until then. A version not listed
    // here can still be used: name it kontiki.NAME.rom and it is offered as NAME.
    [MachineRomVariant("system", "v130", Label = "KONTIKI v1.30",
        Sha1 = "d140706bb7fc8b1fbb37180d98921f5bdda73cf9",
        Description = "The original boot ROM; boots from floppy only. Use it when there is no hard disk.")]
    [MachineRomVariant("system", "v135", Label = "KONTIKI v1.35",
        Sha1 = "14d622fd843833faec346bf5357d7576061f5a3d",
        Description = "Boot ROM v1.35.")]
    [MachineRomVariant("system", "v203w", Label = "KONTIKI v2.03 W",
        Sha1 = "96336633ecaf1b2190c36c43295ac9f785d1f83a",
        Description = "Boot ROM v2.03 W; looks for a hard disk first, then the floppy.")]
    [MachineRomVariant("system", "hd", Label = "HD monitor v2.00 (16 KB)",
        Sha1 = "a3045039d4d5a50fb9e7bdb3355e9a7173f2f0f2",
        Description = "Frank Fugledal's Monitor v2.00 (2016) for his HD floppy design. Only its first 8 KB is mapped; it does not work in this emulator yet.")]
    [RetroCore.Abstractions.Machines.MachineOption(Name = "rom", RomVariants = "system", Default = RomVariantCatalogue.DefaultChoice,
        Description = "Which boot ROM the machine uses: the usual kontiki.rom, or another version found in the ROMs folder (recognised by its checksum, or named kontiki.NAME.rom). Applied at start. In an .ini script: machine.start tiki100 --args \"--rom=v130\".")]
    // FIXED serial-port layout — the two Z80 SIO channels. Declared for host discovery without
    // instantiation; names MUST match the IMachineConsole.Name the ctor creates (serial0 / serial1).
    // Kind defaults to ConsoleKind.Serial. The live truth is MachineBase.CharacterDevices.Devices.
    [RetroCore.Abstractions.Machines.MachineOption(Tab = RetroCore.Abstractions.Machines.MachineOptionTab.Ports, Name = "serial0", Default = RetroCore.Machines.Base.Console.SerialConnectionSetting.Terminal, RequiresReset = false,
        Values = RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedValues, ValueLabels = RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedLabels,
        ValueDescriptions = RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedDescriptions,
        Description = "What serial port 0 (SIO channel A) is connected to: " + RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedHelp + ". In an .ini script: machine.start ID --args \"--serial0=shared\".")]
    [RetroCore.Abstractions.Machines.MachineOption(Tab = RetroCore.Abstractions.Machines.MachineOptionTab.Ports, Name = "serial1", Default = RetroCore.Machines.Base.Console.SerialConnectionSetting.Terminal, RequiresReset = false,
        Values = RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedValues, ValueLabels = RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedLabels,
        ValueDescriptions = RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedDescriptions,
        Description = "What serial port 1 (SIO channel B) is connected to: " + RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedHelp + ". In an .ini script: machine.start ID --args \"--serial1=shared\".")]
    [SerialPort("serial0", Baud = 9600, Label = "SIO channel A")]
    [SerialPort("serial1", Baud = 9600, Label = "SIO channel B")]
    [MachineHelp("Tiki")]
    public sealed class Tiki100Machine : MachineBase, IConfigurableMachine, IGraphicsMachine, IInputMachine, IMatrixKeyboardMachine, IVirtualKeyboardMachine, IAudioMachine, IPrinterMachine, IPrinterPortMachine,
        RetroCore.Abstractions.Machines.Console.IConsoleHost
    {
        // The TIKI-100's Z80 runs at 4 MHz. The value is assigned to the inherited
        // MachineBase.CpuClockHz in the constructor, which is the single place anything
        // reads it from — there is deliberately no private const here shadowing it.

        private readonly SystemBus.SystemBus _bus;
        private readonly CpuZ80 _cpu;
        private readonly SpeedLimiter _speedLimiter;
        private readonly TikiDisplay _display;
        private readonly AY38910 _ay;
        private readonly Z80CTC _ctc;
        private readonly WD1010HDC _hdc;
        private readonly KeyboardMapper _keyboard;
        private readonly TikiFloppySetup _floppy;
        private readonly Z80SIO2 _sio;
        private readonly SoundMixer _soundMixer;

        // Centronics printer port (Z80 PIO at 0x08-0x0B). Captures printed output so
        // the machine-agnostic Printer window / machine.print.* CLI can render it.
        private readonly Peripherals.TikiCentronicsPort _centronics = new Peripherals.TikiCentronicsPort();
        // The printer lists IPrinterMachine and IPrinterPortMachine hand out: the one Centronics
        // printer, always there (the shared list; built in the constructor once _centronics is).
        private readonly PrinterPortList _printerList;

        /// <inheritdoc/>
        public System.Collections.Generic.IReadOnlyList<IPrinterDevice> Printers => _printerList.Printers;

        /// <inheritdoc/>
        /// <remarks>
        /// One port, id <c>centronics</c>: the Centronics printer port on the Z80 PIO.
        /// </remarks>
        public System.Collections.Generic.IReadOnlyList<PortPrinter> PrinterPorts => _printerList.PrinterPorts;

        /// <summary>
        /// The Tiki-100 has exactly one, always-present Centronics printer, so the
        /// device set never changes and the event is never raised.
        /// </summary>
        public event PrinterListChangedHandler PrintersChanged
        {
            add => _printerList.PrintersChanged += value;
            remove => _printerList.PrintersChanged -= value;
        }

        // The Z80 SIO's two channels exposed as console/serial ports (RS-232). Host-side transports
        // (telnet server/client, Hayes modem) attach to these via console.attach.
        private readonly RetroCore.Adapters.Console.Zilog.Z80Sio2ChannelConsole _serial0;

        // The serial ports' connection setting (--serial0=terminal|shared, --serial1=...).
        private readonly RetroCore.Machines.Base.Console.TerminalPortConnections _portConnections;
        private readonly RetroCore.Adapters.Console.Zilog.Z80Sio2ChannelConsole _serial1;

        // TX-history retention for late `console.show` attach is NOT wired here —
        // MachineBase does it centrally for every IConsoleHost machine.
        private readonly RetroCore.Abstractions.Machines.Console.IMachineConsole[] _consoles;

        // (The former _ayCycleAccumulator lived here — a manual divide-by-2 that stepped the
        // AY once per 2 CPU cycles from inside Run. The DeviceScheduler now does that by
        // registering the AY at CpuClockHz / 2, so the accumulator has no remaining reader.)

        private byte _sdhShadow;

        /// <summary>Strongly-typed accessor to the Z80 CPU for tracing / debugging without going through the base <see cref="MachineBase.Cpu"/>.</summary>
        public CpuZ80 Z80 => _cpu;

        /// <summary>The TIKI video chip — host can grab the framebuffer via <see cref="TikiDisplay.GetDisplayBuffer"/>.</summary>
        public TikiDisplay Display => _display;

        /// <summary>Keyboard matrix — host UI calls <c>KeyDown</c> / <c>KeyUp</c> on this mapper with <see cref="Abstractions.Input.HostKey"/> values.</summary>
        public KeyboardMapper Keyboard => _keyboard;

        /// <summary>Hard-disk controller (WD1010, block device) — host mounts drives via <see cref="MountHardDiskFile"/>.</summary>
        public WD1010HDC HardDisk => _hdc;

        /// <summary>The sound mixer — host (SDL3 runner) calls <see cref="SoundMixer.Render"/> in its audio callback to pull mixed stereo output.</summary>
        public SoundMixer Mixer => _soundMixer;

        /// <inheritdoc/>
        RetroCore.Abstractions.Chips.IDisplayChip IGraphicsMachine.Display => _display;

        /// <inheritdoc/>
        RetroCore.Abstractions.Chips.ISoundMixer IAudioMachine.Mixer => _soundMixer;

        /// <summary>Channel A serial port (RS-232) — the primary console.</summary>
        public RetroCore.Abstractions.Machines.Console.IMachineConsole Serial0 => _serial0;

        /// <summary>Channel B serial port (RS-232).</summary>
        public RetroCore.Abstractions.Machines.Console.IMachineConsole Serial1 => _serial1;

        /// <inheritdoc/>
        RetroCore.Abstractions.Machines.Console.IMachineConsole RetroCore.Abstractions.Machines.Console.IConsoleHost.PrimaryConsole => _serial0;

        /// <inheritdoc/>
        System.Collections.Generic.IReadOnlyList<RetroCore.Abstractions.Machines.Console.IMachineConsole> RetroCore.Abstractions.Machines.Console.IConsoleHost.Consoles => _consoles;

        /// <inheritdoc/>
        void IInputMachine.KeyDown(RetroCore.Abstractions.Input.HostKey key) => _keyboard.KeyDown(key);

        /// <inheritdoc/>
        void IInputMachine.KeyUp(RetroCore.Abstractions.Input.HostKey key) => _keyboard.KeyUp(key);

        /// <inheritdoc/>
        void IMatrixKeyboardMachine.QueueChar(char c) => _keyboard.QueueChar(c);

        /// <summary>
        /// Returns an on-screen keyboard layout generated from the real TIKI-100 key matrix.
        /// </summary>
        /// <returns>
        /// The TIKI-100 keyboard as a <see cref="RetroCore.Abstractions.Input.KeyboardLayout"/>.
        /// </returns>
        RetroCore.Abstractions.Input.KeyboardLayout IVirtualKeyboardMachine.GetKeyboardLayout()
            => TikiKeyTops.Place(_keyboard.BuildKeyboardLayout("TIKI-100"));

        /// <inheritdoc/>
        bool IVirtualKeyboardMachine.TryGetIndicatorState(string id, out bool on) => _keyboard.TryGetIndicatorState(id, out on);

        /// <summary>Floppy controller setup — host inserts floppy images via <see cref="MountFloppy"/>.</summary>
        internal TikiFloppySetup Floppy => _floppy;

        /// <summary>Available KONTIKI ROM variants.</summary>
        public enum RomVariant
        {
            /// <summary>KONTIKI v1.30 — original, floppy-only boot. Use when no HDD expansion is present.</summary>
            V130,
            /// <summary>KONTIKI v1.35.</summary>
            V135,
            /// <summary>KONTIKI v2.03w — "with HDD". Probes HDD first; falls through to floppy if HDD is present but no boot sector found. Requires HDD ports to respond for boot to proceed.</summary>
            V203w,
            /// <summary>KONTIKI with HD expansion — dedicated HDD ROM.</summary>
            WithHD
        }

        /// <summary>Parameterless constructor used by reflection-based catalogue discovery; uses the usual boot ROM file of the <c>system</c> slot (<c>kontiki.rom</c>, normally the HDD-probing KONTIKI 2.03w).</summary>
        /// <remarks>
        /// Mount HDD images before calling <see cref="Run"/> — the V203w ROM requires HDD hardware to be
        /// present to enter the boot path. Hosts that want the floppy-only original (v1.30) pass
        /// <c>--rom=v130</c> through <see cref="ConfigureFromArgs"/>, or use the typed
        /// <see cref="Tiki100Machine(RomVariant)"/> overload directly.
        /// </remarks>
        public Tiki100Machine()
            : this(BuildComponents(), RomVariantCatalogue.DefaultChoice)
        {
        }

        /// <summary>Construct the machine with a specific ROM variant. Use <see cref="RomVariant.V130"/> for floppy-only boot without HDD.</summary>
        /// <remarks>
        /// The version is looked for in the ROM folder by its checksum, whatever the file's name. When
        /// it is not there the ROM region is empty and the <c>system</c> slot is reported missing.
        /// </remarks>
        public Tiki100Machine(RomVariant rom)
            : this(BuildComponents(), RomVersionId(rom))
        {
        }

        /// <summary>The slot of the boot ROM.</summary>
        private const string SystemRomSlot = "system";

        /// <summary>The slot of the 53LS140 PROM.</summary>
        private const string PromSlot = "prom";

        /// <summary>The size of the 53LS140 PROM.</summary>
        private const int PromBytes = 0x100;

        /// <summary>The size of the HD monitor ROM (16 KB), the one boot ROM that is not 8 KB.</summary>
        private const int HdMonitorBytes = 0x4000;

        /// <summary>
        /// The 8 KB the ROM overlay at 0x0000-0x1FFF reads. One array for the life of the machine: a
        /// boot ROM is put in by copying into it, so the overlay the system register switches on and
        /// off is always the one that holds the chosen ROM. All zero while no ROM file is found.
        /// </summary>
        private readonly byte[] _romOverlay = new byte[RomRegionBytes];

        /// <summary>The 53LS140 PROM bytes <see cref="Reset"/> copies to 0x0100; empty while no PROM file is found.</summary>
        private byte[] _prom = Array.Empty<byte>();

        /// <summary>
        /// The boot ROM version in use: <see cref="RomVariantCatalogue.DefaultChoice"/> for the slot's
        /// usual file, or a version's short name (<c>v130</c>, <c>v135</c>, <c>v203w</c>, <c>hd</c>,
        /// or a name from a file <c>kontiki.NAME.rom</c>).
        /// </summary>
        private string _romVersion;

        private Tiki100Machine((SystemBus.SystemBus bus, TikiDisplay display) components, string romVersion)
            : base(components.bus, new CpuZ80(components.bus))
        {
            // Declare the hardware clock FIRST — the AY's sample-rate maths below reads it,
            // as does RegisterScheduledDevices. One value, one name, set once.
            CpuClockHz = 4_000_000;

            _romVersion = romVersion;
            _bus = components.bus;
            _cpu = (CpuZ80)Cpu;
            _display = components.display;
            _soundMixer = new SoundMixer(sampleRate: 44100, bufferSize: 512);
            _ay = new AY38910(0x14, "AY-3-8912", (uint)CpuClockHz, 44100, 0.5f, AY38910ChipType.AY38912);
            _soundMixer.AddChip(_ay);
            _ctc = new Z80CTC(0x18, "Z80-CTC");
            ConnectCtc(_ctc);
            _sio = new Z80SIO2(0x04, "Z80-SIO");

            // Expose the SIO's two channels as RS-232 console ports. serial0 = channel A (primary),
            // serial1 = channel B. Host transports (telnet/modem) attach to these by name.
            _serial0 = new RetroCore.Adapters.Console.Zilog.Z80Sio2ChannelConsole(
                _sio, channelA: true, portName: "serial0", kind: RetroCore.Abstractions.Machines.Console.ConsoleKind.Serial);
            _serial1 = new RetroCore.Adapters.Console.Zilog.Z80Sio2ChannelConsole(
                _sio, channelA: false, portName: "serial1", kind: RetroCore.Abstractions.Machines.Console.ConsoleKind.Serial);
            _consoles = new RetroCore.Abstractions.Machines.Console.IMachineConsole[] { _serial0, _serial1 };
            _portConnections = new RetroCore.Machines.Base.Console.TerminalPortConnections(CharacterDevices, "serial0", "serial1");

            _hdc = new WD1010HDC();
            _keyboard = new KeyboardMapper();
            _floppy = new TikiFloppySetup();

            // AY Port A drives the video scroll register (Tiki hardware wiring)
            _ay.OnPortWrite += (port, value) =>
            {
                if (port == 0) _display.WriteScrollRegister(value);
            };

            // Install the memory-mapped display region and the boot ROM overlay
            InstallOverlays();

            // The machine exposes exactly one printer (the Centronics port capture).
            _printerList = new PrinterPortList(_centronics.Printer);

            // Attach I/O port handlers
            InstallPeripherals();

            // The CTC is the first chip in the interrupt chain, and the only one here that interrupts.
            _ctc.OnInterruptLineChanged += active => _cpu.SetIntLine(active);
            _cpu.InterruptAcknowledge = _ctc.AcknowledgeInterrupt;
            _cpu.OnReturnFromInterrupt += _ctc.ReturnFromInterrupt;

            // Throttle the Z80 to its native 4 MHz clock. CpuBase's
            // DelayClockSpeedTicks (ported from legacy Emulated.HW) does
            // the sleep math; the Run loop calls it once per ~30 K cycle
            // batch. Without this the emulator runs at host speed.
            _cpu.ClockSpeed = (float)CpuClockHz;
            _speedLimiter = new SpeedLimiter(_cpu);

            // Two WD1797 floppy drives, each a single-unit block controller
            // (floppy0 / floppy1). AddController wires each chip's StorageManager
            // callbacks; the chip pulls sectors by (controllerId, 0).
            AddController("floppy0", _floppy.GetController(0)!);
            AddController("floppy1", _floppy.GetController(1)!);

            // WD1010 hard-disk controller as a block device: AddController wires
            // its StorageManager read/write/isMounted callbacks; the chip pulls
            // sectors by (controllerId, unit) for its two drives (units 0-1).
            AddController("hdd0", _hdc);

            // Declare the floppy + hard-disk slots so the host UI can enumerate and attach images
            // through the standard IStorageMountable path (and the status-bar drive LEDs light from
            // the StorageManager block activity these controllers generate).
            RegisterStorageSlots();

            // Hand every clocked chip to the DeviceScheduler. Must come before Reset() so the
            // scheduler exists for the whole life of the machine.
            RegisterScheduledDevices();

            Reset();
        }

        /// <summary>
        /// Connects the inputs of the CTC as on the board.
        /// </summary>
        /// <remarks>
        /// Source: Kontiki-100 Teknisk Beskrivelse Rev. C, figure 3.1: a 2 MHz clock on the inputs of channels 0 and
        /// 1, the output of channel 0 on the input of channel 2, and the output of channel 2 on the input of channel
        /// 3. The outputs 0, 1 and 2 are also the bit clocks of the serial channels, which are not connected here.
        /// </remarks>
        /// <param name="ctc">
        /// The CTC.
        /// </param>
        private static void ConnectCtc(Z80CTC ctc)
        {
            const int clocksOf2MHz = 2; // of the 4 MHz clock
            ctc.ConnectClock(channel: 0, clocksOf2MHz);
            ctc.ConnectClock(channel: 1, clocksOf2MHz);
            ctc.ConnectOutput(from: 0, to: 2);
            ctc.ConnectOutput(from: 2, to: 3);
        }

        /// <summary>
        /// Register every clocked chip with the <see cref="MachineBase.DeviceScheduler"/> at its real rate.
        /// </summary>
        /// <remarks>
        /// One scheduler tick is one CPU cycle, because <c>EnableDeviceScheduler</c> is given the
        /// CPU clock and <c>Run</c> advances it with <c>ProcessTicks(cycles)</c>. A device
        /// registered at frequency F therefore fires once every <c>round(CpuClockHz / F)</c>
        /// cycles, which reproduces exactly what the old hand-ticks in <c>Run</c> did:
        ///
        ///  - CTC at the full CPU clock — was <c>_ctc.Tick(cycles)</c> once per instruction.
        ///  - Display at the full CPU clock — was a <c>for</c> loop calling <c>_display.Tick()</c>
        ///    once per cycle, so the beam must still walk one step per cycle.
        ///  - AY-3-8912 at CPU/2 = 2 MHz — was a manual divide-by-2 accumulator.
        ///
        /// The AY is the chip that shows why this matters: it declares its own native rate as
        /// <c>[Chip(Frequency = 2_000_000)]</c>, and had it been added through the MachineBuilder
        /// rather than <c>_bus.RegisterDevice</c>, the builder would have scheduled it from that
        /// attribute with no code here at all. Keeping the hand-tick as well would have
        /// double-driven it.
        /// </remarks>
        private void RegisterScheduledDevices()
        {
            EnableDeviceScheduler(CpuClockHz);

            RegisterDeviceByFrequency(_ctc, CpuClockHz, "Z80-CTC");
            RegisterDeviceByFrequency(_display, CpuClockHz, "TIKI-Display");
            RegisterDeviceByFrequency(_ay, CpuClockHz / 2.0, "AY-3-8912");

            // The floppy chips count in microseconds: a byte is 32 of them.
            RegisterDeviceByFrequency(_floppy.GetController(0)!, 1_000_000, "FD1797-0");
            RegisterDeviceByFrequency(_floppy.GetController(1)!, 1_000_000, "FD1797-1");
        }

        // ─── Public API ─────────────────────────────────────────────────────

        /// <inheritdoc/>
        public override void Reset()
        {
            _cpu.Reset();
            _bus.Reset();

            // Initial system register state — matches old Emulated.Machines Tiki100:
            // WriteSystem(0x1C, 0x00) which sets ROM enabled, GFX disabled,
            // drives deselected, motor off, and exercises the full ActivateDrive0/1
            // + diskMotor code path (creating both FDC controller instances).
            WriteSystemPort(0x1C, 0x00);

            // Load the PAL bootstrap helper data into main RAM at 0x0100 — the ROM
            // reads it during secondary boot. Preserves behaviour of the old machine.
            // The bytes are the 53LS140 PROM file of the "prom" slot; with no file nothing is
            // copied (the slot is then reported missing and the host does not start the machine).
            for (int i = 0; i < _prom.Length; i++)
                _bus.WriteMemory((uint)(0x0100 + i), _prom[i]);

            _cpu.Registers.PC = 0x0000;
            RunState = MachineRunState.Stopped;
        }

        /// <inheritdoc/>
        public override long Run(int maxInstructions) => RunScheduled(new BoardStep(this), maxInstructions);

        // One instruction, and the time it took for every chip. At a breakpoint no instruction runs: the CPU gives 0
        // cycles, so the chips stand still too.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void Step()
        {
            int cycles = _cpu.ExecuteOne();
            // One scheduler tick is one CPU cycle, so the CTC (4 MHz), the display beam (4 MHz) and the AY
            // (2 MHz) step at the rates registered in RegisterScheduledDevices, and nowhere else.
            DeviceScheduler?.ProcessTicks(cycles);
            _speedLimiter.Add(cycles);
        }

        // One turn of the shared run loop (MachineBase.RunScheduled).
        private readonly struct BoardStep : IScheduledCpuStep
        {
            private readonly Tiki100Machine _machine;

            public BoardStep(Tiki100Machine machine) => _machine = machine;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Execute() => _machine.Step();
        }

        /// <summary>Mount a hard-disk image as the selected drive (0 or 1) from a caller-owned <see cref="Stream"/>.  The host retains ownership — typically a <see cref="FileStream"/> opened read/write so sector writes persist.  TIKI-100 BIOS treats heads 0-1 as drive 0 and heads 2-3 as drive 1.</summary>
        public bool MountHardDisk(byte drive, Stream image)
        {
            if (image == null) return false;
            byte[] bytes;
            if (image is MemoryStream ms)
            {
                bytes = ms.ToArray();
            }
            else
            {
                using MemoryStream tmp = new MemoryStream();
                image.CopyTo(tmp);
                bytes = tmp.ToArray();
            }
            return StorageManager.MountFromData("hdd0", drive, $"hd{drive}", bytes, readOnly: false);
        }

        /// <summary>Mount a hard-disk image from a file path.  Opens the file as a read/write <see cref="FileStream"/> so guest writes persist back to disk.  Returns <c>false</c> if the file doesn't exist, the drive number is out of range, or the HDC rejects the attach.</summary>
        public bool MountHardDiskFile(byte drive, string path)
        {
            if (!File.Exists(path)) return false;
            // File-backed, persistent mount through the StorageManager backing
            // store — guest sector writes flush straight to the host file.
            return StorageManager.Mount("hdd0", drive, path, readOnly: false);
        }

        /// <summary>Insert a floppy image into the specified drive from a file path.  By default the image is opened as a read/write <see cref="FileStream"/> so guest writes persist — set <paramref name="copyToMemory"/>=true to run from an in-memory copy (writes discarded on exit, safer for shared disk images).  The WD17XX chip auto-identifies the on-disk format.</summary>
        public bool MountFloppy(byte drive, string fileName, bool copyToMemory = false, bool writeProtected = false)
        {
            if (!File.Exists(fileName)) return false;
            string id = "floppy" + drive.ToString(System.Globalization.CultureInfo.InvariantCulture);
            // copyToMemory → volatile in-memory (copy-on-write); otherwise a
            // persistent file-backed mount. Both go through the StorageManager
            // backing store; the FDC then reads/writes sectors via callbacks.
            if (!copyToMemory)
            {
                return DriveFile.Mount(StorageManager, id, 0, fileName, writeProtected,
                    isProtected => _floppy.InsertMounted(drive, isProtected), () => _floppy.GetController(drive)?.RemoveFloppy());
            }
            return StorageManager.MountFromData(id, 0, fileName, File.ReadAllBytes(fileName), readOnly: writeProtected)
                && _floppy.InsertMounted(drive, writeProtected);
        }

        // ─── Storage slots (host UI attach surface) ─────────────────────────

        /// <summary>
        /// Declares the floppy and hard-disk storage slots so a host UI can enumerate and attach
        /// images through <see cref="IStorageMountable"/>.
        /// </summary>
        /// <remarks>
        /// The two WD1797 floppy drives are exposed as one "floppy" slot with two units (unit N maps
        /// to controller <c>floppyN</c>); the WD1010 hard disk is one "hdd" slot with two units
        /// (mapped to controller <c>hdd0</c>, units 0-1). The mount handlers route to the same
        /// StorageManager + controller path the <c>--floppy</c> / <c>--hdd</c> CLI flags use, so disk
        /// reads/writes generate StorageManager block activity and the status-bar drive LEDs light.
        /// </remarks>
        private void RegisterStorageSlots()
        {
            Storage.RegisterSlot(
                new StorageSlotDescriptor("floppy", MachineMediaType.Disks, 2,
                    "TIKI-100 floppy drive", new[] { ".dsk", ".tiki", ".img" }),
                mountHandler: (unit, stream, name, readOnly) =>
                {
                    if (unit < 0 || unit > 1) return false;
                    byte[] bytes = ReadAllBytes(stream);
                    if (bytes.Length == 0) return false;
                    // Floppy drive N is its own single-unit controller "floppyN" (unit 0).
                    string id = "floppy" + unit.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    if (!StorageManager.MountFromData(id, 0, name ?? id, bytes, readOnly)) return false;
                    return _floppy.InsertMounted((byte)unit, readOnly);
                },
                mountFileHandler: (unit, path, readOnly) => MountFloppy((byte)unit, path, copyToMemory: false, readOnly),
                unmountHandler: unit =>
                {
                    if (unit < 0 || unit > 1) return false;
                    _floppy.GetController((byte)unit)?.RemoveFloppy();
                    string id = "floppy" + unit.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    return StorageManager.Unmount(id, 0);
                });
            Storage.SetMountNote("floppy", unit => DriveFile.WriteProtectNote(StorageManager, "floppy" + unit.ToString(System.Globalization.CultureInfo.InvariantCulture), 0));

            Storage.RegisterSlot(
                new StorageSlotDescriptor("hdd", MachineMediaType.HardDisks, 2,
                    "TIKI-100 hard disk", new[] { ".img", ".hdd" }),
                mountHandler: (unit, stream, name, readOnly) =>
                {
                    if (unit < 0 || unit > 1) return false;
                    byte[] bytes = ReadAllBytes(stream);
                    if (bytes.Length == 0) return false;
                    // Both HDD units live on the one "hdd0" controller (addressed by unit).
                    return StorageManager.MountFromData("hdd0", unit, name ?? ("hd" + unit), bytes, readOnly);
                },
                mountFileHandler: (unit, path, readOnly) =>
                    DriveFile.Mount(StorageManager, "hdd0", unit, path, readOnly, insert: null, remove: null),
                unmountHandler: unit =>
                {
                    if (unit < 0 || unit > 1) return false;
                    return StorageManager.Unmount("hdd0", unit);
                });
            Storage.SetMountNote("hdd", unit => DriveFile.WriteProtectNote(StorageManager, "hdd0", unit));
        }

        /// <summary>
        /// Reads a stream fully into a byte array (avoids a copy when it is already a MemoryStream).
        /// </summary>
        /// <param name="stream">
        /// The source stream.
        /// </param>
        /// <returns>
        /// The stream's bytes.
        /// </returns>
        private static byte[] ReadAllBytes(Stream stream)
        {
            if (stream is MemoryStream ms)
            {
                return ms.ToArray();
            }

            using MemoryStream copy = new MemoryStream();
            stream.CopyTo(copy);
            return copy.ToArray();
        }

        /// <summary>
        /// Apply command-line arguments. Recognised flags:
        /// <list type="bullet">
        ///   <item><description><c>--rom=default|v130|v135|v203w|hd|NAME</c> — select the boot ROM: the usual file (<c>default</c>), a version found in the ROM folder by its checksum, or a file <c>kontiki.NAME.rom</c>. A version that is not there leaves the ROM region empty and is reported missing. Use v130 for floppy-only boot.</description></item>
        ///   <item><description><c>--media PATH</c> — auto-mount conventional media layout from directory.</description></item>
        ///   <item><description><c>--floppy=N=file</c> — mount floppy image as drive N (read/write).</description></item>
        ///   <item><description><c>--floppy-ro=N=file</c> — mount floppy image as drive N (read-only, in-memory copy).</description></item>
        ///   <item><description><c>--hdd=N=file</c> — mount hard-disk image as drive N (read/write, FileStream).</description></item>
        ///   <item><description><c>--dir PATH</c> — base directory for subsequent relative --floppy/--hdd paths.</description></item>
        ///   <item><description><c>--trace-io</c> — log every FDC/HDC port access to stdout via the bus's IOPortAccessed event. Machine-internal debugging aid.</description></item>
        /// </list>
        /// </summary>
        public void ConfigureFromArgs(string[] args)
        {
            if (args == null) return;
            string? baseDir = null;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (_portConnections.TryConfigure(a)) continue;
                if (a.StartsWith("--rom=", StringComparison.Ordinal))
                {
                    // The names this option always took, then any other name as it is: "default"
                    // for the usual file, or a version named by its file (kontiki.NAME.rom). A
                    // name with no file is not turned into another ROM: LoadRoms reports it.
                    string romName = a.Substring("--rom=".Length).Trim().ToLowerInvariant();
                    string newVersion = romName switch
                    {
                        "v130" or "130" => RomVersionId(RomVariant.V130),
                        "v135" or "135" => RomVersionId(RomVariant.V135),
                        "v203w" or "203w" => RomVersionId(RomVariant.V203w),
                        "withhd" or "hd" => RomVersionId(RomVariant.WithHD),
                        _ => romName
                    };
                    if (!string.Equals(newVersion, _romVersion, StringComparison.OrdinalIgnoreCase))
                    {
                        // The ROM overlay keeps its one array; the new ROM is copied into it.
                        LoadRoms(newVersion);
                    }
                }
                else if (a == "--dir" && i + 1 < args.Length)
                {
                    baseDir = Path.GetFullPath(args[++i]);
                }
                else if (a == "--media" && i + 1 < args.Length)
                {
                    string mediaDir = Path.GetFullPath(args[++i]);
                    if (Directory.Exists(mediaDir))
                        AutoMountFromDirectory(mediaDir);
                }
                else if (a.StartsWith("--floppy=", StringComparison.Ordinal) ||
                         a.StartsWith("--floppy-ro=", StringComparison.Ordinal))
                {
                    bool readOnly = a.StartsWith("--floppy-ro=", StringComparison.Ordinal);
                    string flag = readOnly ? "--floppy-ro=" : "--floppy=";
                    string spec = a.Substring(flag.Length);
                    int eq = spec.IndexOf('=');
                    if (eq <= 0) continue;
                    byte drive = byte.Parse(spec.AsSpan(0, eq));
                    string path = StorageArgParser.SanitizePath(spec.Substring(eq + 1));
                    if (baseDir != null && !Path.IsPathRooted(path)) path = Path.Combine(baseDir, path);
                    if (File.Exists(path))
                    {
                        bool ok = MountFloppy(drive, path, copyToMemory: readOnly, writeProtected: readOnly);
                        Logger.Log($"[Tiki100] --floppy={drive}: {path} mounted={ok} readOnly={readOnly}", Logger.LogLevel.Machine);
                    }
                    else
                    {
                        Logger.Log($"[Tiki100] --floppy={drive}: file not found: {path}", Logger.LogLevel.Warning);
                    }
                }
                else if (a.StartsWith("--hdd=", StringComparison.Ordinal))
                {
                    string spec = a.Substring("--hdd=".Length);
                    int eq = spec.IndexOf('=');
                    if (eq <= 0) continue;
                    byte drive = byte.Parse(spec.AsSpan(0, eq));
                    string path = StorageArgParser.SanitizePath(spec.Substring(eq + 1));
                    if (baseDir != null && !Path.IsPathRooted(path)) path = Path.Combine(baseDir, path);
                    if (File.Exists(path))
                    {
                        bool ok = MountHardDiskFile(drive, path);
                        Logger.Log($"[Tiki100] --hdd={drive}: {path} mounted={ok}", Logger.LogLevel.Machine);
                    }
                    else
                    {
                        Logger.Log($"[Tiki100] --hdd={drive}: file not found: {path}", Logger.LogLevel.Warning);
                    }
                }
                else
                {
                    StorageArgParser.TryApply(this, args, ref i, ref baseDir);
                }
            }
        }

        /// <summary>Auto-mount the conventional TIKI-100 media layout from <paramref name="baseDir"/>:
        /// <list type="bullet">
        ///   <item><description><c>Disks/Disk0.dsk</c> → floppy drive 0</description></item>
        ///   <item><description><c>Disks/Disk1.dsk</c> → floppy drive 1</description></item>
        ///   <item><description><c>HardDisks/HD0.dsk</c> → hard-disk drive 0</description></item>
        ///   <item><description><c>HardDisks/HD1.dsk</c> → hard-disk drive 1</description></item>
        /// </list>
        /// Missing files are skipped silently.  Returns the number of drives actually mounted so the caller can log a summary.  Matches the directory convention declared by <c>MediaDirectoryAttribute</c> on this machine.</summary>
        public int AutoMountFromDirectory(string baseDir)
        {
            int mounted = 0;
            string disksDir = Path.Combine(baseDir, "Disks");
            string hddDir = Path.Combine(baseDir, "HardDisks");

            Logger.Log($"[Tiki100] AutoMount scanning disksDir={disksDir} hddDir={hddDir}", Logger.LogLevel.Machine);

            for (byte drive = 0; drive < 2; drive++)
            {
                string floppyPath = Path.Combine(disksDir, $"Disk{drive}.dsk");
                bool floppyExists = File.Exists(floppyPath);
                bool floppyOk = floppyExists && MountFloppy(drive, floppyPath);
                Logger.Log($"[Tiki100] Floppy drive {drive}: path={floppyPath} exists={floppyExists} mounted={floppyOk}", Logger.LogLevel.Machine);
                if (floppyOk) mounted++;

                string hddPath = Path.Combine(hddDir, $"HD{drive}.dsk");
                bool hddExists = File.Exists(hddPath);
                bool hddOk = false;
                if (hddExists)
                {
                    try
                    {
                        hddOk = MountHardDiskFile(drive, hddPath);
                    }
                    catch (Exception ex)
                    {
                        Logger.Log($"[Tiki100] HDD drive {drive} mount threw: {ex.GetType().Name}: {ex.Message}", Logger.LogLevel.Error);
                    }
                }
                Logger.Log($"[Tiki100] HDD drive {drive}: path={hddPath} exists={hddExists} mounted={hddOk}", Logger.LogLevel.Machine);
                if (hddOk) mounted++;
            }

            return mounted;
        }

        // ─── Bus + peripheral wiring ────────────────────────────────────────

        private static (SystemBus.SystemBus bus, TikiDisplay display) BuildComponents()
        {
            TikiDisplay display = new TikiDisplay(0x0000, 32 * 1024, "TIKI-Display");
            SystemBus.SystemBus bus = BuildBus(display);
            return (bus, display);
        }

        private static SystemBus.SystemBus BuildBus(TikiDisplay display)
        {
            // Memory layout — all declared in one fluent chain thanks to
            // ChipBuilder.Memory() bridging back to MemoryBuilder.
            //
            // Tier 0: KONTIKI ROM overlay at 0x0000..0x1FFF installed after
            //         Build() so the system-register handler can toggle it.
            // Tier 1: upper 32 KB RAM at 0x8000..0xFFFF on the fast path,
            //         never overlaid.
            // Tier 2 (memory-mapper priority order):
            //   1. TikiDisplay at 0x0000..0x7FFF — claims reads/writes when
            //      IsEnabled=true (GFX bit in system register).
            //   2. Lower 32 KB RAM at 0x0000..0x7FFF — useFastPath:false so
            //      the display-chip entry shadows it; otherwise VRAM writes
            //      silently land in RAM and the screen stays black (caught
            //      by Tiki100BootTests.Boot_WithoutDisks_GeneratesNonBlackFramebuffer).
            // Memory layout (matches the reference Emulated.Machines Tiki100Machine):
            //   Tier 0: ROM overlay at 0x0000-0x1FFF (installed after Build, toggleable).
            //   Tier 1: upper 32 KB RAM at 0x8000-0xFFFF (fast-path, never overlaid).
            //   Tier 2 (MemoryMapper, priority order):
            //     1. Display at 0x0000-0x7FFF (claims reads/writes when IsEnabled).
            //     2. Lower RAM at 0x0000-0x7FFF (always present, lowest priority).
            //
            // CRITICAL: Lower RAM MUST use useFastPath:false so the display-chip
            // mapper entry shadows it when GFX is enabled.  Putting lower RAM on
            // the fast path lets it silently swallow VRAM writes (observed
            // regression — Boot_WithoutDisks_GeneratesNonBlackFramebuffer caught
            // exactly this).
            return new MachineBuilder()
                .WithCpuType(CpuArchitecture.Z80)
                .Memory()
                    .Ram(0x8000, 0xFFFF, "Upper_RAM_32KB")
                    .Chip(display, "TIKI-Display")
                    .Memory()
                        .Ram(0x0000, 0x7FFF, "Lower_RAM_32KB", useFastPath: false)
                .Build();
        }

        private void InstallOverlays()
        {
            // ROM overlay — one 8 KB array for the life of the machine (_romOverlay). LoadRoms
            // copies the boot ROM file into it (ROM Manager pick / a file in the ROMs folder / the
            // version chosen with --rom=). There is no built-in ROM: with no file it stays empty.
            _bus.InstallOverlay(0x0000, 0x1FFF, _romOverlay, readOnly: true, "ROM", enabled: true);
            LoadRoms(_romVersion);

            // TikiDisplay was installed via MemoryBuilder.Chip() above, so it is
            // already part of the memory mapper.  It stays IsEnabled = false
            // until the GFX bit in the system register flips on, which changes
            // its response from "no claim" to "claim reads/writes in 0x0000..0x7FFF".
            _display.IsEnabled = false;
        }

        /// <summary>The boot-ROM overlay size (0x0000-0x1FFF = 8 KB).</summary>
        private const int RomRegionBytes = 0x2000;

        /// <summary>
        /// Gives the short name a boot ROM version of <see cref="RomVariant"/> has in the ROM
        /// version list (<see cref="MachineRomVariantAttribute"/>) and in the <c>--rom=</c> option.
        /// </summary>
        /// <param name="rom">The version.</param>
        /// <returns>The short name.</returns>
        private static string RomVersionId(RomVariant rom)
        {
            return rom switch
            {
                RomVariant.V130 => "v130",
                RomVariant.V135 => "v135",
                RomVariant.V203w => "v203w",
                RomVariant.WithHD => "hd",
                _ => throw new ArgumentOutOfRangeException(nameof(rom), rom, "Not a KONTIKI ROM version.")
            };
        }

        /// <summary>
        /// Looks the machine's ROMs up through the ROM lookup, puts the boot ROM into the overlay at
        /// 0x0000-0x1FFF, keeps the PROM bytes for <see cref="Reset"/>, and records the result as
        /// the machine's ROM report.
        /// </summary>
        /// <remarks>
        /// There is deliberately NO built-in ROM to fall back to. A ROM with no good file leaves its
        /// place empty (the overlay all zero, no PROM bytes) and is reported missing, so the host
        /// can tell the user which file to put where and does not start the machine.
        /// </remarks>
        /// <param name="version">
        /// The boot ROM version: <see cref="RomVariantCatalogue.DefaultChoice"/> for the slot's usual
        /// file, or a version's short name.
        /// </param>
        private void LoadRoms(string version)
        {
            System.Collections.Generic.IReadOnlyList<RomSlotResult> resolved = RomManager.Resolve(typeof(Tiki100Machine));
            RomSlotResult[] report = new RomSlotResult[resolved.Count];
            for (int i = 0; i < resolved.Count; i++)
            {
                RomSlotResult slot = resolved[i];
                if (string.Equals(slot.Slot, SystemRomSlot, StringComparison.OrdinalIgnoreCase))
                {
                    if (!string.Equals(version, RomVariantCatalogue.DefaultChoice, StringComparison.OrdinalIgnoreCase))
                    {
                        slot = FindRomVersion(slot, version);
                    }
                    slot = MapSystemRom(slot);
                }
                else if (string.Equals(slot.Slot, PromSlot, StringComparison.OrdinalIgnoreCase))
                {
                    slot = KeepProm(slot);
                }
                report[i] = slot;
            }

            _romVersion = version;
            SetRomReport(report);
        }

        /// <summary>
        /// Finds a chosen boot ROM version in the ROM folder (<see cref="RomVariantCatalogue"/>: by
        /// checksum whatever the file's name, or a file <c>kontiki.NAME.rom</c>).
        /// </summary>
        /// <param name="usual">The lookup's result for the slot's usual file.</param>
        /// <param name="version">The version's short name.</param>
        /// <returns>
        /// The slot's result for the report: the version's file and bytes, or "missing" with the
        /// catalogue's own words about which file was wanted and where it looked.
        /// </returns>
        private static RomSlotResult FindRomVersion(RomSlotResult usual, string version)
        {
            // The usual file can itself be the version asked for. The catalogue lists it once,
            // under "default", so it is looked at here first.
            System.Collections.Generic.IReadOnlyList<RomVariantChoice> present = RomVariantCatalogue.FindPresent(typeof(Tiki100Machine), SystemRomSlot);
            MachineRomVariantAttribute[] known = RomVariantCatalogue.KnownVariants(typeof(Tiki100Machine), SystemRomSlot);
            RomVariantChoice? choice = null;
            if (present.Count > 0 && present[0].Path != null)
            {
                for (int i = 0; i < known.Length; i++)
                {
                    if (string.Equals(known[i].Id, version, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(known[i].Sha1, present[0].Sha1, StringComparison.OrdinalIgnoreCase))
                    {
                        choice = present[0];
                    }
                }
            }

            if (choice == null)
            {
                try
                {
                    choice = RomVariantCatalogue.Find(typeof(Tiki100Machine), SystemRomSlot, version);
                }
                catch (ArgumentException ex)
                {
                    // The version is not in the ROM folder. This is not passed over: it becomes the
                    // slot's result in the ROM report, with the catalogue's message, and the ROM
                    // region is left empty (MapSystemRom).
                    return new RomSlotResult(usual.Slot, RomSlotState.Missing, usual.Required, usual.Description,
                        null, Array.Empty<byte>(), null, ex.Message);
                }
            }

            return new RomSlotResult(usual.Slot, RomSlotState.Resolved, usual.Required, usual.Description,
                choice.Path, choice.Data, RomManager.ComputeMd5(choice.Data),
                "Loaded " + Path.GetFileName(choice.Path) + " (" + choice.Data.Length + " bytes), boot ROM version " + version);
        }

        /// <summary>
        /// Copies a found boot ROM into the overlay at 0x0000-0x1FFF, or empties the overlay when
        /// there is no ROM that can be mapped.
        /// </summary>
        /// <remarks>
        /// The 16 KB HD monitor is taken too, and only its first 8 KB can be seen in the 8 KB
        /// region: that is what the machine always did with it, and that ROM does not work here yet.
        /// </remarks>
        /// <param name="slot">The slot's result so far.</param>
        /// <returns>
        /// The slot's result for the report: unchanged, or a size mismatch for a file picked by an
        /// override that is neither 8 KB nor 16 KB (the lookup takes an override as it is).
        /// </returns>
        private RomSlotResult MapSystemRom(RomSlotResult slot)
        {
            if (slot.IsSatisfied && (slot.Data.Length == RomRegionBytes || slot.Data.Length == HdMonitorBytes))
            {
                Array.Copy(slot.Data, _romOverlay, RomRegionBytes);
                Logger.Log($"[Tiki100] Using boot ROM {slot.ResolvedPath} ({slot.Data.Length / 1024} KB, {slot.State})", Logger.LogLevel.Machine);
                return slot;
            }

            Array.Clear(_romOverlay, 0, _romOverlay.Length);
            if (!slot.IsSatisfied)
            {
                return slot;
            }
            return new RomSlotResult(slot.Slot, RomSlotState.SizeMismatch, slot.Required, slot.Description,
                slot.ResolvedPath, Array.Empty<byte>(), slot.Md5,
                Path.GetFileName(slot.ResolvedPath) + " is " + slot.Data.Length + " bytes; the TIKI-100 boot ROM is "
                    + RomRegionBytes + " bytes (" + HdMonitorBytes + " for the HD monitor)");
        }

        /// <summary>
        /// Keeps the 53LS140 PROM bytes for <see cref="Reset"/>, or none when there is no good file.
        /// </summary>
        /// <param name="slot">The lookup's result for the PROM slot.</param>
        /// <returns>
        /// The slot's result for the report: unchanged, or a size mismatch for a file picked by an
        /// override that is not 256 bytes.
        /// </returns>
        private RomSlotResult KeepProm(RomSlotResult slot)
        {
            if (slot.IsSatisfied && slot.Data.Length == PromBytes)
            {
                _prom = slot.Data;
                return slot;
            }

            _prom = Array.Empty<byte>();
            if (!slot.IsSatisfied)
            {
                return slot;
            }
            return new RomSlotResult(slot.Slot, RomSlotState.SizeMismatch, slot.Required, slot.Description,
                slot.ResolvedPath, Array.Empty<byte>(), slot.Md5,
                Path.GetFileName(slot.ResolvedPath) + " is " + slot.Data.Length + " bytes; the 53LS140 PROM is " + PromBytes + " bytes");
        }

        private void InstallPeripherals()
        {
            _bus.AttachIODevice(new LambdaIOHandler(0x00, 0x03, ReadKeyboardPort, WriteKeyboardPort, "Keyboard", _ => _keyboard.PeekKeyboard()));
            _bus.AttachIODevice(_sio);
            // Parallel (0x08-0x0B) — Z80 PIO Centronics printer port. HLE capture:
            // Port A latches data, Port B bit 0 strobes it to the captured printer.
            _bus.AttachIODevice(new LambdaIOHandler(0x08, 0x0B, _centronics.Read, _centronics.Write, "Parallel/Centronics"));
            _bus.AttachIODevice(new LambdaIOHandler(0x0C, 0x0F, ReadVideoPort, WriteVideoPort, "VideoMode"));
            _bus.AttachIODevice(new LambdaIOHandler(0x10, 0x13, ReadFloppyPort, WriteFloppyPort, "FloppyDisk", port => _floppy.PeekRegister(port & 0x03)));
            _bus.AttachIODevice(new LambdaIOHandler(0x14, 0x17, ReadSoundPort, WriteSoundPort, "SoundPalette"));

            // CTC and AY are already IIODevice — attach them directly.
            _bus.AttachIODevice(_ctc);
            // AY attaches at 0x14..0x16 (three ports: address-latch, data-write, data-read).
            // Overlap with the palette+sound handler above is deliberate: WriteSoundPort
            // routes 0x14/0x15 to the display palette and 0x16/0x17 to the AY data path,
            // so AY is accessed via the lambda rather than direct bus dispatch.

            _bus.AttachIODevice(new Peripherals.TikiSystemPort(WriteSystemPort));
            _bus.AttachIODevice(new LambdaIOHandler(0x20, 0x23, ReadHdcDataPort, WriteHdcDataPort, "TikiData-HDC", PeekHdcDataPort));
            _bus.AttachIODevice(new LambdaIOHandler(0x24, 0x27, ReadHardDiskPort, WriteHardDiskPort, "Winchester"));
            // 8088 Expansion (0x7C-0x7F) — stub. Returns 0x00 on reads.
            _bus.AttachIODevice(new LambdaIOHandler(0x7C, 0x7F, _ => 0x00, (_, __) => { }, "Expansion8088-stub"));

            // Register devices accessed via lambda handlers for bus-level
            // lifecycle management (Reset). Devices attached directly via
            // AttachIODevice (_ctc, _sio) and AttachMemoryDevice (_display)
            // are already tracked by the bus mappers.
            _bus.RegisterDevice(_ay);
            _bus.RegisterDevice(_floppy);
            _bus.RegisterDevice(_hdc);
            _bus.RegisterDevice(_keyboard);
        }

        // ─── I/O port handlers ──────────────────────────────────────────────

        private byte ReadKeyboardPort(uint port) => _keyboard.ReadKeyboard();
        private void WriteKeyboardPort(uint port, byte value) => _keyboard.ResetKeyboard();

        private byte ReadVideoPort(uint port) => 0xFF;
        private void WriteVideoPort(uint port, byte value) => _display.SetVideoMode(value);


        private byte ReadFloppyPort(uint port)
        {
            switch (port & 0x03)
            {
                case 0x00: return _floppy.ReadControlData();
                case 0x01: return _floppy.ReadTrackData();
                case 0x02: return _floppy.ReadSectorData();
                case 0x03: return _floppy.ReadDataRegister();
            }
            return 0xFF;
        }

        private void WriteFloppyPort(uint port, byte value)
        {
            switch (port & 0x03)
            {
                case 0x00: _floppy.WriteControlData(value); break;
                case 0x01: _floppy.WriteTrackData(value); break;
                case 0x02: _floppy.WriteSectorData(value); break;
                case 0x03: _floppy.WriteDataRegister(value); break;
            }
        }

        private byte ReadSoundPort(uint port)
        {
            // 0x17 reads the AY data-latch; 0x14-0x16 are write-only on real HW.
            if ((port & 0x03) == 0x03) return _ay.Read(0x02);
            return 0xFF;
        }

        private void WriteSoundPort(uint port, byte value)
        {
            switch (port & 0x03)
            {
                case 0x00:
                case 0x01:
                    _display.WritePaletteRegister(value);
                    break;
                case 0x02:
                    _ay.Write(0x00, value);
                    break;
                case 0x03:
                    _ay.Write(0x01, value);
                    break;
            }
        }

        private void WriteSystemPort(uint port, byte value)
        {
            // System register layout:
            //   bit 0 = Drive Select 0
            //   bit 1 = Drive Select 1
            //   bit 2 = Page-all-RAM (1 = disable ROM overlay)
            //   bit 3 = GFX / VRAM enable (1 = map VRAM over lower 32 KB)
            //   bit 4 = Single density
            //   bit 5 = Grafikk LED (active low)
            //   bit 6 = Floppy motor
            //   bit 7 = Lock LED (active low)
            // Bits 5 to 7 as TIKO 4.01 uses them: it sets bit 6 before the first command to the floppy
            // controller, and clears bit 5 on GRAFIKK and bit 7 on LOCK.
            _floppy.ActivateDrive0((value & 0x01) != 0);
            _floppy.ActivateDrive1((value & 0x02) != 0);

            bool romEnabled = (value & 0x04) == 0;
            _bus.SetOverlayEnabled("ROM", romEnabled);

            _display.IsEnabled = (value & 0x08) != 0;

            _floppy.diskMotor((value & (byte)SystemRegister.FloppyMotor) != 0);
            _floppy.SetSingleDensity((value & (byte)SystemRegister.SingleDensity) != 0);

            _keyboard.SetIndicatorState(TikiKeyTops.GraphicsLampId, (value & (byte)SystemRegister.GrafikkLED) == 0);
            _keyboard.SetIndicatorState(TikiKeyTops.LockLampId, (value & (byte)SystemRegister.LockLED) == 0);
        }

        // TIKI-100 Winchester port layout (matching the reference Tiki100Machine
        // in Emulated.Machines — NOT the standard IDE 8-register layout):
        //   Write 0x24 → Track (low byte of cylinder)
        //   Write 0x25 → TrackHigh (high 2 bits of cylinder)
        //   Write 0x26 → SDH (sector / drive / head select)
        //   Write 0x27 → Command (triggers hdc.Execute() if the selected drive is mounted)
        //   Read  0x24 → Track (readback, used by BIOS probe to verify the chip is live)
        //   Read  0x27 → Status
        //   All other read offsets return 0xFF (bus pull-up — no register).
        //
        // The sector-data transfer path on real TIKI hardware is NOT register-based
        // here; data moves via a separate DMA channel. My earlier port layout wired
        // readNextByte / writeNextByte / SectorCount / Sector / error to 0x24-0x27
        // using `& 0x07`, which exposed bogus data to the BIOS probe and made it
        // bail out on drive detection.
        // TIKI-100 HDD uses TWO port ranges:
        //   0x20-0x23 = data/sector/error (TikiData — the BIOS probe writes Sector
        //               here and reads it back to verify the chip is present)
        //   0x24-0x27 = track/SDH/command/status (Winchester controller)
        // Missing ports 0x20-0x23 makes the BIOS reject the drive on every probe.

        private byte ReadHdcDataPort(uint port)
        {
            if (!SelectedDriveMounted()) return 0xFF;
            switch (port & 0x03)
            {
                case 0x00: return _hdc.readNextByte();
                case 0x01: return _hdc.ReadErrorRegister();
                case 0x02: return _hdc.NumSectors;
                case 0x03: return _hdc.Sector;
            }
            return 0x00;
        }

        // Port 0 takes a byte out of the sector when it is read; the others change nothing.
        private byte PeekHdcDataPort(uint port)
            => (port & 0x03) == 0x00 && SelectedDriveMounted() ? _hdc.PeekPort(_hdc.StartPort) : ReadHdcDataPort(port);

        private void WriteHdcDataPort(uint port, byte value)
        {
            switch (port & 0x03)
            {
                case 0x00: _hdc.writeNextByte(value); break;
                case 0x01: _hdc.WrPrecompCyl = value; break;
                case 0x02: _hdc.NumSectors = value; break;
                case 0x03: _hdc.Sector = value; break;
            }
        }

        private byte ReadHardDiskPort(uint port)
        {
            if (!SelectedDriveMounted()) return 0xFF;
            switch (port & 0x03)
            {
                case 0x00: return _hdc.Track;
                case 0x03: return _hdc.StatusRegister();
            }
            return 0xFF;
        }

        private void WriteHardDiskPort(uint port, byte value)
        {
            switch (port & 0x03)
            {
                case 0x00: _hdc.Track = value; break;
                case 0x01: _hdc.TrackHigh = value; break;
                case 0x02:
                    // Always update both the HDC and our shadow so the guest
                    // can switch drives at will; our gate uses the shadow to
                    // decide whether the NEW selection is mounted.
                    _hdc.SDH = value;
                    _sdhShadow = value;
                    break;
                case 0x03:
                    _hdc.Command = value;
                    // Skip Execute() when no drive is mounted at the currently-
                    // selected SDH slot — stops the BIOS probe from succeeding
                    // on an absent drive (matching the original Tiki100Machine
                    // comment on the gating rationale).
                    if (SelectedDriveMounted()) _hdc.Execute();
                    break;
            }
        }

        private bool SelectedDriveMounted()
        {
            int head = _sdhShadow & 0x07;
            int drive = head >= 2 ? 1 : 0;
            return StorageManager.IsMounted("hdd0", drive);
        }
    }
}
