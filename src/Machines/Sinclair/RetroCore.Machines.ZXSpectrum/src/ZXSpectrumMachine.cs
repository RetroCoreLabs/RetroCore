//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Abstractions.Storage;
using RetroCore.Chips.Base;
using RetroCore.Chips.GeneralInstruments;
using RetroCore.Chips.Nec.Floppy.UPD765;
using RetroCore.Chips.Sinclair;
using RetroCore.CPU.Z80;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Console;
using RetroCore.Machines.Base.Help;
using RetroCore.Machines.Base.Scheduler;
using RetroCore.Machines.ZXSpectrum.IO;
using RetroCore.Machines.ZXSpectrum.Joystick;
using RetroCore.Machines.ZXSpectrum.Keyboard;
using RetroCore.Machines.ZXSpectrum.Memory;
using RetroCore.Machines.ZXSpectrum.Rom;
using RetroCore.SystemBus;

namespace RetroCore.Machines.ZXSpectrum
{
    /// <summary>
    /// The Sinclair ZX Spectrum on the RetroCoreLabs NuGet stack.
    /// </summary>
    /// <remarks>
    /// One <c>[Machine]</c> class covers the whole family via the enum-variant
    /// pattern (see <see cref="ZXSpectrumVariant"/> / <see cref="ZXSpectrumConfig"/>).
    /// The default is the 48K — the model the legacy emulator boots and the
    /// banner-regression target.
    ///
    /// <para><b>48K memory map</b></para>
    ///  - $0000-$3FFF: 16 KB BASIC ROM (read-only overlay).
    ///  - $4000-$7FFF: 16 KB RAM owned by the ULA (the first 6912 bytes are the
    ///    screen bitmap + attributes; the rest is general RAM).
    ///  - $8000-$FFFF: 32 KB upper RAM; nothing on the 16K.
    ///
    /// <para><b>I/O</b></para>
    ///  - Port $FE (any even port): ULA — keyboard read, border colour, beeper.
    ///  - Port $1F: Kempston joystick (when not in Sinclair mode).
    ///
    /// Timing is driven by the ULA's 50 Hz IM 1 interrupt. The ULA and the Beeper step once
    /// per emulated T-state.
    ///
    /// <para><b>The ULA holds the processor back</b></para>
    /// While the ULA reads the picture memory it stops the clock of the Z80 whenever the Z80
    /// wants the same memory, and in some T-states of a port cycle. The Z80 tells the machine
    /// of every bus cycle before it begins (<see cref="IZ80BusClock"/>); the machine asks
    /// <see cref="UlaContention"/> how long the ULA holds the clock in that T-state of the frame,
    /// and hands the wait back to the Z80. So every later access of the instruction, and the ULA
    /// itself, is that much further. A port that no device
    /// answers reads what the ULA has on the data bus at that moment (<see cref="FloatingBusPort"/>).
    /// Sources: Sinclair Wiki, "Contended memory" (which T-state of which cycle can be held, for
    /// the ULA of the 48K and the 128K), "Contended I/O" and "Floating bus",
    /// https://sinclair.wiki.zxnet.co.uk/wiki/Contended_memory, .../Contended_I/O, .../Floating_bus.
    /// </remarks>
    [Machine(
        Id = "zxspectrum",
        CpuClockHz = 3_500_000,
        DisplayName = "ZX Spectrum",
        FolderName = "ZXSpectrum",
        WindowTitle = "ZX Spectrum Emulator",
        Description = "Sinclair ZX Spectrum (Z80, ULA video). Variants: 16K, 48K, ZX Spectrum+, 128K (Toastrack), +2, +2A, +3.",
        Family = "Z80",
        Vendor = "Sinclair Research",
        ScreenWidth = 296,    // 256 + 20 + 20
        ScreenHeight = 232,   // 192 + 20 + 20
        XFactor = 3,
        YFactor = 3,
        Tags = new[] { "micro", "z80", "home-computer", "british", "sinclair", "1982" })]
    [MediaDirectory(MachineMediaType.Tapes, "Tapes", "Cassette tape files (.tap, .tzx, .pzx, .csw)")]
    [MediaDirectory(MachineMediaType.Programs, "Programs", "Saved games (.sna, .z80, .szx)")]
    [MediaDirectory(MachineMediaType.SaveStates, "SaveStates", "Save state files")]
    [MediaDirectory(MachineMediaType.Screenshots, "Screenshots", "Screenshot files")]
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "ZX Spectrum ROM images (48.rom; 128-0.rom editor + 128-1.rom 48-BASIC for the 128; plus2-0.rom + plus2-1.rom for the +2; plus3-41-0.rom to plus3-41-3.rom or plus3-40-0.rom to plus3-40-3.rom for the +2A and the +3)")]
    // ALL ROMs are loaded from disk — nothing is embedded in the assembly. The 48K
    // and Spectrum+ boot from the 48K image (system48). The 128 pages two 16 KB
    // ROMs into $0000-$3FFF (selected by $7FFD bit 4): ROM 0 = the editor/menu ROM
    // (editor128), ROM 1 = the 128's own 48-BASIC ROM (basic128). The 128's ROM 1
    // is NOT the plain 48K image — it is a modified ROM the editor cross-calls via
    // RST $28, so substituting the 48K image makes the 128 boot 48 BASIC instead of
    // its menu. Slots are Required=false so a machine still constructs when a file
    // is missing (it then boots degraded / black), and the host surfaces the gap.
    [MachineRom("system48", Required = false,
        Description = "ZX Spectrum 48K BASIC ROM (16 KB). Boots the 48K and Spectrum+; also the ROM-1 fallback on the 128.",
        Files = new[] { "48.rom", "48k.rom", "spectrum.rom", "48-english.rom" },
        Sizes = new[] { 0x4000 },
        Md5 = new[] { "4c42a2f075212361c3117015b107ff68" })]
    [MachineRom("editor128", Required = false,
        Description = "ZX Spectrum 128 ROM 0 — the 128K editor/menu ROM (16 KB). Boots the 128 menu, 128 BASIC editor, AY PLAY routines, and RAM disk.",
        Files = new[] { "128-0.rom", "128-english-0.rom", "zxs128_0.rom" },
        Sizes = new[] { 0x4000 },
        Md5 = new[] { "b4d2692115a9f2924df92a3cbfb358fb" })]
    [MachineRom("basic128", Required = false,
        Description = "ZX Spectrum 128 ROM 1 — the 128's own modified 48-BASIC ROM (16 KB). REQUIRED for the 128 menu; NOT interchangeable with the plain 48K image.",
        Files = new[] { "128-1.rom", "128-english-1.rom", "zxs128_1.rom" },
        Sizes = new[] { 0x4000 },
        Md5 = new[] { "6e09e5d3c4aef166601669feaaadc01c" })]
    // User-configurable runtime option (inherited by every ZX variant subclass),
    // surfaced by the generic config window + machine.info. Mirrors the --joystick=
    // switch parsed in ConfigureFromArgs.
    [MachineOption(Tab = MachineOptionTab.Controllers, Name = "joystick", Default = "kempston",
        Values = JoystickOptionValues, ValueLabels = JoystickOptionLabels, ValueDescriptions = JoystickOptionDescriptions,
        Description = "The joystick interface plugged into the computer. It can be changed while the computer runs.")]
    // NOT sealed: each bootable variant (16K, Spectrum+, 128, +2, +2A, +3) is exposed to the host
    // catalogue as a thin [Machine]-decorated subclass with a no-arg ctor — the
    // CoCo / Apple II family pattern. See ZXSpectrumVariants.cs. The host attaches
    // machines via Activator.CreateInstance, so every catalogue card needs its own
    // concrete type. This base class is itself the 48K catalogue entry.
    [MachineHelp("Spectrum")]
    public partial class ZXSpectrumMachine : MachineBase,
        IGraphicsMachine, IAudioMachine, IInputMachine, IMatrixKeyboardMachine, IVirtualKeyboardMachine, IConfigurableMachine, IProgramLoadable,
        IScreenTextMachine
    {
        private readonly ZXSpectrumConfig _config;
        private readonly SystemBus.SystemBus _bus;
        private readonly CpuZ80 _cpu;
        private readonly SpeedLimiter _speedLimiter;
        private readonly Ula _ula;
        private readonly UlaContention _contention;
        private readonly Beeper _beeper;
        private readonly SoundMixer _soundMixer;
        private readonly ZXSpectrumKeyboard _keyboard;
        private readonly ZXSpectrumJoystick _joystick;

        // The 48 BASIC ROM image (ROM 1 on a 128K), whose character set at $3D00 is what PRINT
        // draws with while CHARS points into the ROM. Read only by ReadScreenText; empty when the
        // ROM is missing.
        private readonly byte[] _basicRom;

        // The controller ports of each interface; only the plugged-in interface's ports are listed.
        private readonly ControllerPort _kempstonPort;
        private readonly ControllerPort _sinclairPort1;
        private readonly ControllerPort _sinclairPort2;
        private readonly ControllerPort _cursorPort;

        /// <summary>
        /// The joystick setting's values.
        /// </summary>
        internal const string JoystickOptionValues = "kempston|sinclair|cursor";

        /// <summary>
        /// The joystick setting's names, as shown in the settings.
        /// </summary>
        internal const string JoystickOptionLabels =
            "kempston=Kempston interface|sinclair=ZX Interface 2 (two joysticks)|cursor=Cursor joystick interface";

        /// <summary>
        /// The joystick setting's names on a +2A and a +3, which have two joystick sockets in the case.
        /// </summary>
        internal const string OwnSocketsJoystickOptionLabels =
            "kempston=Kempston interface|sinclair=The two joystick sockets of the computer|cursor=Cursor joystick interface";

        /// <summary>
        /// What each joystick setting plugs in.
        /// </summary>
        internal const string JoystickOptionDescriptions =
            "kempston=One joystick read on I/O port 31 (Kempston Micro Electronics); most games offer it." +
            "|sinclair=Two joysticks read as keys: joystick 1 as 6 7 8 9 0 (left, right, down, up, fire), joystick 2 as 1 2 3 4 5. The sockets of the +2 work the same way." +
            "|cursor=One joystick read as the cursor keys 5 6 7 8 (left, down, up, right) and 0 for fire.";

        // 128K-only — null on 48K-class machines.
        private readonly AY38910? _ay;
        private readonly Ay128PortAdapter? _ayPorts;
        private readonly Spectrum128PagingPort? _paging;
        private readonly PagedRamWindow? _pagedC000;
        private readonly byte[][]? _banks;

        // +2A and +3 only: the second paging port $1FFD, the printer port $0FFD, and one window for each quarter of
        // the address space, because their maps of RAM only put a bank at $0000, $4000 and $8000 too.
        private readonly SpectrumPlus3PagingPort? _paging3;
        private readonly SpectrumPlus3PrinterPort? _printerPort;
        private readonly PagedRamWindow[]? _windows;

        // What the paging ports ask for now: the fields of $7FFD, and bits 0 to 2 of $1FFD (the memory map; they
        // stay as they are once bit 5 of $7FFD has locked the paging).
        private int _ramBank;
        private bool _screenBank7;
        private bool _rom1;
        private int _map1FFD;

        // One bit for each quarter of the address space ($0000, $4000, $8000, $C000): set when the memory there is
        // memory the ULA or the gate array holds the processor for. Worked out anew at every change of the paging.
        private int _heldQuarters = HeldQuarterOfTheUla;

        // The 16 KB at $4000, the only held memory of a machine without paging.
        private const int HeldQuarterOfTheUla = 0b0010;

        // The names of the four ROM overlays of a +2A and a +3.
        private static readonly string[] s_plus3RomNames = { "ROM0", "ROM1", "ROM2", "ROM3" };
        // (The former _ayCycleAccumulator lived here — a manual divide-by-2 stepping the AY
        // from inside Run. The DeviceScheduler now does it by registering the AY at
        // ClockHz / 2, so the accumulator has no remaining reader.)

        /// <summary>
        /// The storage slot id of the cassette, as the Storage window and the <c>media.*</c>
        /// commands name it.
        /// </summary>
        public const string TapeSlotId = "tape";

        // ── Construction ────────────────────────────────────────────────────

        /// <summary>
        /// Default = 48K (the model the legacy emulator boots and the banner-regression target).
        /// </summary>
        public ZXSpectrumMachine() : this("48k") { }

        /// <summary>
        /// Construct from a config-id string (<c>48k</c>, <c>+</c>, <c>128k</c>, …). See <see cref="ZXSpectrumConfig.ValidConfigIds"/>.
        /// </summary>
        /// <param name="configId">
        /// The config id of the model.
        /// </param>
        public ZXSpectrumMachine(string configId)
            : this(ZXSpectrumConfig.ForVariant(ZXSpectrumConfig.ParseConfigId(configId)))
        {
        }

        /// <summary>
        /// Construct a specific hardware variant.
        /// </summary>
        /// <param name="variant">
        /// The model to build.
        /// </param>
        public ZXSpectrumMachine(ZXSpectrumVariant variant)
            : this(ZXSpectrumConfig.ForVariant(variant))
        {
        }

        private ZXSpectrumMachine(ZXSpectrumConfig cfg)
            : this(BuildComponents(cfg), cfg)
        {
        }

        private ZXSpectrumMachine(Components c, ZXSpectrumConfig cfg)
            : base(c.Bus, new CpuZ80(c.Bus))
        {
            _config = cfg;
            _bus = c.Bus;
            _cpu = (CpuZ80)Cpu;
            _ula = c.Ula;
            _contention = new UlaContention(
                cfg.HasPlus3Paging ? UlaVariant.GateArray40077 : cfg.IsAtLeast128K ? UlaVariant.Ula128K : UlaVariant.Ula48K);
            _pagedC000 = c.Paged;
            _banks = c.Banks;
            _windows = c.Windows;

            // 128K resolves its ROM 0/ROM 1 slots from disk; record the report so
            // the host can surface a missing / mismatched ROM 0. The 48K models
            // embed their ROM and never produce a report (c.RomReport == null).
            if (c.RomReport != null)
                SetRomReport(c.RomReport);

            // The ROM holding the character set PRINT uses: ROM 1 (the machine's own 48 BASIC) on a
            // 128 and a +2, ROM 3 (48 BASIC) on a +2A and a +3, the only ROM on a 16K and a 48K.
            byte[]? basicRom = null;
            if (c.RomReport != null)
            {
                if (cfg.BasicRomSlot != null) basicRom = FindRom(c.RomReport, cfg.BasicRomSlot);
                basicRom ??= FindRom(c.RomReport, "system48");
            }
            _basicRom = basicRom ?? Array.Empty<byte>();

            _cpu.ClockSpeed = cfg.ClockHz;
            _speedLimiter = new SpeedLimiter(_cpu);

            // ── Sound: the 1-bit beeper is present on every model. ──
            _beeper = new Beeper("Beeper");
            _beeper.Initialize((int)cfg.ClockHz, 44100, 0.25f);
            _soundMixer = new SoundMixer(sampleRate: 44100, bufferSize: 512);
            _soundMixer.AddChip(_beeper);

            // ── Input ──
            _keyboard = new ZXSpectrumKeyboard();
            // A +2/+2A/+3 has the two Interface 2 sockets built in (+2 manual, page 197; +3 manual,
            // chapter 10); the others start with a Kempston.
            _joystick = new ZXSpectrumJoystick(
                cfg.HasJoystickSockets ? ZXSpectrumJoystickInterface.Sinclair : ZXSpectrumJoystickInterface.Kempston, _keyboard);

            // ── ULA wiring (named delegates, no EventArgs) ──
            _ula.OnKeyboardScan = rowSelect => _keyboard.ReadRows(rowSelect);
            _ula.OnKeyboardPeek = rowSelect => _keyboard.PeekRows(rowSelect);   // debug-safe (no queue advance)
            // 50 Hz IM 1. The ULA holds the line for a short time only; a program with interrupts off then misses it.
            _ula.OnInterruptRaised += () => _cpu.SetIntLine(active: true);
            _ula.OnInterruptEnded += () => _cpu.SetIntLine(active: false);
            _ula.OnBeeperBitsChanged += (ear, mic) => _beeper.SetOutput(ear, mic); // bit 4 = loudspeaker, bit 3 = cassette output; both are on one pin of the ULA

            // ── 128K: AY-3-8912 + $7FFD paging. ──
            if (cfg.IsAtLeast128K && _pagedC000 != null && _banks != null)
            {
                _ay = new AY38910(0xFFFD, "AY-3-8912", cfg.ClockHz, 44100, 0.5f, AY38910ChipType.AY38912);
                // The 128 has a resistor from each output of the sound chip to transistor TR15 (R139 to R143), and its
                // sound goes to the television, not to a loudspeaker in the case (service manual of the 128, pages 1.13, 1.17).
                // The +2 is wired the same way: a resistor from each of the outputs A, B and C (R50, R51, R49) to
                // transistor TR6, and "Output via TV or Audio socket" ("Spectrum +2 Service Manual", Amstrad, circuit
                // diagram on page 6 and page 2).
                // ASSUMPTION for the +2A and the +3: wired as the +2. Their service manual says "Three voices" and the
                // FAQ "the same ... sound chip"; the resistors were not read in their circuit diagram.
                _ay.OutputWiring = AY38910OutputWiring.OwnResistors;
                _beeper.Circuit = BeeperCircuit.Television;
                _soundMixer.AddChip(_ay);
                _ayPorts = new Ay128PortAdapter(_ay);

                _paging = new Spectrum128PagingPort();
                _paging.OnPagingWrite += ApplyPaging;
                // "Reading from 0x7ffd produces no special results: floating bus values will be returned as
                // would be returned from any other port not attached to any hardware" (comp.sys.sinclair FAQ,
                // "128K ZX Spectrum", https://worldofspectrum.org/faq/reference/128kreference.htm).
                _paging.OnRead = ReadFloatingBus;

                // Odd-port devices first (parity keeps them clear of the even ULA ports).
                _bus.AttachIODevice(_paging);    // $7FFD
                _bus.AttachIODevice(_ayPorts);   // $FFFD / $BFFD

                if (cfg.HasPlus3Paging)
                {
                    // "The +3 also uses I/O port 1FFDh for some ROM and RAM switching"; "0FFDh ... printer"
                    // ("ZX Spectrum +3" manual, chapter 8, parts 24 and 23). Their addresses have A15 and A14 low, so
                    // they are clear of $7FFD (A14 high) and of the sound chip (A15 high).
                    _paging3 = new SpectrumPlus3PagingPort();
                    _paging3.OnWrite += ApplyPort1FFD;
                    _printerPort = new SpectrumPlus3PrinterPort();
                    _bus.AttachIODevice(_paging3);       // $1FFD
                    _bus.AttachIODevice(_printerPort);   // $0FFD
                    if (cfg.HasDiskDrive) BuildDiskController();
                }
            }

            // ── I/O: register the specific odd-port devices first, then the ULA
            //    (which claims every even port). The mapper picks the first device
            //    whose IsMappedPort matches, and parity already separates them. ──
            _bus.AttachIODevice(_joystick);   // Kempston port $1F (odd)
            _bus.AttachIODevice(_ula);        // ULA port $FE (even)
            // Last, so it gets the reads that no device above answers.
            _bus.AttachIODevice(new FloatingBusPort(_ula));

            // ── The joystick sockets, through the shared controller code: the plugged-in
            //    interface's sockets are listed (CollectControllerPorts). ──
            _kempstonPort = new ControllerPort(KempstonPort, 0, OnFirstJoystickChanged);
            _sinclairPort1 = new ControllerPort(Sinclair1Port, 0, OnFirstJoystickChanged);
            _sinclairPort2 = new ControllerPort(Sinclair2Port, 1, OnSecondJoystickChanged);
            _cursorPort = new ControllerPort(CursorPort, 0, OnFirstJoystickChanged);

            // The cassette: its byte stream, its storage slot and the recorder for SAVE (ZXSpectrumMachine.Files.cs).
            SetUpTapeAndFiles();
            SetUpDiskDrives();

            // Hand every clocked chip to the DeviceScheduler. Must precede Reset().
            RegisterScheduledDevices();

            Reset();
        }

        /// <summary>
        /// Gets the Kempston interface's socket as a controller port.
        /// </summary>
        public static ControllerPortInfo KempstonPort { get; } =
            new ControllerPortInfo("kempston", "Kempston joystick", ControllerPortKind.Switches, fireButtons: 1);

        /// <summary>
        /// Gets ZX Interface 2 joystick 1 (the keys 6 to 0) as a controller port.
        /// </summary>
        public static ControllerPortInfo Sinclair1Port { get; } =
            new ControllerPortInfo("sinclair1", "Interface 2 joystick 1 (keys 6-0)", ControllerPortKind.Switches, fireButtons: 1);

        /// <summary>
        /// Gets ZX Interface 2 joystick 2 (the keys 1 to 5) as a controller port.
        /// </summary>
        public static ControllerPortInfo Sinclair2Port { get; } =
            new ControllerPortInfo("sinclair2", "Interface 2 joystick 2 (keys 1-5)", ControllerPortKind.Switches, fireButtons: 1);

        /// <summary>
        /// Gets the cursor interface's socket (the keys 5 to 8 and 0) as a controller port.
        /// </summary>
        public static ControllerPortInfo CursorPort { get; } =
            new ControllerPortInfo("cursor", "Cursor joystick (keys 5-8, 0)", ControllerPortKind.Switches, fireButtons: 1);

        /// <summary>
        /// Plugs in a joystick interface: the old one lets go of its switches and the controller
        /// ports change to the new one's sockets.
        /// </summary>
        /// <param name="joystickInterface">
        /// The interface to plug in.
        /// </param>
        public void SetJoystickInterface(ZXSpectrumJoystickInterface joystickInterface)
        {
            if (joystickInterface == _joystick.Interface) return;
            _joystick.Interface = joystickInterface;
            ControllerPorts.Changed();
        }

        /// <summary>
        /// Adds the controller ports of the joystick interface plugged in now: one for a Kempston
        /// or a cursor interface, two for a ZX Interface 2.
        /// </summary>
        /// <param name="into">
        /// The list the ports are added to.
        /// </param>
        protected override void CollectControllerPorts(List<ControllerPort> into)
        {
            base.CollectControllerPorts(into);
            switch (_joystick.Interface)
            {
                case ZXSpectrumJoystickInterface.Kempston:
                    into.Add(_kempstonPort);
                    break;
                case ZXSpectrumJoystickInterface.Sinclair:
                    into.Add(_sinclairPort1);
                    into.Add(_sinclairPort2);
                    break;
                case ZXSpectrumJoystickInterface.Cursor:
                    into.Add(_cursorPort);
                    break;
                default:
                    throw new InvalidOperationException("unknown joystick interface " + _joystick.Interface);
            }
        }

        // The --joystick= value as an interface; an unknown value is an error.
        private static ZXSpectrumJoystickInterface ParseJoystickInterface(string value)
        {
            if (string.Equals(value, "kempston", StringComparison.OrdinalIgnoreCase)) return ZXSpectrumJoystickInterface.Kempston;
            if (string.Equals(value, "sinclair", StringComparison.OrdinalIgnoreCase)) return ZXSpectrumJoystickInterface.Sinclair;
            if (string.Equals(value, "cursor", StringComparison.OrdinalIgnoreCase)) return ZXSpectrumJoystickInterface.Cursor;
            throw new ArgumentException($"joystick must be kempston, sinclair or cursor, not '{value}'.", nameof(value));
        }

        // The Kempston or cursor socket, or Interface 2 joystick 1, changed.
        private void OnFirstJoystickChanged(ControllerPort port)
        {
            _joystick.Set(0, port.State);
        }

        // Interface 2 joystick 2 changed.
        private void OnSecondJoystickChanged(ControllerPort port)
        {
            _joystick.Set(1, port.State);
        }

        /// <summary>
        /// Register every clocked chip with the <see cref="MachineBase.DeviceScheduler"/>.
        /// </summary>
        /// <remarks>
        /// One scheduler tick is one Z80 T-state: the scheduler is enabled at the CPU clock,
        /// and the Z80 advances it through <see cref="UlaClock"/>, with the T-states of its bus
        /// cycles and the waits among them. That reproduces the
        /// hand-ticks this replaces exactly — the ULA and beeper stepped once per T-state
        /// inside a <c>for</c> loop, and the AY off a manual divide-by-2 accumulator.
        ///
        /// ORDER MATTERS HERE and is the reason the tape is not registered in this method.
        /// The scheduler fires due devices in registration order, and the old loop ran
        /// ULA, then beeper, then the tape's EAR update — so the EAR level a tape pulse
        /// produces is not seen by the ULA until the FOLLOWING T-state. The part that carries
        /// the tape level to the EAR input is registered when the first tape goes in
        /// (ConnectTapeFeed), so it lands after these two, preserving that one-tick lag. Get this backwards and the
        /// ROM loader — which times pulse EDGES in a tight loop — mis-detects pilot/sync.
        /// </remarks>
        private void RegisterScheduledDevices()
        {
            EnableDeviceScheduler(_config.ClockHz);

            RegisterDeviceByFrequency(_ula, _config.ClockHz, "ULA");
            RegisterDeviceByFrequency(_beeper, _config.ClockHz, "Beeper");

            // 128 and +2 — the AY-3-8912 runs at CPU/2: "The basic clock frequency of the circuit is 1.7734 MHz"
            // ("ZX Spectrum +2" manual, Amstrad 1986, page 166).
            if (_ay != null)
            {
                RegisterDeviceByFrequency(_ay, _config.ClockHz / 2.0, "AY-3-8912");
            }

            // +3: the disk controller counts microseconds (one Clock is one microsecond), and sleeps between the
            // things it times.
            if (_fdc != null)
            {
                RegisterDeviceByFrequency(_fdc, UPD765FDC.ClockHz, "uPD765A");
            }

            // From here on the Z80 gives the chips their T-states itself, cycle by cycle.
            _cpu.AttachBusClock(new UlaClock(this, DeviceScheduler!));
        }

        // What a port reads that no device answers.
        private byte ReadFloatingBus() => _ula.FloatingBus;

        // Apply a 128K $7FFD paging write: select the $C000 RAM bank, point the
        // ULA at the active screen bank (5 or shadow 7), and swap the ROM overlay.
        private void ApplyPaging(int ramBank, bool screenBank7, bool rom1, bool lockPaging)
        {
            _ramBank = ramBank;
            _screenBank7 = screenBank7;
            _rom1 = rom1;
            ApplyMemoryMap();
        }

        // A write to port $1FFD of a +2A or a +3.
        private void ApplyPort1FFD(byte value)
        {
            // "D3 - Disk motor": the paging lock does not hold this bit ("ZX Spectrum +3" manual, chapter 8, part
            // 24, names bits 0 to 2 as the paging bits).
            SetDiskMotor((value & DiskMotorBit) != 0);

            // "D5 is a safety feature - once this bit has been set, no further paging operations will work" ("ZX
            // Spectrum +3" manual, chapter 8, part 24), so bits 0 to 2 stay as they are after the lock.
            if (_paging != null && !_paging.IsLocked)
            {
                _map1FFD = value & 0x07;
                ApplyMemoryMap();
            }
        }

        // Puts the memory map in place that the paging ports ask for, and notes which quarters of the address space
        // now hold memory the ULA or the gate array holds the processor for.
        private void ApplyMemoryMap()
        {
            if (_banks == null) return;

            // "D3 switches screens" ($7FFD); the memory maps do not change which bank is shown.
            _ula.SetScreenSource(_screenBank7 ? _banks[7] : _banks[5], 0);

            if (_windows == null)
            {
                // 128 and +2: bank 5 at $4000, bank 2 at $8000, the chosen bank at $C000, one of two ROMs at $0000.
                _pagedC000?.SelectBank(_ramBank);
                _bus.SetOverlayEnabled("ROM1", _rom1);
                _bus.SetOverlayEnabled("ROM0", !_rom1);
                _heldQuarters = HeldQuarterOfTheUla | (_contention.IsContendedBank(_ramBank) ? 0b1000 : 0);
                return;
            }

            // +2A and +3 ("ZX Spectrum +3" manual, chapter 8, part 24). Bit 0 of $1FFD clear: as the 128, with the
            // ROM number made of bit 2 of $1FFD (high) and bit 4 of $7FFD (low). Bit 0 set: RAM in all four quarters,
            // the map picked by bits 2 and 1.
            bool ramOnly = (_map1FFD & 0x01) != 0;
            int rom = ((_map1FFD & 0x04) >> 1) | (_rom1 ? 1 : 0);
            int held = 0;
            for (int quarter = 0; quarter < 4; quarter++)
            {
                int bank;
                if (ramOnly) bank = Snapshot.SpectrumSnapshot.RamOnlyBank(_map1FFD, quarter);
                else if (quarter == 0) continue;   // a ROM is there
                else bank = quarter == 1 ? 5 : quarter == 2 ? 2 : _ramBank;

                _windows[quarter].SelectBank(bank);
                if (_contention.IsContendedBank(bank)) held |= 1 << quarter;
            }
            for (int n = 0; n < s_plus3RomNames.Length; n++)
            {
                _bus.SetOverlayEnabled(s_plus3RomNames[n], !ramOnly && n == rom);
            }
            _heldQuarters = held;
        }

        private static Components BuildComponents(ZXSpectrumConfig cfg)
        {
            // Resolve every ROM slot from disk (ROOT/Machines/ZXSpectrum/ROMs) — no
            // ROM is embedded. RomManager verifies filename + size + MD5. A missing
            // slot yields a zero-filled 16 KB image (the machine constructs but boots
            // black) and the report surfaces the gap to the host.
            IReadOnlyList<RomSlotResult> report = RomManager.Resolve(RomMachineType(cfg.Variant));
            byte[] rom48 = FindRom(report, "system48") ?? new byte[0x4000];

            if (cfg.HasPlus3Paging)
            {
                // The gate array of the +2A and the +3 (IC1, Amstrad 40077) has the times of the ULA of the 128 and its
                // own rules for holding the processor (comp.sys.sinclair FAQ, "128K ZX Spectrum Reference", section
                // "ZX Spectrum +2A / +3").
                Ula gateArray = new Ula(UlaVariant.GateArray40077);
                byte[][] banks3 = new byte[8][];
                for (int i = 0; i < 8; i++) banks3[i] = new byte[0x4000];
                banks3[5] = gateArray.ScreenRam;   // bank 5 is the memory the gate array shows
                PagedRamWindow[] windows = new PagedRamWindow[4];
                windows[0] = new PagedRamWindow(0x0000, banks3, 0, "Paged_0000");
                windows[1] = new PagedRamWindow(0x4000, banks3, 5, "Paged_4000");
                windows[2] = new PagedRamWindow(0x8000, banks3, 2, "Paged_8000");
                windows[3] = new PagedRamWindow(0xC000, banks3, 0, "Paged_C000");

                // Four ROMs of 16 KB: "ROM 0: 128k editor, menu system and self-test program, ROM 1: 128k syntax
                // checker, ROM 2: +3DOS, ROM 3: 48 BASIC" (the FAQ section named above). The 48K ROM stands in for a
                // missing one, as on the 128; the machine then does not reach its menu.
                string[] slots = cfg.Plus3RomSlots!;
                byte[][] roms = new byte[slots.Length][];
                for (int n = 0; n < slots.Length; n++) roms[n] = FindRom(report, slots[n]) ?? rom48;

                SystemBus.SystemBus bus3 = BuildBusPlus3(gateArray, windows, roms);
                return new Components(bus3, gateArray, windows[3], banks3, report, windows);
            }

            if (cfg.IsAtLeast128K)
            {
                // The 128 and the +2 have one timing (comp.sys.sinclair FAQ, "128K ZX Spectrum Reference", section
                // "The ZX Spectrum 128K / +2": 228 T-states a line, 311 lines, 70908 T-states a frame).
                Ula ula128 = new Ula(UlaVariant.Ula128K);
                byte[][] banks = new byte[8][];
                for (int i = 0; i < 8; i++) banks[i] = new byte[0x4000];
                banks[5] = ula128.ScreenRam;   // bank 5 IS the ULA screen RAM (shared at $4000)
                PagedRamWindow paged = new PagedRamWindow(0xC000, banks, 0, "Paged_C000");

                // ROM 0 = editor (editor128). ROM 1 = the 128's OWN 48-BASIC ROM
                // (basic128) — the editor cross-calls it via RST $28, so it must be
                // the genuine 128 ROM 1, not the plain 48K image. If basic128 is
                // missing we fall back to the 48K image (boots 48 BASIC, not the menu).
                // The +2 has the same two places with its own files (editorplus2, basicplus2).
                byte[] rom0 = FindRom(report, cfg.EditorRomSlot!) ?? rom48;
                byte[] rom1 = FindRom(report, cfg.BasicRomSlot!) ?? rom48;

                SystemBus.SystemBus bus128 = BuildBus128K(ula128, banks, paged, rom0, rom1);
                return new Components(bus128, ula128, paged, banks, report, null);
            }

            Ula ula = new Ula(UlaVariant.Ula48K);
            SystemBus.SystemBus bus = cfg.Variant == ZXSpectrumVariant.Spectrum16K ? BuildBus16K(ula, rom48) : BuildBus48K(ula, rom48);
            return new Components(bus, ula, null, null, report, null);
        }

        // The class whose [MachineRom] slots a variant uses: a file picked for one model in the ROM
        // settings is stored under that model.
        private static Type RomMachineType(ZXSpectrumVariant variant)
        {
            switch (variant)
            {
                case ZXSpectrumVariant.Spectrum16K: return typeof(ZXSpectrum16KMachine);
                case ZXSpectrumVariant.SpectrumPlus: return typeof(ZXSpectrumPlusMachine);
                case ZXSpectrumVariant.Spectrum128: return typeof(ZXSpectrum128Machine);
                case ZXSpectrumVariant.SpectrumPlus2: return typeof(ZXSpectrumPlus2Machine);
                case ZXSpectrumVariant.SpectrumPlus2A: return typeof(ZXSpectrumPlus2AMachine);
                case ZXSpectrumVariant.SpectrumPlus3: return typeof(ZXSpectrumPlus3Machine);
                default: return typeof(ZXSpectrumMachine);
            }
        }

        // ── 48K / Spectrum+ bus ─────────────────────────────────────────────

        private static SystemBus.SystemBus BuildBus48K(Ula ula, byte[] rom48)
        {
            // The ULA owns $4000-$7FFF (screen + lower RAM), so there is no RAM
            // under it to shadow its writes — none of the VRAM-fast-path-shadow
            // problem that bites machines whose video chip overlays plain RAM.
            SystemBus.SystemBus bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.Z80)
                .Memory()
                    .Chip(ula, "ULA")                              // $4000-$7FFF
                    .Memory()
                        .Ram(0x8000, 0xFFFF, "Upper_RAM_32KB")     // $8000-$FFFF
                .Build();

            InstallRomAndPortDecode(bus, rom48);
            return bus;
        }

        // ── 16K bus ─────────────────────────────────────────────────────────

        private static SystemBus.SystemBus BuildBus16K(Ula ula, byte[] rom48)
        {
            // The 16K has memory at $4000-$7FFF only ("For 16k Spectrums, only page 5 (0x4000 - 0x7fff) is saved",
            // the zx-state File Format 1.5, ZXSTRAMPAGE). Nothing is on the bus from $8000 up: a write there is lost.
            // ASSUMPTION: a read there gives $FF, the value the bus gives for an address with nothing on it. No
            // document at hand says what a real 16K reads there. The ROM's memory test at the start only needs the
            // byte it wrote not to come back, and then puts the top of memory at $7FFF.
            SystemBus.SystemBus bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.Z80)
                .Memory()
                    .Chip(ula, "ULA")                              // $4000-$7FFF
                .Build();

            InstallRomAndPortDecode(bus, rom48);
            return bus;
        }

        // What the 16K and the 48K boards share beside the ULA: the one ROM and the port decoding.
        private static void InstallRomAndPortDecode(SystemBus.SystemBus bus, byte[] rom48)
        {
            // 16 KB BASIC ROM (loaded from disk) as a read-only overlay at
            // $0000-$3FFF (writes to ROM are silently swallowed by the builder).
            bus.InstallOverlay(0x0000, 0x3FFF, rom48, readOnly: true, "ROM", enabled: true);

            // CRITICAL: the Spectrum decodes the FULL 16-bit I/O port (keyboard
            // rows on A8-A15, ULA on A0). MachineBuilder defaults Z80 to an 8-bit
            // port mask (right for Tiki-100, wrong for us) — restore 16-bit decode.
            bus.SetIOPortMask(16);
        }

        // ── 128K bus ────────────────────────────────────────────────────────

        private static SystemBus.SystemBus BuildBus128K(Ula ula, byte[][] banks, PagedRamWindow paged, byte[] rom0, byte[] rom1)
        {
            // $4000-$7FFF: ULA (bank 5). $8000-$BFFF: fixed bank 2. $C000-$FFFF:
            // the paged window (bank 0-7). Bank 2 and bank 5 are shared arrays, so
            // they appear at both their fixed window AND in $C000 when selected —
            // exactly as the real hardware behaves.
            SystemBus.SystemBus bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.Z80)
                .Memory()
                    .Chip(ula, "ULA")                                 // $4000-$7FFF (bank 5)
                    .Memory()
                        .Ram(0x8000, 0xBFFF, banks[2], "Bank2")       // $8000-$BFFF (bank 2)
                        .Chip(paged, "Paged_C000")                    // $C000-$FFFF (paged)
                .Build();

            // ROM overlays toggled by $7FFD bit 4. ROM 0 = the 128K editor/menu
            // ROM, ROM 1 = the 48-BASIC ROM. Both are resolved from disk by the
            // caller and fall back to the 48K image when their file is
            // absent (in which case the 128K boots the 48K fallback rather than
            // the 128 menu). Initial state (bit 4 = 0) selects ROM 0.
            bus.InstallOverlay(0x0000, 0x3FFF, rom1, readOnly: true, "ROM1", enabled: false);
            bus.InstallOverlay(0x0000, 0x3FFF, rom0, readOnly: true, "ROM0", enabled: true);

            // Full 16-bit I/O decode — $7FFD (A14/A15) and $FFFD/$BFFD (A14/A15)
            // and the keyboard rows (A8-A15) all need the high byte.
            bus.SetIOPortMask(16);
            return bus;
        }

        // ── +2A / +3 bus ────────────────────────────────────────────────────

        private static SystemBus.SystemBus BuildBusPlus3(Ula gateArray, PagedRamWindow[] windows, byte[][] roms)
        {
            // Each quarter of the address space is a window on the eight RAM banks, because the maps of RAM only
            // (bit 0 of $1FFD) put a bank in every quarter: 0, 1, 2, 3; 4, 5, 6, 7; 4, 5, 6, 3; or 4, 7, 6, 3
            // ("ZX Spectrum +3" manual, chapter 8, part 24). The gate array is therefore not the memory at $4000
            // here; bank 5 is its picture memory, and it shares that array with the windows.
            SystemBus.SystemBus bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.Z80)
                .Memory()
                    .Chip(windows[0], "Paged_0000")                   // $0000-$3FFF, under the ROMs
                    .Chip(windows[1], "Paged_4000")                   // $4000-$7FFF (bank 5 in the usual map)
                    .Chip(windows[2], "Paged_8000")                   // $8000-$BFFF (bank 2 in the usual map)
                    .Chip(windows[3], "Paged_C000")                   // $C000-$FFFF (the bank picked by $7FFD)
                .IO()
                    .ScheduledChip(gateArray, "ULA")                  // port $FE; attached to the ports by the machine
                .Build();

            // The four ROMs lie over the window at $0000. A write to a ROM is lost: it must not reach the RAM bank
            // that the window under it happens to show. ROM 0 is the one at power-on (both paging ports 0).
            for (int n = roms.Length - 1; n >= 0; n--)
            {
                bus.InstallOverlay(0x0000, 0x3FFF, roms[n], readOnly: true, s_plus3RomNames[n], enabled: n == 0,
                    disableOnWrite: false, dropsWrites: true);
            }

            // The whole port address counts: $7FFD, $1FFD, $0FFD, $2FFD and $3FFD differ in the high byte only.
            bus.SetIOPortMask(16);
            return bus;
        }

        // Find a resolved ROM slot's bytes, or null when the slot is unsatisfied
        // (missing file, wrong size, or MD5 mismatch — all reported in the report).
        private static byte[]? FindRom(IReadOnlyList<RomSlotResult> report, string slot)
        {
            for (int i = 0; i < report.Count; i++)
            {
                RomSlotResult r = report[i];
                if (r.IsSatisfied && string.Equals(r.Slot, slot, StringComparison.OrdinalIgnoreCase))
                    return r.Data;
            }
            return null;
        }

        // The character an 8 x 8 cell shows, drawn or inverted, or '?'.
        private static char MatchGlyph(ReadOnlySpan<byte> cell, ReadOnlySpan<byte> font)
        {
            int glyphs = font.Length / 8;
            for (int g = 0; g < glyphs; g++)
            {
                bool plain = true;
                bool inverted = true;
                for (int i = 0; i < 8 && (plain || inverted); i++)
                {
                    byte f = font[g * 8 + i];
                    if (cell[i] != f) plain = false;
                    if (cell[i] != (byte)~f) inverted = false;
                }
                if (plain || inverted)
                {
                    int code = 32 + g;
                    if (code == 0x60) return '£';   // pound sign
                    if (code == 0x7F) return '©';   // copyright sign
                    return (char)code;
                }
            }
            return '?';
        }

        // Carries the composed bus + chips from the static builder into the ctor.
        private readonly struct Components
        {
            public readonly SystemBus.SystemBus Bus;
            public readonly Ula Ula;
            public readonly PagedRamWindow? Paged;
            public readonly byte[][]? Banks;

            // 128K only — the resolved ROM-slot report; null on the 48K models.
            public readonly IReadOnlyList<RomSlotResult>? RomReport;

            // +2A and +3 only: the windows at $0000, $4000, $8000 and $C000; the last one is Paged too.
            public readonly PagedRamWindow[]? Windows;

            public Components(SystemBus.SystemBus bus, Ula ula, PagedRamWindow? paged, byte[][]? banks, IReadOnlyList<RomSlotResult>? romReport,
                PagedRamWindow[]? windows)
            {
                Bus = bus;
                Ula = ula;
                Paged = paged;
                Banks = banks;
                RomReport = romReport;
                Windows = windows;
            }
        }

        // ── Public accessors ────────────────────────────────────────────────

        /// <summary>
        /// The active hardware configuration.
        /// </summary>
        public ZXSpectrumConfig Config => _config;

        /// <summary>
        /// Strongly-typed Z80 accessor for tracing / debugging.
        /// </summary>
        public CpuZ80 Z80 => _cpu;

        /// <summary>
        /// The ULA (video + IO + IRQ).
        /// </summary>
        public Ula Ula => _ula;

        /// <summary>
        /// The keyboard matrix.
        /// </summary>
        public ZXSpectrumKeyboard Keyboard => _keyboard;

        /// <summary>
        /// The joystick device (Kempston or Sinclair).
        /// </summary>
        public ZXSpectrumJoystick JoystickDevice => _joystick;

        /// <summary>
        /// The sound mixer the host pulls samples from.
        /// </summary>
        public SoundMixer Mixer => _soundMixer;

        // ── Capability interfaces ───────────────────────────────────────────

        /// <inheritdoc/>
        IDisplayChip IGraphicsMachine.Display => _ula;

        /// <summary>
        /// Reads the 32 x 24 text screen: each 8 x 8 cell of the bitmap the ULA shows now is
        /// matched against the 96 characters of the character set PRINT draws with (the address in
        /// the system variable CHARS, 23606, plus 256; ROM 48 BASIC at $3D00 by default), as drawn
        /// or inverted (INVERSE 1). Used by <c>machine.screen.text</c>.
        /// </summary>
        /// <returns>
        /// 24 rows of 32 characters. A cell that matches no character (a graphic, a user-defined
        /// graphic, a picture) reads as '?'; character $60 reads as a pound sign and $7F as a
        /// copyright sign.
        /// </returns>
        /// <remarks>
        /// The bitmap's cell address is the Spectrum's interleaved layout (ZX Spectrum BASIC
        /// Programming, chapter 24, "The memory"): for pixel line y and column c the byte is at
        /// 0x4000 + ((y AND 0xC0) shifted left 5) + ((y AND 0x07) shifted left 8) + ((y AND 0x38) shifted left 2) + c.
        /// A debug read: RAM is read through the bus with no I/O, nothing changes.
        /// </remarks>
        public string[] ReadScreenText()
        {
            const int Columns = 32;
            const int Rows = 24;
            const int Glyphs = 96;
            const uint CharsVariable = 23606;

            int chars = _bus.ReadMemory(CharsVariable) | (_bus.ReadMemory(CharsVariable + 1) << 8);
            int fontBase = chars + 256;   // CHARS points 256 bytes below the space character
            Span<byte> font = stackalloc byte[Glyphs * 8];
            for (int i = 0; i < font.Length; i++)
            {
                int address = (fontBase + i) & 0xFFFF;
                font[i] = address < 0x4000
                    ? (address < _basicRom.Length ? _basicRom[address] : (byte)0)
                    : _bus.ReadMemory((uint)address);
            }

            ReadOnlySpan<byte> screen = _ula.DisplayedScreen;
            string[] rows = new string[Rows];
            Span<char> line = stackalloc char[Columns];
            Span<byte> cell = stackalloc byte[8];
            for (int row = 0; row < Rows; row++)
            {
                for (int col = 0; col < Columns; col++)
                {
                    for (int pixelLine = 0; pixelLine < 8; pixelLine++)
                    {
                        int y = row * 8 + pixelLine;
                        cell[pixelLine] = screen[((y & 0xC0) << 5) | ((y & 0x07) << 8) | ((y & 0x38) << 2) | col];
                    }
                    line[col] = MatchGlyph(cell, font);
                }
                rows[row] = new string(line);
            }
            return rows;
        }

        /// <inheritdoc/>
        ISoundMixer IAudioMachine.Mixer => _soundMixer;

        /// <inheritdoc/>
        void IInputMachine.KeyDown(HostKey key)
        {
            // PC Backspace / Delete -> the ZX DELETE chord (CAPS SHIFT + 0).
            // The Spectrum has no dedicated delete key; CAPS-SHIFT+0 is it.
            if (key == HostKey.Back || key == HostKey.Delete)
            {
                _keyboard.KeyDown(HostKey.LeftShift);   // CAPS SHIFT
                _keyboard.KeyDown(HostKey.D0);          // + 0
                return;
            }
            _keyboard.KeyDown(key);
        }

        /// <inheritdoc/>
        void IInputMachine.KeyUp(HostKey key)
        {
            if (key == HostKey.Back || key == HostKey.Delete)
            {
                _keyboard.KeyUp(HostKey.D0);
                _keyboard.KeyUp(HostKey.LeftShift);
                return;
            }
            _keyboard.KeyUp(key);
        }

        /// <inheritdoc/>
        void IMatrixKeyboardMachine.QueueChar(char c) => _keyboard.QueueChar(c);

        /// <inheritdoc/>
        KeyboardLayout IVirtualKeyboardMachine.GetKeyboardLayout() => _keyboard.BuildKeyboardLayout("ZX Spectrum");

        /// <summary>
        /// Map a host key to its on-screen matrix cell so the host can light up the
        /// virtual key when its physical counterpart is pressed. Without this the
        /// on-screen keyboard never highlights (the default reports no cell).
        /// </summary>
        bool IVirtualKeyboardMachine.TryGetKeyCell(HostKey key, out int matrixColumn, out int matrixRow)
        {
            RetroCore.Chips.Base.MatrixKey? cell = _keyboard.GetKey(key);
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

        /// <summary>
        /// Apply command-line arguments.
        /// </summary>
        /// <remarks>
        /// Recognised:
        ///  - <c>--joystick=kempston|sinclair|cursor</c> — the joystick interface plugged in
        ///    (default Kempston, or the built-in sockets on a +2).
        ///  - <c>--load=PATH</c> — open a saved game (.sna, .z80, .szx) or put a tape in (.tap, .tzx, .pzx, .csw).
        ///    A file that cannot be used is left out, and the log says why.
        ///  - <c>--drive-b=true|false</c> — on a +3, the second disk drive B: (default false).
        /// </remarks>
        /// <param name="args">
        /// The arguments; others than these are passed over.
        /// </param>
        /// <exception cref="ArgumentException">
        /// The value of <c>--drive-b</c> is neither true nor false.
        /// </exception>
        public void ConfigureFromArgs(string[] args)
        {
            if (args == null) return;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a.StartsWith("--joystick=", StringComparison.Ordinal))
                {
                    SetJoystickInterface(ParseJoystickInterface(a.Substring("--joystick=".Length).Trim()));
                }
                else if (a.StartsWith("--load=", StringComparison.Ordinal))
                {
                    OpenFile(a.Substring("--load=".Length), out _);
                }
                else if (a.StartsWith("--" + SecondDriveOption + "=", StringComparison.OrdinalIgnoreCase))
                {
                    string value = a.Substring(SecondDriveOption.Length + 3).Trim();
                    if (!bool.TryParse(value, out bool connected))
                        throw new ArgumentException(SecondDriveOption + " must be true or false, not '" + value + "'.", nameof(args));
                    SetSecondDrive(connected);
                }
            }
        }

        // ── Lifecycle ───────────────────────────────────────────────────────

        /// <inheritdoc/>
        public override void Reset()
        {
            _cpu.Reset();
            _bus.Reset();          // resets IO devices (incl. paging port) + leaves overlays
            _ula.Reset();
            _beeper.Reset();
            _keyboard.Reset();
            _ay?.Reset();

            // The disk controller is not on the bus as a device of its own, so the bus does not reset it.
            _fdc?.Reset();
            SetDiskMotor(false);
            // The AY's divide-by-2 is now the scheduler's TickInterval, so there is no
            // accumulator left to clear here. ResetDeviceScheduler is deliberately NOT
            // called: the registrations are built once in the constructor and must survive
            // a machine reset, and a tape already loaded keeps playing across one.

            // 128K: restore the power-on paging (bank 0 at $C000, screen bank 5,
            // ROM 0 selected) — _bus.Reset() cleared the paging port's lock but not
            // the bank/overlay state, so re-apply the default explicitly.
            // A +2A and a +3 also start with $1FFD at 0: the usual map and ROM 0.
            if (_config.IsAtLeast128K)
            {
                _map1FFD = 0;
                ApplyPaging(ramBank: 0, screenBank7: false, rom1: false, lockPaging: false);
            }

            _cpu.Registers.PC = 0x0000;
            RunState = MachineRunState.Stopped;
        }

        /// <inheritdoc/>
        public override long Run(int maxInstructions) => RunScheduled(new BoardStep(this), maxInstructions);

        // One instruction. The chips get its time from the Z80 itself, cycle by cycle (UlaClock), so nothing is
        // given to the scheduler here. At a breakpoint no instruction runs: the CPU gives 0 cycles and tells the
        // clock nothing, so the chips stand still too.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void Step()
        {
            // One scheduler tick is one T-state: the ULA and beeper step once per T-state, the AY once per
            // two, and the tape's feed to the EAR input once per T-state after them.
            //
            // Per-T-state resolution is REQUIRED for the tape, not a nicety: the ROM loader times pulse
            // EDGES in a tight loop, so a coarser per-instruction step makes pilot/sync detection unreliable.
            int cycles = _cpu.ExecuteOne();
            DrainTapeStream();   // bytes of a tape that a host transport has sent
            _speedLimiter.Add(cycles);
        }

        // One turn of the shared run loop (MachineBase.RunScheduled).
        private readonly struct BoardStep : IScheduledCpuStep
        {
            private readonly ZXSpectrumMachine _machine;

            public BoardStep(ZXSpectrumMachine machine) => _machine = machine;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Execute() => _machine.Step();
        }

        /// <summary>
        /// The clock the Z80 tells its bus cycles to: it counts the T-states the Z80 reports, holds the Z80 back
        /// where the ULA does, and brings the chips up to the T-state of the Z80 before anything passes between
        /// them.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The ULA of the 48K and of the 128K looks at the address bus and not at the kind of cycle, so a T-state
        /// in which the Z80 only works inside is held like the start of a memory cycle when the address on the bus
        /// is in the memory the ULA shares (Sinclair Wiki, "Contended memory": the column "ULA" of "Instruction
        /// breakdown" gives the address in each T-state).
        /// </para>
        /// <para>
        /// A port cycle, with N for "runs at once" and C for "held, then runs" (Sinclair Wiki, "Contended I/O"):
        /// even port N:1, C:3; odd port N:4; even port whose address is in the shared memory C:1, C:3; odd port
        /// there C:1, C:1, C:1, C:1.
        /// </para>
        /// <para>
        /// The refresh part of an opcode fetch is not held: the wiki gives "pc:4" for a fetch, with one place to
        /// be held, its start. The cycle that accepts the interrupt is not held either: it begins in the first
        /// T-states of a frame, and the ULA holds nothing before T-state 14335 (14361 on the 128K).
        /// </para>
        /// <para>
        /// The gate array of the +2A and the +3 holds the Z80 at the start of a memory cycle only: a T-state in which
        /// the Z80 works inside is not held ("on the +2A/+3, these entries are combined into just one. This means
        /// that, for example, JR becomes pc:4,pc+1:8"), and no port cycle is ("Port 0xfe is not" contended; "whether
        /// ports 0x7ffd and 0x1ffd are contended is currently unknown"). Source: comp.sys.sinclair FAQ, "128K ZX
        /// Spectrum Reference", section "ZX Spectrum +2A / +3".
        /// </para>
        /// <para>
        /// The wait is worked out at once, from the T-state of the frame the Z80 has reached. The chips themselves
        /// are stepped later, in one go: before a store into memory the ULA shares (the picture may be in it),
        /// before the data of a port cycle moves (the ULA, the loudspeaker, the tape, the sound chip and the
        /// floating bus are read and written there), and at the end of the instruction, so the interrupt of the
        /// ULA is seen before the next one.
        /// Between those moments nothing can pass between the Z80 and a chip, so nothing can tell the
        /// difference, and the scheduler is called a few times for an instruction in place of once for each cycle.
        /// </para>
        /// </remarks>
        private sealed class UlaClock : IZ80BusClock
        {
            private readonly ZXSpectrumMachine _machine;
            private readonly DeviceScheduler _scheduler;
            private readonly Ula _ula;
            private readonly UlaContention _contention;
            private readonly int _frameTStates;

            // The gate array of the +2A and the +3 holds the Z80 at the start of a memory cycle only.
            private readonly bool _memoryCyclesOnly;

            // T-states the Z80 has done and the chips have not.
            private int _ahead;

            // Whether the cycle that has begun passes something between the Z80 and a chip.
            private bool _meetsAChip;

            /// <summary>
            /// Connects the Z80 of a machine to its scheduler and its ULA.
            /// </summary>
            /// <param name="machine">
            /// The machine.
            /// </param>
            /// <param name="scheduler">
            /// Its scheduler, one tick for each T-state.
            /// </param>
            public UlaClock(ZXSpectrumMachine machine, DeviceScheduler scheduler)
            {
                _machine = machine;
                _scheduler = scheduler;
                _ula = machine._ula;
                _contention = machine._contention;
                _frameTStates = machine._ula.TStatesPerFrame;
                _memoryCyclesOnly = machine._contention.HoldsMemoryCyclesOnly;
            }

            /// <inheritdoc/>
            public int BeforeCycle(Z80BusCycle cycle, ushort address, int tStates)
            {
                _ahead += tStates;

                // Whether the address is in memory the chip holds the Z80 for: one bit for each 16 KB.
                bool shared = ((_machine._heldQuarters >> (address >> 14)) & 1) != 0;
                bool held;
                switch (cycle)
                {
                    case Z80BusCycle.OpcodeFetch:
                    case Z80BusCycle.MemoryRead:
                        held = shared;
                        _meetsAChip = false;
                        break;
                    case Z80BusCycle.Internal:
                        held = shared && !_memoryCyclesOnly;
                        _meetsAChip = false;
                        break;
                    case Z80BusCycle.MemoryWrite:
                        held = shared;
                        _meetsAChip = shared;
                        break;
                    case Z80BusCycle.PortRead:
                    case Z80BusCycle.PortWrite:
                        held = shared && !_memoryCyclesOnly;
                        _meetsAChip = true;
                        break;
                    case Z80BusCycle.PortT2:
                        held = !_memoryCyclesOnly && (shared || (address & 1) == 0);
                        _meetsAChip = true;
                        break;
                    case Z80BusCycle.PortTW:
                    case Z80BusCycle.PortT3:
                        held = !_memoryCyclesOnly && shared && (address & 1) != 0;
                        _meetsAChip = true;
                        break;
                    default:
                        held = false;
                        _meetsAChip = false;
                        break;
                }
                if (!held) return 0;

                // The T-state of the frame the Z80 is in: where the ULA is, and what the Z80 is ahead of it.
                int frameTState = _ula.FrameTState + _ahead;
                if (frameTState >= _frameTStates) frameTState -= _frameTStates;
                int wait = _contention.MemoryDelay(frameTState);
                _ahead += wait;
                return wait;
            }

            /// <inheritdoc/>
            public void Pass(int tStates)
            {
                _ahead += tStates;
                if (_meetsAChip) CatchUp();
            }

            /// <inheritdoc/>
            public void EndInstruction(int tStates)
            {
                _ahead += tStates;
                CatchUp();
            }

            // Steps the chips up to the T-state the Z80 has reached.
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private void CatchUp()
            {
                int ahead = _ahead;
                _ahead = 0;
                _scheduler.ProcessTicks(ahead);
            }
        }
    }
}
