//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Printing;
using RetroCore.Abstractions.Storage;
using RetroCore.Chips.Base;
using RetroCore.Chips.Motorola.PIA.MC6821;
using RetroCore.Chips.Motorola.SAM.MC6883;
using RetroCore.Chips.Motorola.Video.MC6847;
using RetroCore.CPU.Base;
using RetroCore.CPU.MC6809;
using RetroCore.Machines.Base.Cassette;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Expansion;
using RetroCore.Machines.Base.Help;
using RetroCore.Machines.Dragon.Cartridge;
using RetroCore.Machines.Dragon.Cassette;
using RetroCore.Machines.Dragon.Joystick;
using RetroCore.Machines.Dragon.Keyboard;
using RetroCore.Machines.Dragon.Printer;
using RetroCore.Machines.Dragon.Rom;
using RetroCore.Machines.Dragon.Sound;
using RetroCore.SystemBus;

namespace RetroCore.Machines.Dragon
{
    /// <summary>
    /// Emulates the Dragon 32 home computer (Dragon Data Ltd, 1982).
    /// </summary>
    /// <remarks>
    /// MC6809E-based Welsh home computer.
    ///
    /// Memory map:
    /// - RAM: $0000-$7FFF (32 KB)
    /// - BASIC ROM: $8000-$BFFF (Extended BASIC $8000-$9FFF + Color BASIC $A000-$BFFF, installed as a bus overlay)
    /// - Cartridge window: $C000-$FEFF (populated via <see cref="IExpansionCard"/>)
    /// - I/O: $FF00-$FFFF — PIA0 $FF00-$FF03, PIA1 $FF20-$FF23, SAM $FFC0-$FFDF, reset vectors $FFF0-$FFFF
    ///
    /// Hardware:
    /// - CPU: MC6809E @ 0.89 MHz (PAL) / 0.895 MHz (NTSC)
    /// - SAM: MC6883 — memory paging, clock, display offset
    /// - PIA0 ($FF00): keyboard + VSYNC/HSYNC edges
    /// - PIA1 ($FF20): DAC + 1-bit sound + VDG mode + cassette + cartridge
    /// - Video: MC6847 VDG, 256x192 semigraphics/alphanumeric. Fetches display data via <see cref="MC6847VDG.OnReadMemory"/> through the bus to the SAM-directed video page.
    /// - Keyboard: 8x7 matrix (<see cref="DragonKeyboardMatrix"/>) — columns on PIA0 Port B, rows on PIA0 Port A
    /// - Sound: 6-bit DAC on PIA1-PA2..PA7 + 1-bit on PIA1-PB1; PIA1 CB2 = SOUND ENABLE; PIA0 CA2/CB2 select the analogue mux source
    ///
    /// Interrupt wiring:
    /// - PIA0 -> IRQ (keyboard + VSYNC/HSYNC)
    /// - PIA1 -> FIRQ (DAC / cassette / printer / cartridge CB1 autostart)
    ///
    /// Floppy disks: the DragonDOS controller cartridge (WD2797, up to four drives) plugs into the
    /// cartridge port exactly as on the Dragon 64; see <see cref="DragonCartridgePort"/>. Mounting an
    /// image in the <c>disk</c> slot inserts it.
    ///
    /// References:
    /// - http://archive.worldofdragon.org/index.php?title=Main_Page
    /// - https://www.6809.org.uk/dragon/hardware.shtml
    /// - http://dragon32.info/info/memmap.html
    /// </remarks>
    [Machine(
        CpuClockHz = 894_886,
        FolderName = "Dragon32",
        WindowTitle = "Dragon 32 Emulator",
        Description = "Dragon 32 — MC6809E @ 0.89 MHz, 32 KB RAM, MC6847 VDG (Dragon Data Ltd, 1982).",
        ScreenWidth = 256, ScreenHeight = 192,
        XFactor = 2, YFactor = 2,
        Id = "dragon32",
        DisplayName = "Dragon 32",
        Family = "MC6809",
        Vendor = "Dragon Data",
        Tags = new[] { "micro", "6809", "dragon", "home-computer", "1982" })]
    [MediaDirectory(MachineMediaType.Cartridges, "Cartridges", "Dragon cartridge ROMs (.rom, .ccc)")]
    [MediaDirectory(MachineMediaType.Tapes, "Tapes", "Cassette tapes (.cas)")]
    [MediaDirectory(MachineMediaType.Disks, "Disks", "DragonDOS floppy images (.dsk, .vdk, .jvc)")]
    [MediaDirectory(MachineMediaType.Programs, "Programs", "Programs and BASIC source")]
    [CartridgeSupport(SupportsHotSwap = false, RequiresReset = true, FileExtensions = ".rom,.ccc")]
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "Dragon 32 BASIC ROM (16 KB)")]
    // REQUIRED system-ROM slot: the machine holds no ROM bytes of its own. The BASIC ROM is a 16 KB
    // file in the ROMs folder (or one picked in the ROM Manager). With no good file the machine is
    // built with an empty ROM region, the slot is reported missing in the ROM report, and the host
    // tells the user which file to put where. Any 16 KB image is taken (no checksum), so other
    // Dragon 32 BASIC ROM versions load too.
    [MachineRom("system", Required = true,
        Description = "Dragon 32 BASIC ROM (16 KB).",
        Files = new[] { "dragon32.rom", "d32.rom", "dragon.rom", "dragon32.bin" },
        Sizes = new[] { 0x4000 },
        TestedMd5 = "3420b96031078a4ef408cad7bf21a33f")]
    // OPTIONAL DragonDOS slot: the ROM of the DragonDOS disk cartridge, 8 KB. The machine starts
    // without it; it is needed only to use the floppy drives. With no file, putting in the DragonDOS
    // cartridge or mounting a floppy fails and the log says which file is missing. The file is
    // looked for in this machine's ROMs folder and then in the Dragon 64's (see DragonRomLookup).
    [MachineRom("dragondos", Required = false,
        Description = "DragonDOS disk cartridge ROM (8 KB) — needed to use the floppy drives.",
        Files = new[] { "dragondos-1.0.rom", "ddos10.rom" },
        Sizes = new[] { 0x2000 },
        TestedMd5 = "1c965da49b6c5459b8353630aa1482e7")]
    // Quick load for .cas tapes. OFF by default: the tape then loads at real speed through the ROM's own routines.
    [MachineOption(Tab = MachineOptionTab.Media, Name = "quick-load", Kind = MachineOptionKind.Bool, Default = "false",
        Description = "Quick load .cas tapes: the ROM's tape block read is done in one step from the tape data instead of timing the tape signal, so a tape loads far faster than real speed. Off by default.")]
    // Becker port (DriveWire over TCP) at $FF49/$FF4A, the same device and addresses as on the Dragon 64, off unless
    // asked for:
    //   machine.start dragon32 --args "--becker"   or   --becker=HOST:PORT
    [MachineOption(Tab = MachineOptionTab.Ports, Name = "becker", RequiresReset = false,
        Description = "Becker port: connect $FF49 (status) and $FF4A (data) to a DriveWire server over TCP. Give HOST:PORT, a PORT, or nothing for 127.0.0.1:65504. Off by default.")]
    // The colour knob of the television. The colours are worked out from the chip's voltages; the softer step
    // turns the colour signal down, see VdgColour.
    [MachineOption(Name = VdgColour.Option, Kind = MachineOptionKind.Enum, Default = VdgColour.Full, RequiresReset = false,
        Values = VdgColour.Values, ValueLabels = VdgColour.Labels, ValueDescriptions = VdgColour.ValueDescriptions,
        Description = VdgColour.Description)]
    [MachineHelp("Dragon")]
    public class Dragon32Machine : MachineBase, IGraphicsMachine, IInputMachine, IMatrixKeyboardMachine, IVirtualKeyboardMachine, IAudioMachine, ICartridgeMachine, IConfigurableMachine, ITapeDeckMachine,
        IPrinterMachine, IPrinterPortMachine, IScreenTextMachine
    {
        // ── Clocking ────────────────────────────────────────────────────────
        // PAL Dragon — 14.31818 MHz crystal ÷ 16 = 0.8949 MHz CPU clock.
        private const uint NominalCpuClockHz = 894_886;

        // ── Hardware ────────────────────────────────────────────────────────
        private readonly SystemBus.SystemBus _bus;
        private readonly CpuMC6809 _cpu;
        private readonly SpeedLimiter _speedLimiter;
        private readonly MC6883SAM _sam;
        private readonly MC6821PIA _pia0;
        private readonly MC6821PIA _pia1;

        // The printer port (PIA0 port B data, PIA1 PA1 strobe) and the lists IPrinterMachine and
        // IPrinterPortMachine hand out (the shared list).
        private readonly DragonPrinterPort _printerPort;
        private readonly PrinterPortList _printerList;

        private readonly MC6847VDG _vdg;
        private readonly DragonKeyboardMatrix _keyboard;
        private readonly DragonSoundChip _sound;
        private readonly CasTape _cassette;
        private readonly DragonJoystick _joystick;
        private readonly SoundMixer _soundMixer;
        private readonly DefaultExpansionHost _expansionHost;

        // ── Cartridge port, shared code with the Dragon 64: ROM carts, DragonDOS and its drives ──
        private readonly DragonCartridgePort _cartPort;

        // Becker port at $FF49/$FF4A (DriveWire over TCP). Off until --becker connects it.
        private readonly BeckerPort _becker = new BeckerPort(BeckerPort.DragonStatusAddress, "Becker");

        // ── Quick load (the "quick-load" machine option) ────────────────────
        private readonly DragonCassetteQuickLoader _quickLoader;
        // Records what the ROM sends to the cassette (DAC on PIA1 port A) onto the attached tape.
        private readonly CasTapeRecorder _recorder;
        // Address of the ROM's CasBitIn, read from the BASIC ROM's jump table.
        private readonly int _quickLoadBitIn;
        private bool _quickLoad;

        /// <summary>
        /// Quick load for <c>.cas</c> tapes (the <c>quick-load</c> machine option). Off by default.
        /// </summary>
        /// <remarks>
        /// When on, each time the CPU reaches the ROM's tape bit read routine, <see cref="DragonCassetteQuickLoader"/>
        /// makes the routine's tape reads without spending its cycles. When off, the ROM runs the routine itself.
        /// </remarks>
        public bool QuickLoad
        {
            get => _quickLoad;
            set => _quickLoad = value;
        }

        /// <summary>
        /// The printer port: the Centronics printer on PIA0 port B and PIA1 PA1.
        /// </summary>
        public DragonPrinterPort PrinterPort => _printerPort;

        /// <inheritdoc/>
        /// <remarks>
        /// One printer: the one on the printer port.
        /// </remarks>
        public IReadOnlyList<IPrinterDevice> Printers => _printerList.Printers;

        /// <inheritdoc/>
        /// <remarks>
        /// One port, id <c>parallel</c>: the Centronics printer port.
        /// </remarks>
        public IReadOnlyList<PortPrinter> PrinterPorts => _printerList.PrinterPorts;

        /// <summary>
        /// Strongly-typed CPU accessor.
        /// </summary>
        public CpuMC6809 Cpu6809 => _cpu;

        /// <summary>
        /// Direct VDG access for host framebuffer pulls.
        /// </summary>
        public MC6847VDG Vdg => _vdg;

        /// <summary>
        /// Keyboard matrix — call <see cref="MatrixKeyboardBase.KeyDown"/> / <see cref="MatrixKeyboardBase.KeyUp"/> from the host input layer.
        /// </summary>
        public DragonKeyboardMatrix Keyboard => _keyboard;

        /// <summary>
        /// Sound mixer output. Host audio driver calls <see cref="SoundMixer.Render"/>.
        /// </summary>
        public SoundMixer Mixer => _soundMixer;

        /// <summary>
        /// The sound output (DAC, analogue mux, 1-bit line), for tests and diagnostics.
        /// </summary>
        public DragonSoundChip Sound => _sound;

        /// <summary>
        /// Cassette tape reader. Guests read the tape through PIA1-PA0.
        /// </summary>
        public CasTape Cassette => _cassette;

        /// <summary>
        /// The Becker port at $FF49/$FF4A (DriveWire over TCP); off until the <c>becker</c> option connects it.
        /// </summary>
        public BeckerPort Becker => _becker;

        /// <summary>
        /// Analogue joystick interface (two ports, right + left). Hosts feed
        /// it indirectly through the machine's controller ports
        /// (<see cref="MachineBase.ControllerPorts"/>); this property exposes
        /// the state for tests + diagnostics.
        /// </summary>
        public DragonJoystick Joystick => _joystick;

        /// <summary>
        /// The currently-installed cartridge, or <c>null</c> when the slot is empty.
        /// </summary>
        public IExpansionCard? InstalledCartridge => _cartPort.InstalledCard;

        /// <summary>
        /// The MC6883 SAM — its display offset says which 512-byte page of RAM the VDG is showing.
        /// </summary>
        public MC6883SAM Sam => _sam;

        /// <inheritdoc/>
        IDisplayChip IGraphicsMachine.Display => _vdg;

        /// <inheritdoc/>
        ISoundMixer IAudioMachine.Mixer => _soundMixer;

        /// <inheritdoc/>
        void IInputMachine.KeyDown(HostKey key) => _keyboard.KeyDown(key);

        /// <inheritdoc/>
        void IInputMachine.KeyUp(HostKey key) => _keyboard.KeyUp(key);

        /// <inheritdoc/>
        void IInputMachine.SetTextInputMode(bool textInputActive) => _keyboard.TextInputActive = textInputActive;

        /// <inheritdoc/>
        void IMatrixKeyboardMachine.QueueChar(char c) => _keyboard.QueueChar(c);

        /// <summary>
        /// Returns an on-screen keyboard layout generated from the real Dragon key matrix.
        /// </summary>
        /// <returns>
        /// The Dragon keyboard as a <see cref="RetroCore.Abstractions.Input.KeyboardLayout"/>.
        /// </returns>
        RetroCore.Abstractions.Input.KeyboardLayout IVirtualKeyboardMachine.GetKeyboardLayout()
            => DragonKeyTops.Place(_keyboard.BuildKeyboardLayout("Dragon 32"), DragonKeyTops.Dragon32Colour, DragonKeyTops.Dragon32Case);

        /// <inheritdoc/>
        /// <remarks>
        /// The Dragon has exactly one printer port, always there, so the list never changes and
        /// the event is never raised.
        /// </remarks>
        public event PrinterListChangedHandler PrintersChanged
        {
            add => _printerList.PrintersChanged += value;
            remove => _printerList.PrintersChanged -= value;
        }

        /// <summary>
        /// Default constructor — 32 KB RAM, Dragon 32 BASIC ROM, keyboard + sound pre-wired.
        /// </summary>
        /// <remarks>
        /// The cartridge slot is registered but empty until <c>MountFile("cart", ...)</c> installs an <see cref="IExpansionCard"/>.
        /// </remarks>
        public Dragon32Machine()
            : this(BuildComponents())
        {
        }

        private Dragon32Machine((SystemBus.SystemBus bus, CpuMC6809 cpu) components)
            : base(components.bus, components.cpu)
        {
            _bus = components.bus;
            _cpu = components.cpu;

            // Throttle the MC6809 to the machine's one declared clock. CpuBase.DelayClockSpeedTicks
            // is called once per batch in the Run loop below. This used to be 890 000 Hz (carried
            // over from the old code) while everything else, the sound resampler included, counts
            // 894 886 cycles to the second; a throttle that fired would then run the machine 0.55%
            // slow and make 241 fewer samples a second than the host plays.
            CpuClockHz = NominalCpuClockHz;   // the machine-wide declared clock
            _cpu.ClockSpeed = NominalCpuClockHz;
            _speedLimiter = new SpeedLimiter(_cpu);

            _sam = new MC6883SAM(0xFFC0, 0x20, "SAM");
            _pia0 = new MC6821PIA(0xFF00, 0x04, "PIA0");
            _pia1 = new MC6821PIA(0xFF20, 0x04, "PIA1");
            _vdg = new MC6847VDG(name: "VDG", padding: VdgFieldPadding.LinesWithSync);
            _keyboard = new DragonKeyboardMatrix();
            _sound = new DragonSoundChip(NominalCpuClockHz);
            _cassette = new CasTape(NominalCpuClockHz);
            _sound.ConnectCassette(_cassette);
            _quickLoader = new DragonCassetteQuickLoader(_cassette, _cpu.Registers,
                address => _bus.ReadMemory(address), (address, value) => _bus.WriteMemory(address, value));
            _recorder = new CasTapeRecorder(_cassette, NominalCpuClockHz);
            _joystick = new DragonJoystick();
            _soundMixer = new SoundMixer(sampleRate: 44100, bufferSize: 512);

            // ── Memory map ──────────────────────────────────────────────────
            //  $0000-$7FFF — RAM (already installed by MachineBuilder, see BuildComponents)
            //  $8000-$BFFF — BASIC ROM overlay
            //  $C000-$FEFF — cartridge ROM overlay (disabled until inserted, task 6)
            //  $FF00-$FFFF — PIAs + SAM + vectors (vectors come from the ROM overlay's tail)
            // The BASIC ROM is the 16 KB file of the system slot (a ROM Manager pick or a file in the
            // ROMs folder). There is deliberately NO built-in ROM to fall back to: with no good file
            // the region is empty (all zero bytes) and the ROM report says what is missing, so the
            // host can tell the user.
            RomSlotResult[] romReport = DragonRomLookup.Resolve(typeof(Dragon32Machine));
            SetRomReport(romReport);
            byte[] basicRom = DragonRomLookup.BasicRomOrEmpty(romReport, "system");
            _bus.InstallOverlay(0x8000, 0xBFFF, basicRom, readOnly: true, "KernelROM", enabled: true);
            _quickLoadBitIn = DragonCassetteQuickLoader.BitInAddress(basicRom, 0x8000);

            // SAM vector mirror — the real MC6883 SAM decodes $FFF0-$FFFF and
            // remaps the read to $BFF0-$BFFF inside the BASIC ROM.  Without
            // this mirror the CPU's reset sequence reads $FFFE (reset vector)
            // from unmapped memory and PC lands at $FFFF.  Installing a
            // dedicated 16-byte overlay pulling from the ROM tail is the
            // simplest faithful emulation of that decode. The mirror MUST come
            // from the same ROM that was just installed.
            byte[] vectorMirror = new byte[16];
            System.Array.Copy(basicRom, basicRom.Length - 16, vectorMirror, 0, 16);
            _bus.InstallOverlay(0xFFF0, 0xFFFF, vectorMirror, readOnly: true, "VectorMirror", enabled: true);

            _bus.AttachMemoryDevice(_sam);
            _bus.AttachMemoryDevice(_pia0);
            _bus.AttachMemoryDevice(_pia1);
            // Off (claims no address) until the becker option connects it. $FF49/$FF4A sit beside the DragonDOS
            // controller's window ($FF40-$FF48), not inside it. Attached here, before any cartridge, so it is
            // found first while it is on.
            _bus.AttachMemoryDevice(_becker);

            // The VDG isn't memory-mapped — it reads display bytes through
            // an OnReadMemory callback, not the bus's memory mapper. Register
            // it for lifecycle tracking so the Cli chip browser (and any
            // other tool that enumerates the bus) can still see it.
            _bus.RegisterDevice(_vdg);

            // The Dragon sound chip is driven by PIA1 — not memory-mapped
            // directly. Register so the Cli chip browser surfaces it and so
            // `sound.list` activates on Dragon (gate is `chip:ISoundChip`).
            _bus.RegisterDevice(_sound);

            // ── Sound mixer registration ────────────────────────────────────
            _soundMixer.AddChip(_sound);

            // ── Event wiring (mirrors legacy PIAMapper verbatim) ────────────
            WireVdgToPia0Sync();
            WireVdgMemoryReads();
            WirePiaInterrupts();
            WirePia0Keyboard();
            WirePia1Sound();
            WirePia1Cassette();
            _printerPort = new DragonPrinterPort(_pia0, _pia1);
            _printerList = new PrinterPortList(_printerPort.Printer);
            WireSamOverlays();
            WireDragonJoystick();

            // ── Expansion-card host ─────────────────────────────────────────
            // Cartridge connector wiring (as in the Color Computer 2 service manual, pages 8
            // and 54, a machine with the same two PIAs; no Dragon drawing was seen):
            //   • Cart /CART (FIRQ) pin → PIA1 CB1 (the PIA latches the edge so the
            //     BASIC ROM autostart / DragonDOS PIA1-CRB bit-7 poll sees it, and
            //     raises CPU FIRQ via _pia1.OnInterrupt when CB1 ints are enabled).
            //   • Cart /NMI pin → CPU NMI line (level).
            //   • IRQ is owned by PIA0 and not exposed to carts.
            _expansionHost = new DefaultExpansionHost(
                bus: _bus,
                storage: Storage,
                raiseIRQ: null,
                raiseFIRQ: asserted => _pia1.SetControlLine(ControlPin.CB1,
                    asserted ? SignalEdge.LOW_HIGH : SignalEdge.HIGH_LOW),
                raiseNMI: asserted =>
                {
                    if (asserted) _cpu.RaiseInterrupt(IrqType.NMI);
                    else _cpu.ClearInterrupt(IrqType.NMI);
                },
                storageManager: StorageManager,
                addController: AddController);
            _cartPort = new DragonCartridgePort(this, _expansionHost);

            RegisterStorageSlots();

            // Hand the clocked chips to the DeviceScheduler. Must precede Reset().
            RegisterScheduledDevices();

            // Initial reset so PC = reset vector at $FFFE (pointing into the ROM overlay).
            Reset();
        }

        /// <summary>
        /// Register every clocked chip with the <see cref="MachineBase.DeviceScheduler"/>.
        /// </summary>
        /// <remarks>
        /// One scheduler tick is one MC6809 cycle: the scheduler is enabled at the declared
        /// clock and <c>Run</c> advances it with <c>ProcessTicks(cycles)</c>, so the VDG steps
        /// at the CPU rate exactly as the <c>_vdg.Tick(cycles)</c> hand-tick did. Hand-ticking
        /// a chip from the run loop is forbidden — the DeviceScheduler owns it.
        ///
        /// The VDG is ticked every cycle. The sound output is clocked every
        /// <see cref="DragonSoundFlushTicks"/> cycles only to hand the samples of a level that is
        /// not changing to the mixer on time; its timing comes from the cycle stamp on each PIA
        /// write, not from this clock. The SAM and the two PIAs are driven by bus accesses, not a
        /// clock; scheduling them would invent behaviour this machine never had.
        ///
        /// This machine was MISSED in the 2026-09-04 hand-tick sweep. The violator list was
        /// built by looking for machines with no scheduler, and the Dragon PACKAGE had one —
        /// but that was Dragon64. The 32 had neither a scheduler nor a registration, and went
        /// on hand-ticking. Worth remembering: "does the package schedule?" is not the same
        /// question as "does this machine schedule?".
        /// </remarks>
        private void RegisterScheduledDevices()
        {
            EnableDeviceScheduler(NominalCpuClockHz);

            RegisterDeviceByFrequency(_vdg, NominalCpuClockHz, "VDG");
            RegisterDeviceByInterval(_sound, DragonSoundFlushTicks, "Dragon Sound");
        }

        /// <summary>
        /// How often, in CPU cycles, the scheduler hands the sound output's samples to the mixer.
        /// </summary>
        /// <remarks>
        /// 256 cycles is about 0.29 ms, about 12.6 samples at 44.1 kHz. It sets only how soon a
        /// steady level reaches the mixer, not the timing of the sound.
        /// </remarks>
        internal const int DragonSoundFlushTicks = 256;

        /// <summary>
        /// The CPU cycle count now, used to time-stamp writes to the sound lines.
        /// </summary>
        /// <remarks>
        /// A PIA write happens inside <c>ExecuteOne</c>, before <c>Run</c> advances the scheduler by
        /// that instruction's cycles, so the stamp is the cycle the instruction started on. Every
        /// write is stamped the same way, so the spacing between changes is exact.
        /// </remarks>
        private long SoundTick => DeviceScheduler?.CurrentTick ?? 0;

        // ─── ITapeDeckMachine ───────────────────────────────────────────────

        /// <summary>
        /// The cassette deck behind the tape slot, for the tape counter.
        /// </summary>
        /// <param name="slotId">
        /// The slot id.
        /// </param>
        /// <param name="unit">
        /// The unit within the slot.
        /// </param>
        /// <returns>
        /// The cassette for slot "tape" unit 0, otherwise null.
        /// </returns>
        public ITapeDeck? GetTapeDeck(string slotId, int unit)
        {
            return unit == 0 && string.Equals(slotId, "tape", System.StringComparison.OrdinalIgnoreCase) ? _cassette : null;
        }

        // ─── IConfigurableMachine ───────────────────────────────────────────

        /// <summary>
        /// Applies the machine options.
        /// </summary>
        /// <remarks>
        /// Supports <c>--quick-load=true|false</c>, the form MachineOptionParser builds from the <c>quick-load</c> option,
        /// and <c>--becker[=HOST:PORT]</c>, which connects the Becker port ($FF49/$FF4A) to a DriveWire server; see
        /// <see cref="BeckerPort.ApplyOption"/>. <c>--colour=full|soft|none</c> sets how strong the colours of the
        /// picture are, from the next picture on; see <see cref="VdgColour"/>.
        /// </remarks>
        /// <param name="args">
        /// The option switches.
        /// </param>
        /// <exception cref="System.ArgumentException">
        /// The becker server cannot be reached, or there is no such colour choice.
        /// </exception>
        public void ConfigureFromArgs(string[] args)
        {
            _quickLoad = DragonCassetteQuickLoader.ParseQuickLoad(args, _quickLoad);
            VdgColour.Apply(_vdg, args);
            _becker.ApplyOption(args);
        }

        /// <summary>
        /// Reads the 32 x 16 text screen through the MC6847 (<see cref="MC6847VDG.ReadTextScreen"/>):
        /// the display RAM the SAM points the VDG at. A debug read.
        /// </summary>
        /// <returns>16 rows of 32 characters, or an empty array in a graphics mode.</returns>
        public string[] ReadScreenText() => _vdg.ReadTextScreen();

        // ─── MachineBase overrides ──────────────────────────────────────────

        /// <inheritdoc/>
        public override void Reset()
        {
            _sam.Reset();
            _pia0.Reset();
            _pia1.Reset();
            _printerPort.Reset();
            _vdg.Reset();
            _keyboard.Reset();
            _sound.Reset();
            _cassette.Reset();
            _joystick.Reset();
            _cpu.RaiseInterrupt(IrqType.RESET);
            _cpu.Reset();
            RunState = MachineRunState.Stopped;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Power-cycle: zero the 32 KB of RAM first, then reset. Clearing RAM wipes the BASIC ROM's
        /// warm-start flag so the ROM takes its COLD-start path (which probes the cartridge slot and
        /// autostarts an autostart cart). A warm <see cref="Reset"/> keeps the flag and a freshly
        /// inserted cart is not detected.
        /// </remarks>
        public override void ColdReset()
        {
            for (uint addr = 0x0000; addr <= 0x7FFF; addr++)
            {
                _bus.WriteMemory(addr, 0);
            }

            Reset();
        }

        /// <inheritdoc/>
        public override long Run(int maxInstructions) => RunScheduled(new BoardStep(this), maxInstructions);

        // One instruction, and the time it took for every chip. At a breakpoint no instruction runs: the CPU gives 0
        // cycles, so the chips stand still too.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void Step()
        {
            // Quick load: at the first instruction of CasBitIn the routine's tape reads are made at once and
            // the CPU returns to the caller, in place of this one instruction.
            if (_quickLoad && _cpu.Registers.State.PC == _quickLoadBitIn && _quickLoader.TryBitIn()) return;

            int cycles = _cpu.ExecuteOne();
            // One scheduler tick is one MC6809 cycle, so the VDG, which drives the VSYNC and HSYNC lines
            // into PIA0, steps at the CPU rate.
            DeviceScheduler?.ProcessTicks(cycles);
            _speedLimiter.Add(cycles);
        }

        // One turn of the shared run loop (MachineBase.RunScheduled).
        private readonly struct BoardStep : IScheduledCpuStep
        {
            private readonly Dragon32Machine _machine;

            public BoardStep(Dragon32Machine machine) => _machine = machine;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Execute() => _machine.Step();
        }

        // ─── Bus construction ───────────────────────────────────────────────

        private static (SystemBus.SystemBus bus, CpuMC6809 cpu) BuildComponents()
        {
            SystemBus.SystemBus bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.MC6809)
                .Memory()
                    .Ram(0x0000, 0x7FFF, "Main_RAM_32KB")
                .Build();

            CpuMC6809 cpu = new CpuMC6809(bus);
            return (bus, cpu);
        }

        // ─── Event wiring (split by region for readability) ─────────────────

        /// <summary>
        /// Wires VDG VSYNC/HSYNC edges to PIA0 CB1/CA1.
        /// </summary>
        /// <remarks>
        /// Inverted on the Dragon PCB — rising edge on the chip pin corresponds to falling edge on VDG sync.
        /// </remarks>
        private void WireVdgToPia0Sync()
        {
            _vdg.OnVsync += isActive =>
                _pia0.SetControlLine(ControlPin.CB1, isActive ? SignalEdge.HIGH_LOW : SignalEdge.LOW_HIGH);

            _vdg.OnHsync += isActive =>
                _pia0.SetControlLine(ControlPin.CA1, isActive ? SignalEdge.HIGH_LOW : SignalEdge.LOW_HIGH);
        }

        /// <summary>
        /// VDG fetches display data through the bus (whatever the SAM has mapped at that address).
        /// </summary>
        private void WireVdgMemoryReads()
        {
            _vdg.OnReadMemory += (ushort address, ref byte value) =>
            {
                value = _bus.ReadMemory(address);
            };
        }

        /// <summary>
        /// PIA0 IRQ to CPU IRQ, PIA1 IRQ to CPU FIRQ.
        /// </summary>
        private void WirePiaInterrupts()
        {
            _pia0.OnInterrupt += active =>
            {
                if (active) _cpu.RaiseInterrupt(IrqType.IRQ);
                else _cpu.ClearInterrupt(IrqType.IRQ);
            };

            _pia1.OnInterrupt += active =>
            {
                if (active) _cpu.RaiseInterrupt(IrqType.FIRQ);
                else _cpu.ClearInterrupt(IrqType.FIRQ);
            };
        }

        /// <summary>
        /// PIA0 Port B = keyboard columns (output), Port A = keyboard rows (input).
        /// </summary>
        private void WirePia0Keyboard()
        {
            _pia0.OnPortWrite += (PortType pt, byte value) =>
            {
                if (pt == PortType.PORT_B)
                    _keyboard.SetKeyboardColumn(value);
            };

            _pia0.OnPortRead += (PortType pt, ref byte value) =>
            {
                if (pt == PortType.PORT_A)
                {
                    // Joystick buttons share PA0 (right) / PA1 (left)
                    // with the keyboard scan; the comparator output sits on
                    // PA7 (never used by the keyboard — see DragonKeyboardMatrix).
                    // OverlayPortAByte forces those bits only when the host
                    // pressed the respective joystick line, so the keyboard
                    // scan still works when no joystick is in use.
                    value = _joystick.OverlayPortAByte(_pia0.IsPeeking ? _keyboard.PeekStrobedRows() : _keyboard.ReadKeyboardRow());
                }
            };
        }

        /// <summary>
        /// Wires PIA1 sound + VDG mode lines.
        /// </summary>
        /// <remarks>
        /// Port A = 6-bit DAC (PA2..PA7), Port B bit 1 = 1-bit sound, Port B bits 3-7 = VDG mode, CB2 = SOUND ENABLE.
        /// The mux source select is on PIA0 CA2/CB2, wired in <see cref="WireDragonJoystick"/>.
        /// </remarks>
        private void WirePia1Sound()
        {
            _pia1.OnPortWrite += (PortType pt, byte value) =>
            {
                switch (pt)
                {
                    case PortType.PORT_A:
                        // DAC on PA2-PA7 (6 bits, right-shifted by 2). The
                        // same DAC value also feeds the joystick comparator
                        // — the Dragon ROM steps the DAC and watches PA7 to
                        // measure each potentiometer.
                        byte dac6 = (byte)((value >> 2) & 0x3F);
                        _sound.WriteDac(dac6, SoundTick);
                        _joystick.SetDacFromPortA(value);
                        // The DAC is also the cassette output; the recorder times it while the motor runs.
                        _recorder.DacWrite(value, SoundTick);
                        break;
                    case PortType.PORT_B:
                        // Bit 1 = 1-bit sound. It drives the sound line only while PB1 is an
                        // output; as an input the pin floats and the line is left alone.
                        _sound.WriteSingleBit((_pia1.GetDataDirection(PortType.PORT_B) & 0x02) != 0,
                            (value & 0x02) != 0, SoundTick);
                        // PIA1-PB bits 7-3 = VDG mode pins (¬A/G, GM2, GM1,
                        // GM0/¬INT-EXT, CSS). The VDG decoder expects them
                        // right-justified (¬A/G = bit4 ... CSS = bit0), so shift
                        // down by 3. (The VDG does NOT shift internally — passing
                        // the unshifted bits made it read GM0 as ¬A/G, so graphics
                        // PMODEs rendered as alphanumeric garbage, and dropped CSS.)
                        _vdg.UpdateFromPia((byte)((value >> 3) & 0x1F));
                        break;
                }
            };

            _pia1.OnControlLine2Update += (PortType pt, bool value) =>
            {
                // CB2 = SOUND ENABLE: high puts the analogue mux output on the sound line.
                if (pt == PortType.PORT_B)
                    _sound.SetSoundEnable(value, SoundTick);
            };
        }

        /// <summary>
        /// PIA1-PA0 = cassette data bit (input); CA2 = cassette motor enable (output).
        /// </summary>
        private void WirePia1Cassette()
        {
            _pia1.OnPortRead += (PortType pt, ref byte value) =>
            {
                if (pt == PortType.PORT_A)
                {
                    // Bit 0 of PIA1 Port A reads the cassette waveform.
                    if (_pia1.IsPeeking ? _cassette.InputLevel : _cassette.ReadBit(SoundTick))
                        value |= 0b0000_0001;
                    else
                        value &= 0b1111_1110;
                }
            };

            _pia1.OnControlLine2Update += (PortType pt, bool active) =>
            {
                if (pt == PortType.PORT_A)
                {
                    // CA2 = cassette relay motor control (active HIGH).
                    // The recorder packs what is waiting before the cassette writes the tape file back.
                    if (active)
                    {
                        _cassette.StartCasetteMotor(SoundTick);
                        _recorder.MotorChanged(true);
                    }
                    else
                    {
                        _recorder.MotorChanged(false);
                        _cassette.StopCasetteMotor(SoundTick);
                    }
                }
            };
        }

        /// <summary>
        /// SAM register changes re-drive the VDG mode mirror.
        /// </summary>
        /// <remarks>
        /// Full ROM/cartridge overlay toggling for 64K mode lives on <see cref="Dragon64Machine"/>.
        /// </remarks>
        private void WireSamOverlays()
        {
            _sam.OnUpdateRegisters += regs =>
            {
                // Push the SAM VDG-mode + display-offset mirror to the VDG so its
                // internal mode decoder stays in lock-step with the SAM.
                _vdg.UpdateFromSam((byte)regs.VdgMode, (byte)regs.DisplayOffset);
            };
        }

        /// <summary>
        /// Bridge <see cref="MachineBase"/> joystick events to the
        /// <see cref="DragonJoystick"/> model, and connect PIA0 CA2 / CB2
        /// (the 4529 mux selects) to the model's axis / port selection.
        /// </summary>
        /// <remarks>
        /// Each stick position becomes the voltage on its potentiometer's wiper, 0 to 5 V, through
        /// the shared conversion (AnalogInput); the comparator compares it with the DAC's voltage.
        /// A d-pad press or a keyboard joystick key moves the stick to its end, a release centres
        /// it (the shared controller code). Buttons pull PA1 (left) and PA0 (right) low on a PIA0
        /// read.
        /// </remarks>
        private void WireDragonJoystick()
        {
            // PIA0 CA2 = axis select (X / Y). PIA0 CB2 = port select (right / left).
            // The same two lines are the select inputs of the analogue mux that feeds the sound
            // line: CA2 the low bit, CB2 the high bit (0 = DAC, 1 = cassette, 2 = cartridge, 3 = none).
            _pia0.OnControlLine2Update += (PortType pt, bool active) =>
            {
                if (pt == PortType.PORT_A)
                {
                    _joystick.SelectAxis(active);
                    _sound.SetMuxSelectLow(active, SoundTick);
                }
                else if (pt == PortType.PORT_B)
                {
                    _joystick.SelectPort(active);
                    _sound.SetMuxSelectHigh(active, SoundTick);
                }
            };

            // The two joystick sockets, through the shared controller code, socket 0 (the left
            // joystick, JOYSTK(0) and JOYSTK(1)) first, so pad 1 drives it and a port's index is
            // its socket. AnalogJoystick.Set turns the port state into the two voltages and the
            // button.
            ReadOnlySpan<ControllerPortInfo> sockets = _joystick.Ports;
            for (int socket = 0; socket < sockets.Length; socket++)
            {
                AddControllerPort(sockets[socket], OnJoystickPortChanged);
            }
        }

        // A joystick port changed: its place in the list is its socket.
        private void OnJoystickPortChanged(ControllerPort port)
        {
            _joystick.Set(port.Index, port.State);
        }

        // ─── Storage slots ──────────────────────────────────────────────────

        private void RegisterStorageSlots()
        {
            // The cart slot and the DragonDOS disk slot (one unit per WD2797 drive), the same port as
            // the Dragon 64 has. Mounting a disk inserts the DragonDOS cartridge when it is not in. See
            // DragonCartridgePort.
            _cartPort.RegisterSlots();

            // Tape slot — CasTape consumes .cas bytes and feeds the bit
            // stream back to PIA1-PA0 via the WirePia1Cassette event handlers.
            Storage.RegisterSlot(
                new StorageSlotDescriptor("tape", MachineMediaType.Tapes, 1,
                    "Cassette tape", new[] { ".cas" }, allowsNewFile: true),
                mountHandler: (_, stream, _, _) =>
                {
                    byte[] bytes = ReadAllBytes(stream);
                    if (bytes.Length == 0) return false;
                    _cassette.LoadFromBytes(bytes);
                    return true;
                },
                // A tape attached by path can be recorded on, and the path may be a new file: CSAVE creates it.
                mountFileHandler: (_, path, readOnly) => _cassette.AttachFile(path, readOnly),
                unmountHandler: _ =>
                {
                    _cassette.UnloadCasette();
                    return true;
                },
                isMountedHandler: _ => _cassette.IsMounted);
        }

        private static byte[] ReadAllBytes(System.IO.Stream stream)
        {
            if (stream is System.IO.MemoryStream ms)
                return ms.ToArray();
            using System.IO.MemoryStream copy = new System.IO.MemoryStream();
            stream.CopyTo(copy);
            return copy.ToArray();
        }

        // ─── ICartridgeMachine ────────────────────────────────────────────────

        /// <inheritdoc/>
        public System.Collections.Generic.IReadOnlyList<CartridgeDescriptor> BuiltInCartridges =>
            DragonCartridgePort.BuiltInCatalogue;

        /// <inheritdoc/>
        public string[] CartridgeFileExtensions => DragonCartridgePort.CartridgeExtensions;

        /// <inheritdoc/>
        public CartridgeInfo? CurrentCartridge => _cartPort.CurrentCartridge;

        /// <inheritdoc/>
        public bool InsertBuiltInCartridge(string id)
        {
            // DragonDOS is the only built-in. The Dragon 32 takes the same DragonDOS cartridge as the
            // Dragon 64; its ROM is the file of the dragondos ROM slot. With no file nothing is put in.
            if (!_cartPort.InsertBuiltIn(id)) return false;
            // A cartridge changes the memory map + autostart vector — cold-reboot so the ROM
            // re-runs its power-on cart probe and the new cartridge takes effect.
            ColdReset();
            return true;
        }

        /// <inheritdoc/>
        public bool InsertCartridgeFromFile(string path)
        {
            if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) return false;
            byte[] bytes = System.IO.File.ReadAllBytes(path);
            if (!_cartPort.Install(bytes, System.IO.Path.GetFileName(path), isBuiltIn: false))
                return false;
            // A cartridge changes the memory map + autostart vector — cold-reboot so the power-on
            // cart probe runs and the new cartridge takes effect.
            ColdReset();
            return true;
        }

        /// <inheritdoc/>
        public bool EjectCartridge()
        {
            if (_cartPort.InstalledCard == null) return false;
            _cartPort.Eject();
            // Cold-reboot so the machine comes back up clean without the (now removed) cartridge.
            ColdReset();
            return true;
        }

        /// <summary>
        /// Puts a floppy image in DragonDOS drive <paramref name="drive"/> (0..3) from a file,
        /// inserting the DragonDOS cartridge first if it is not in.
        /// </summary>
        /// <remarks>
        /// The WD2797 works out the .dsk, .vdk or .jvc geometry. Cold reset afterwards so the BASIC
        /// ROM finds the cartridge at power-on and starts DragonDOS.
        /// </remarks>
        /// <param name="drive">
        /// Drive number 0..3.
        /// </param>
        /// <param name="path">
        /// Path to the disk image.
        /// </param>
        /// <param name="writeProtected">
        /// When <c>true</c>, writes from the guest are refused.
        /// </param>
        /// <returns>
        /// <c>true</c> when the image was inserted and recognised.
        /// </returns>
        public bool MountDisk(byte drive, string path, bool writeProtected = false)
        {
            if (!System.IO.File.Exists(path)) return false;
            return _cartPort.MountDisk(drive, System.IO.Path.GetFileName(path),
                System.IO.File.ReadAllBytes(path), writeProtected);
        }
    }
}
