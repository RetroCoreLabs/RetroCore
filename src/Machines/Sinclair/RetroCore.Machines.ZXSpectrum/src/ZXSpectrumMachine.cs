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
using RetroCore.Chips.Sinclair;
using RetroCore.CPU.Z80;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Console;
using RetroCore.Machines.Base.Help;
using RetroCore.Machines.ZXSpectrum.IO;
using RetroCore.Machines.ZXSpectrum.Joystick;
using RetroCore.Machines.ZXSpectrum.Keyboard;
using RetroCore.Machines.ZXSpectrum.Memory;
using RetroCore.Machines.ZXSpectrum.Rom;
using RetroCore.Machines.ZXSpectrum.Tape;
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
    ///  - $8000-$FFFF: 32 KB upper RAM.
    ///
    /// <para><b>I/O</b></para>
    ///  - Port $FE (any even port): ULA — keyboard read, border colour, beeper.
    ///  - Port $1F: Kempston joystick (when not in Sinclair mode).
    ///
    /// Timing is driven by the ULA's 50 Hz IM 1 interrupt; the Run loop ticks the
    /// ULA and the Beeper once per emulated T-state (the canonical Z80-micro
    /// pattern — see Tiki100Machine). Contended-memory timing is not modelled.
    /// </remarks>
    [Machine(
        Id = "zxspectrum",
        CpuClockHz = 3_500_000,
        DisplayName = "ZX Spectrum",
        FolderName = "ZXSpectrum",
        WindowTitle = "ZX Spectrum Emulator",
        Description = "Sinclair ZX Spectrum (Z80, ULA video). Variants: 48K, ZX Spectrum+, 128K (Toastrack); 16K / +2 / +2A / +3 are follow-ups.",
        Family = "Z80",
        Vendor = "Sinclair Research",
        ScreenWidth = 296,    // 256 + 20 + 20
        ScreenHeight = 232,   // 192 + 20 + 20
        XFactor = 3,
        YFactor = 3,
        Tags = new[] { "micro", "z80", "home-computer", "british", "sinclair", "1982" })]
    [MediaDirectory(MachineMediaType.Tapes, "Tapes", "Cassette tape files (.tap)")]
    [MediaDirectory(MachineMediaType.Programs, "Programs", "Snapshot files (.z80, .sna)")]
    [MediaDirectory(MachineMediaType.SaveStates, "SaveStates", "Save state files")]
    [MediaDirectory(MachineMediaType.Screenshots, "Screenshots", "Screenshot files")]
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "ZX Spectrum ROM images (48.rom; 128-0.rom editor + 128-1.rom 48-BASIC for the 128)")]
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
    // NOT sealed: each bootable variant (128, Spectrum+) is exposed to the host
    // catalogue as a thin [Machine]-decorated subclass with a no-arg ctor — the
    // CoCo / Apple II family pattern. See ZXSpectrumVariants.cs. The host attaches
    // machines via Activator.CreateInstance, so every catalogue card needs its own
    // concrete type. This base class is itself the 48K catalogue entry.
    [MachineHelp("Spectrum")]
    public class ZXSpectrumMachine : MachineBase,
        IGraphicsMachine, IAudioMachine, IInputMachine, IMatrixKeyboardMachine, IVirtualKeyboardMachine, IConfigurableMachine, IProgramLoadable,
        IScreenTextMachine
    {
        private readonly ZXSpectrumConfig _config;
        private readonly SystemBus.SystemBus _bus;
        private readonly CpuZ80 _cpu;
        private readonly SpeedLimiter _speedLimiter;
        private readonly Ula _ula;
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
        /// What each joystick setting plugs in.
        /// </summary>
        internal const string JoystickOptionDescriptions =
            "kempston=One joystick read on I/O port 31 (Kempston Micro Electronics); most games offer it." +
            "|sinclair=Two joysticks read as keys: joystick 1 as 6 7 8 9 0 (left, right, down, up, fire), joystick 2 as 1 2 3 4 5. The +2 and +3 sockets work the same way." +
            "|cursor=One joystick read as the cursor keys 5 6 7 8 (left, down, up, right) and 0 for fire.";

        // 128K-only — null on 48K-class machines.
        private readonly AY38910? _ay;
        private readonly Ay128PortAdapter? _ayPorts;
        private readonly Spectrum128PagingPort? _paging;
        private readonly PagedRamWindow? _pagedC000;
        private readonly byte[][]? _banks;
        // Couples the current TapePlayer to the ULA's EAR pin, one T-state at a time.
        // Recreated whenever a new TapePlayer is (the player is created lazily on tape
        // load, so it cannot be registered with the scheduler in the constructor).
        private TapeEarPump? _tapeEarPump;

        // (The former _ayCycleAccumulator lived here — a manual divide-by-2 stepping the AY
        // from inside Run. The DeviceScheduler now does it by registering the AY at
        // ClockHz / 2, so the accumulator has no remaining reader.)

        // Cassette: pulse-level tape player feeding the ULA EAR pin. Null until a
        // tape is mounted (.tap). See Tape/TapePlayer.cs.
        private TapePlayer? _tape;

        // The cassette modelled as a byte-stream CHARACTER device (not a block device):
        // a host transport (file / TCP) can stream raw .tap bytes into it, and the
        // Run-loop pump drains them into the streaming tape codec. See PumpTapeDevice.
        private readonly MachineConsole _tapeDevice;

        /// <summary>
        /// The storage slot id of the cassette, as the Storage window and the <c>media.*</c>
        /// commands name it.
        /// </summary>
        public const string TapeSlotId = "tape";

        // ── Construction ────────────────────────────────────────────────────

        /// <summary>Default = 48K (the model the legacy emulator boots and the banner-regression target).</summary>
        public ZXSpectrumMachine() : this("48k") { }

        /// <summary>Construct from a config-id string (<c>48k</c>, <c>+</c>, <c>128k</c>, …). See <see cref="ZXSpectrumConfig.ValidConfigIds"/>.</summary>
        public ZXSpectrumMachine(string configId)
            : this(ZXSpectrumConfig.ForVariant(ZXSpectrumConfig.ParseConfigId(configId)))
        {
        }

        /// <summary>Construct a specific hardware variant.</summary>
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
            _pagedC000 = c.Paged;
            _banks = c.Banks;

            // 128K resolves its ROM 0/ROM 1 slots from disk; record the report so
            // the host can surface a missing / mismatched ROM 0. The 48K models
            // embed their ROM and never produce a report (c.RomReport == null).
            if (c.RomReport != null)
                SetRomReport(c.RomReport);

            // The ROM holding the character set PRINT uses: ROM 1 (the 128's own 48 BASIC) on a
            // 128K, the only ROM on a 48K.
            byte[]? basicRom = null;
            if (c.RomReport != null)
            {
                if (cfg.IsAtLeast128K) basicRom = FindRom(c.RomReport, "basic128");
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
            // A +2/+2A/+3 has the two Interface 2 sockets built in (+3 manual, chapter 10); the
            // others start with a Kempston.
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
                _ay.OutputWiring = AY38910OutputWiring.OwnResistors;
                _beeper.Circuit = BeeperCircuit.Television;
                _soundMixer.AddChip(_ay);
                _ayPorts = new Ay128PortAdapter(_ay);

                _paging = new Spectrum128PagingPort();
                _paging.OnPagingWrite += ApplyPaging;

                // Odd-port devices first (parity keeps them clear of the even ULA ports).
                _bus.AttachIODevice(_paging);    // $7FFD
                _bus.AttachIODevice(_ayPorts);   // $FFFD / $BFFD
            }

            // ── I/O: register the specific odd-port devices first, then the ULA
            //    (which claims every even port). The mapper picks the first device
            //    whose IsMappedPort matches, and parity already separates them. ──
            _bus.AttachIODevice(_joystick);   // Kempston port $1F (odd)
            _bus.AttachIODevice(_ula);        // ULA port $FE (even)

            // ── The joystick sockets, through the shared controller code: the plugged-in
            //    interface's sockets are listed (CollectControllerPorts). ──
            _kempstonPort = new ControllerPort(KempstonPort, 0, OnFirstJoystickChanged);
            _sinclairPort1 = new ControllerPort(Sinclair1Port, 0, OnFirstJoystickChanged);
            _sinclairPort2 = new ControllerPort(Sinclair2Port, 1, OnSecondJoystickChanged);
            _cursorPort = new ControllerPort(CursorPort, 0, OnFirstJoystickChanged);

            // ── Cassette as a byte-stream CHARACTER device (NOT a block device). A host
            //    transport (file / TCP) streams raw .tap bytes into it; the Run-loop pump
            //    (PumpTapeDevice) drains them into the streaming tape codec, which decodes
            //    them to EAR pulses. A 64K ring is plenty — the codec accumulates internally,
            //    so the device is just the conduit. ──
            _tapeDevice = new MachineConsole("tape", ConsoleKind.Unknown, bufferSize: 64 * 1024);
            CharacterDevices.RegisterDevice(_tapeDevice);

            // ── Cassette slot in the shared storage registry, so the Storage window (and anything
            //    else holding this machine as MachineBase) can insert and eject a tape the same
            //    way as on every other machine. Insert runs the same InsertTape a dropped .tap
            //    runs; only .tap is read (TapImage.Parse), so only .tap is offered. ──
            Storage.RegisterSlot(
                new StorageSlotDescriptor(TapeSlotId, MachineMediaType.Tapes, 1, "Cassette tape", new[] { ".tap" }),
                mountHandler: (_, image, _, _) =>
                {
                    using System.IO.MemoryStream copy = new System.IO.MemoryStream();
                    image.CopyTo(copy);
                    return InsertTape(copy.ToArray(), autoPlay: true);
                },
                mountFileHandler: (_, path, _) => MountTape(path),
                unmountHandler: _ => EjectTape(),
                isMountedHandler: _ => _tape != null);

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
        /// One scheduler tick is one Z80 T-state: the scheduler is enabled at the CPU clock
        /// and <c>Run</c> advances it with <c>ProcessTicks(cycles)</c>. That reproduces the
        /// hand-ticks this replaces exactly — the ULA and beeper stepped once per T-state
        /// inside a <c>for</c> loop, and the AY off a manual divide-by-2 accumulator.
        ///
        /// ORDER MATTERS HERE and is the reason the tape is not registered in this method.
        /// The scheduler fires due devices in registration order, and the old loop ran
        /// ULA, then beeper, then the tape's EAR update — so the EAR level a tape pulse
        /// produces is not seen by the ULA until the FOLLOWING T-state. The TapePlayer is
        /// created lazily when a .tap is loaded, so its pump registers later and therefore
        /// lands after these two, preserving that one-tick lag. Get this backwards and the
        /// ROM loader — which times pulse EDGES in a tight loop — mis-detects pilot/sync.
        /// </remarks>
        private void RegisterScheduledDevices()
        {
            EnableDeviceScheduler(_config.ClockHz);

            RegisterDeviceByFrequency(_ula, _config.ClockHz, "ULA");
            RegisterDeviceByFrequency(_beeper, _config.ClockHz, "Beeper");

            // 128K only — the AY-3-8912 runs at CPU/2 (1.75 MHz).
            if (_ay != null)
            {
                RegisterDeviceByFrequency(_ay, _config.ClockHz / 2.0, "AY-3-8912");
            }
        }

        /// <summary>
        /// Point the tape-to-EAR pump at the current <see cref="TapePlayer"/>, replacing any
        /// previous one. Call immediately after assigning <c>_tape</c>.
        /// </summary>
        /// <remarks>
        /// The player is created on demand (a .tap being inserted, or a transport starting to
        /// stream bytes), so it cannot be registered in the constructor like the fixed chips.
        /// The old pump is unregistered first, otherwise every tape load would leave another
        /// dead device in the scheduler's list, each still being clocked.
        /// </remarks>
        private void AttachTapeToScheduler()
        {
            if (_tapeEarPump != null)
            {
                DeviceScheduler?.UnregisterDevice(_tapeEarPump);
                _tapeEarPump = null;
            }

            if (_tape == null) return;

            _tapeEarPump = new TapeEarPump(_tape, _ula);
            RegisterDeviceByFrequency(_tapeEarPump, _config.ClockHz, "TapeEarPump");
        }

        // Apply a 128K $7FFD paging write: select the $C000 RAM bank, point the
        // ULA at the active screen bank (5 or shadow 7), and swap the ROM overlay.
        private void ApplyPaging(int ramBank, bool screenBank7, bool rom1, bool lockPaging)
        {
            _pagedC000?.SelectBank(ramBank);
            if (_banks != null)
                _ula.SetScreenSource(screenBank7 ? _banks[7] : _banks[5], 0);
            _bus.SetOverlayEnabled("ROM1", rom1);
            _bus.SetOverlayEnabled("ROM0", !rom1);
        }

        private static Components BuildComponents(ZXSpectrumConfig cfg)
        {
            if (!cfg.IsSupported)
                throw new NotImplementedException($"{cfg.DisplayName} variant not yet supported");

            // Resolve every ROM slot from disk (ROOT/Machines/ZXSpectrum/ROMs) — no
            // ROM is embedded. RomManager verifies filename + size + MD5. A missing
            // slot yields a zero-filled 16 KB image (the machine constructs but boots
            // black) and the report surfaces the gap to the host.
            IReadOnlyList<RomSlotResult> report = RomManager.Resolve(RomMachineType(cfg.Variant));
            byte[] rom48 = FindRom(report, "system48") ?? new byte[0x4000];

            if (cfg.IsAtLeast128K)
            {
                Ula ula128 = new Ula(UlaVariant.Ula128K);
                byte[][] banks = new byte[8][];
                for (int i = 0; i < 8; i++) banks[i] = new byte[0x4000];
                banks[5] = ula128.ScreenRam;   // bank 5 IS the ULA screen RAM (shared at $4000)
                PagedRamWindow paged = new PagedRamWindow(0xC000, banks, 0, "Paged_C000");

                // ROM 0 = editor (editor128). ROM 1 = the 128's OWN 48-BASIC ROM
                // (basic128) — the editor cross-calls it via RST $28, so it must be
                // the genuine 128 ROM 1, not the plain 48K image. If basic128 is
                // missing we fall back to the 48K image (boots 48 BASIC, not the menu).
                byte[] rom0 = FindRom(report, "editor128") ?? rom48;
                byte[] rom1 = FindRom(report, "basic128") ?? rom48;

                SystemBus.SystemBus bus128 = BuildBus128K(ula128, banks, paged, rom0, rom1);
                return new Components(bus128, ula128, paged, banks, report);
            }

            Ula ula = new Ula(UlaVariant.Ula48K);
            return new Components(BuildBus48K(ula, rom48), ula, null, null, report);
        }

        // The class whose [MachineRom] slots a variant uses: a file picked for one model in the ROM
        // settings is stored under that model.
        private static Type RomMachineType(ZXSpectrumVariant variant)
        {
            switch (variant)
            {
                case ZXSpectrumVariant.SpectrumPlus: return typeof(ZXSpectrumPlusMachine);
                case ZXSpectrumVariant.Spectrum128: return typeof(ZXSpectrum128Machine);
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

            // 16 KB BASIC ROM (loaded from disk) as a read-only overlay at
            // $0000-$3FFF (writes to ROM are silently swallowed by the builder).
            bus.InstallOverlay(0x0000, 0x3FFF, rom48, readOnly: true, "ROM", enabled: true);

            // CRITICAL: the Spectrum decodes the FULL 16-bit I/O port (keyboard
            // rows on A8-A15, ULA on A0). MachineBuilder defaults Z80 to an 8-bit
            // port mask (right for Tiki-100, wrong for us) — restore 16-bit decode.
            bus.SetIOPortMask(16);
            return bus;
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

            public Components(SystemBus.SystemBus bus, Ula ula, PagedRamWindow? paged, byte[][]? banks, IReadOnlyList<RomSlotResult>? romReport)
            {
                Bus = bus;
                Ula = ula;
                Paged = paged;
                Banks = banks;
                RomReport = romReport;
            }
        }

        // ── Public accessors ────────────────────────────────────────────────

        /// <summary>The active hardware configuration.</summary>
        public ZXSpectrumConfig Config => _config;

        /// <summary>Strongly-typed Z80 accessor for tracing / debugging.</summary>
        public CpuZ80 Z80 => _cpu;

        /// <summary>The ULA (video + IO + IRQ).</summary>
        public Ula Ula => _ula;

        /// <summary>The keyboard matrix.</summary>
        public ZXSpectrumKeyboard Keyboard => _keyboard;

        /// <summary>The joystick device (Kempston or Sinclair).</summary>
        public ZXSpectrumJoystick JoystickDevice => _joystick;

        /// <summary>The sound mixer the host pulls samples from.</summary>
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
        /// 0x4000 + ((y &amp; 0xC0) &lt;&lt; 5) + ((y &amp; 0x07) &lt;&lt; 8) + ((y &amp; 0x38) &lt;&lt; 2) + c.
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
        /// Apply command-line arguments. Recognised:
        ///  - <c>--joystick=kempston|sinclair|cursor</c> — the joystick interface plugged in
        ///    (default Kempston, or the built-in Interface 2 sockets on a +2/+3).
        ///  - <c>--load=PATH</c> — load a snapshot / memory dump (.sna / .z80).
        /// </summary>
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
                    TryLoadFile(a.Substring("--load=".Length));
                }
            }
        }

        /// <summary>
        /// Load a ZX Spectrum snapshot / memory dump (.sna or .z80). The parsing
        /// and apply logic lives in the reusable <see cref="Snapshot.ZXSnapshotLoader"/>;
        /// this is only the file-drop dispatcher (SDL3 drop / CLI <c>machine.load</c> path).
        /// </summary>
        /// <param name="path">Absolute path to the snapshot file.</param>
        /// <returns>True when the file was a recognised snapshot and was applied.</returns>
        public override bool TryLoadFile(string path)
        {
            if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) return false;
            byte[] data = System.IO.File.ReadAllBytes(path);
            if (IsTape(path)) return InsertTape(data, autoPlay: true);
            return ApplySnapshot(SafeParse(path, data));
        }

        /// <summary>
        /// Insert a cassette image (.tap) and start it playing. The guest still has
        /// to issue <c>LOAD ""</c> (or pick Tape Loader on the 128 menu); the long
        /// pilot tone gives it time to catch the start.
        /// </summary>
        /// <param name="path">Absolute path to the <c>.tap</c> file.</param>
        /// <returns>True when the file parsed into at least one tape block.</returns>
        public bool MountTape(string path)
        {
            if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) return false;
            return InsertTape(System.IO.File.ReadAllBytes(path), autoPlay: true);
        }

        /// <summary>
        /// Insert a cassette image from raw <c>.tap</c> bytes.
        /// </summary>
        /// <param name="data">Raw <c>.tap</c> file contents.</param>
        /// <param name="autoPlay">When true the tape starts playing immediately.</param>
        /// <returns>True when the data parsed into at least one tape block.</returns>
        public bool InsertTape(byte[] data, bool autoPlay)
        {
            if (data == null || data.Length == 0) return false;
            // Validate the image parses into at least one standard block (keeps the bool
            // contract callers/tests rely on) before committing it to the codec.
            byte[][] blocks = TapImage.Parse(data);
            if (blocks.Length == 0) return false;

            // Feed the raw .tap bytes to the streaming codec. The codec reads the BYTES and
            // decodes them to EAR pulses — the decoding lives OUTSIDE the character device.
            // (In-memory bytes are fed directly; a host transport instead streams them through
            // _tapeDevice + PumpTapeDevice. Both reach the same codec.)
            _tape = new TapePlayer();
            _tape.Feed(data);
            _tape.MarkSourceComplete();
            if (autoPlay) _tape.Play();
            AttachTapeToScheduler();   // the new player must replace the old one's pump
            return true;
        }

        // Drain any raw .tap bytes a host transport (file / TCP) has streamed into the
        // cassette character device into the tape codec — on the CPU thread, so the codec
        // is never touched concurrently. A transport feeding the device spins up a streaming
        // codec on demand; InsertTape's in-memory path leaves the device empty, so this is a
        // cheap no-op then (one volatile read per instruction).
        private void PumpTapeDevice()
        {
            if (_tapeDevice.PendingInputCount == 0) return;
            if (_tape == null || !_tape.IsPlaying)
            {
                // A transport just started feeding the cassette — start a streaming codec.
                _tape = new TapePlayer();
                _tape.Play();
                AttachTapeToScheduler();   // the new player must replace the old one's pump
            }
            Span<byte> buf = stackalloc byte[256];
            int n;
            do
            {
                n = 0;
                while (n < buf.Length && _tapeDevice.TryDequeueInput(out byte b)) buf[n++] = b;
                if (n > 0) _tape!.Feed(buf.Slice(0, n));
            }
            while (n == buf.Length);
        }

        /// <summary>
        /// Take the tape out: the player and its EAR pump are dropped, so the EAR input goes quiet.
        /// </summary>
        /// <returns>True when a tape was in the machine.</returns>
        public bool EjectTape()
        {
            if (_tape == null) return false;
            _tape.Stop();
            _tape = null;
            AttachTapeToScheduler();   // unregisters the old pump; with no player none is added
            return true;
        }

        /// <summary>Rewind the mounted tape to the start and play it (re-load).</summary>
        public void RewindTape() { _tape?.Rewind(); _tape?.Play(); }

        /// <summary>The mounted tape player, or null when no tape is inserted.</summary>
        public TapePlayer? Tape => _tape;

        private static bool IsTape(string path)
            => path.EndsWith(".tap", StringComparison.OrdinalIgnoreCase);

        // ── IProgramLoadable — the Avalonia drag-drop path. The DropClassifier matches a
        //    dropped file against ProgramFileExtensions and the DropRouter calls
        //    LoadProgramFile. A Spectrum SNAPSHOT (.sna/.z80) is a whole-RAM image loaded
        //    straight into memory. A CASSETTE (.tap) is not a program, but it is routed here
        //    too: LoadProgramFile has the file path, so IsTape(path) sends .tap to InsertTape
        //    (the cassette character device + streaming codec) while snapshots go to
        //    ApplySnapshot. The bytes-only LoadProgram entry can't tell them apart, so it
        //    assumes a snapshot. ──

        /// <inheritdoc/>
        string[] IProgramLoadable.ProgramFileExtensions => new[] { ".sna", ".z80", ".tap" };

        /// <summary>
        /// Load a snapshot from raw bytes (format sniffed by content: .sna by exact
        /// length, otherwise .z80). <paramref name="autoRun"/> is ignored — a snapshot
        /// always resumes at its own saved PC.
        /// </summary>
        bool IProgramLoadable.LoadProgram(byte[] data, bool autoRun)
        {
            if (data == null || data.Length == 0) return false;
            // A .tap can't be sniffed reliably from bytes alone; the file-path entry
            // points (LoadProgramFile / TryLoadFile) route tapes. Here assume snapshot.
            return ApplySnapshot(SafeParse(null, data));
        }

        /// <summary>
        /// Load a snapshot from a file, using the extension to pick the parser
        /// (.sna / .z80). <paramref name="autoRun"/> is ignored — a snapshot resumes
        /// at its own saved PC.
        /// </summary>
        bool IProgramLoadable.LoadProgramFile(string path, bool autoRun)
        {
            if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) return false;
            byte[] data = System.IO.File.ReadAllBytes(path);
            if (IsTape(path)) return InsertTape(data, autoPlay: true);
            return ApplySnapshot(SafeParse(path, data));
        }

        // Parse a snapshot defensively — a malformed or unsupported image (e.g. a
        // .z80 v2/3) must not throw out of the file-drop path, just decline the file.
        // path == null sniffs the format by content (the LoadProgram(bytes) entry).
        private static Snapshot.ZXSnapshotState? SafeParse(string? path, byte[] data)
        {
            try
            {
                if (path != null) return Snapshot.ZXSnapshotLoader.Parse(path, data);
                return Snapshot.SnaSnapshot.IsSnaImage(data) ? Snapshot.SnaSnapshot.Parse(data)
                    : Snapshot.Z80SnapshotFile.LooksLikeZ80(data) ? Snapshot.Z80SnapshotFile.Parse(data)
                    : null;
            }
            catch (Exception ex) when (ex is NotSupportedException || ex is ArgumentException)
            {
                return null;
            }
        }

        // Shared apply path for TryLoadFile + IProgramLoadable — restores the
        // snapshot's RAM, registers, interrupt state and border onto the live machine.
        private bool ApplySnapshot(Snapshot.ZXSnapshotState? state)
        {
            if (state == null) return false;
            Z80Registers regs = _cpu.Registers as Z80Registers
                ?? throw new InvalidOperationException("Z80 registers expected");
            Snapshot.ZXSnapshotLoader.Apply(state, _bus, regs, _ula);
            return true;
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
            // The AY's divide-by-2 is now the scheduler's TickInterval, so there is no
            // accumulator left to clear here. ResetDeviceScheduler is deliberately NOT
            // called: the registrations are built once in the constructor and must survive
            // a machine reset, and a tape already loaded keeps playing across one.

            // 128K: restore the power-on paging (bank 0 at $C000, screen bank 5,
            // ROM 0 selected) — _bus.Reset() cleared the paging port's lock but not
            // the bank/overlay state, so re-apply the default explicitly.
            if (_config.IsAtLeast128K) ApplyPaging(ramBank: 0, screenBank7: false, rom1: false, lockPaging: false);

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
            PumpTapeDevice();   // feed the codec any .tap bytes a transport streamed in

            // One scheduler tick is one T-state: the ULA and beeper step once per T-state, the AY once per
            // two, and the tape EAR pump once per T-state after them.
            //
            // Per-T-state resolution is REQUIRED for the tape, not a nicety: the ROM loader times pulse
            // EDGES in a tight loop, so a coarser per-instruction step makes pilot/sync detection unreliable.
            DeviceScheduler?.ProcessTicks(cycles);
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

        // ── Nested types ────────────────────────────────────────────────────

        /// <summary>
        /// Steps the tape player one T-state and pushes the resulting level onto the ULA's
        /// EAR pin — the one piece of cross-chip wiring the scheduler cannot express on its own.
        /// </summary>
        /// <remarks>
        /// Two chips have to move together here: the tape produces an EAR level and the ULA
        /// consumes it, and the ROM loader times pulse EDGES, so they must stay in step to the
        /// T-state. Registering the player alone would advance it but never deliver the level.
        ///
        /// This is a scheduled device rather than a lambda in the Run loop so that the machine
        /// keeps to one rule — the DeviceScheduler clocks everything — and it is a named nested
        /// type rather than an <c>Action</c> because the project bans bare delegates for this.
        /// </remarks>
        private sealed class TapeEarPump : ISchedulableDevice
        {
            private readonly TapePlayer _player;
            private readonly Ula _ula;

            /// <summary>
            /// Bind a player to the ULA it feeds.
            /// </summary>
            /// <param name="player">
            /// The tape player producing EAR pulses.
            /// </param>
            /// <param name="ula">
            /// The ULA whose EAR input receives them.
            /// </param>
            public TapeEarPump(TapePlayer player, Ula ula)
            {
                _player = player;
                _ula = ula;
            }

            /// <summary>
            /// Advance the tape one T-state and deliver its EAR level.
            /// </summary>
            /// <param name="tick">
            /// Scheduler timing payload; unused — one tick is one T-state.
            /// </param>
            public void Clock(in SchedulerTick tick)
            {
                // Matches the old loop's `if (taping)` guard: a stopped tape is neither
                // stepped nor allowed to hold the EAR pin at a stale level.
                if (!_player.IsPlaying) return;
                _player.Tick(1);
                _ula.SetEarInput(_player.EarLevel);
            }
        }
    }
}
