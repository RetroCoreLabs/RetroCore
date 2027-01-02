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
using RetroCore.Chips.Motorola.ACIA.MC6850;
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
using RetroCore.Machines.Dragon.Floppy;
using RetroCore.Machines.Dragon.Joystick;
using RetroCore.Machines.Dragon.Keyboard;
using RetroCore.Machines.Dragon.Printer;
using RetroCore.Machines.Dragon.Rom;
using RetroCore.Machines.Dragon.Sound;
using RetroCore.SystemBus;

namespace RetroCore.Machines.Dragon
{
    /// <summary>
    /// Emulates the Dragon 64 home computer (Dragon Data Ltd, 1983).
    /// </summary>
    /// <remarks>
    /// 1983 upgrade of the Dragon 32 with 64 KB RAM, MC6850 ACIA serial port, and a dual-ROM
    /// configuration (IC17 for 32K-compatible boot, IC18 for 64K-mode BASIC).
    ///
    /// Hardware deltas from <see cref="Dragon32Machine"/>:
    /// - RAM: 64 KB at $0000-$FFFF (up from 32 KB)
    /// - ACIA: MC6850 at $FF04-$FF07 drives an RS-232 port
    /// - BASIC ROM: two 16 KB chips, IC17 (the BASIC of the 32K mode) and IC18 (the BASIC of the 64K mode), both at
    ///   $8000-$BFFF in map type 0 of the SAM. PIA1-PB2 selects which of the two is there: 1, and the pin as an
    ///   input as it is after reset, selects IC17 (same layout as Dragon 32); 0 selects IC18.
    /// - 64K mode: <c>EXEC 48000</c> (or <c>EXEC</c> alone) runs the bootstrap of IC17 at $BF49. It selects IC18,
    ///   reads it word by word at $8000-$BEFF in map type 0 and writes each word $4000 higher in map type 1, and
    ///   then stays in map type 1: 64 KB of RAM (less the top 256 bytes) with the copy of IC18, which is
    ///   assembled for $C000, at $C000-$FEFF. ("Inside the Dragon", Smeed and Sommerville, 1983, appendix 5,
    ///   pages 333 to 335; the bootstrap itself in the Dragon ROM listing, DoBoot64.)
    ///
    /// Everything else matches Dragon 32 — same MC6809E, MC6883 SAM, twin MC6821 PIAs,
    /// MC6847 VDG, 8x7 keyboard matrix, cassette + cartridge slots.
    ///
    /// Reference: http://archive.worldofdragon.org/index.php?title=Memory_Map
    /// </remarks>
    [Machine(
        CpuClockHz = 894_886,
        FolderName = "Dragon64",
        WindowTitle = "Dragon 64 Emulator",
        Description = "Dragon 64 — 64 KB RAM + MC6850 ACIA + dual-bank BASIC ROM (Dragon Data Ltd, 1983).",
        ScreenWidth = 256, ScreenHeight = 192,
        XFactor = 2, YFactor = 2,
        Id = "dragon64",
        DisplayName = "Dragon 64",
        Family = "MC6809",
        Vendor = "Dragon Data",
        Tags = new[] { "micro", "6809", "dragon", "home-computer", "1983" })]
    [MediaDirectory(MachineMediaType.Cartridges, "Cartridges", "Dragon cartridge ROMs (.rom, .ccc)")]
    [MediaDirectory(MachineMediaType.Tapes, "Tapes", "Cassette tapes (.cas)")]
    [MediaDirectory(MachineMediaType.Disks, "Disks", "DragonDOS floppy images (.dsk, .vdk, .jvc)")]
    [MediaDirectory(MachineMediaType.Programs, "Programs", "Programs and BASIC source")]
    [CartridgeSupport(SupportsHotSwap = false, RequiresReset = true, FileExtensions = ".rom,.ccc")]
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "Dragon 64 BASIC ROMs (IC17 + IC18, 16 KB each)")]
    // REQUIRED system-ROM slots: the machine holds no ROM bytes of its own. IC17 (32K-compat BASIC)
    // and IC18 (64K-mode BASIC) are 16 KB files in the ROMs folder (or picked in the ROM Manager).
    // With no good file the machine is built with that ROM region empty, the slot is reported
    // missing in the ROM report, and the host tells the user which file to put where. Any 16 KB
    // image is taken (no checksum).
    [MachineRom("ic17", Required = true,
        Description = "Dragon 64 IC17 ROM — 32K-compat BASIC (16 KB).",
        Files = new[] { "dragon64ic17.rom", "d64ic17.rom", "dragon64_ic17.rom" },
        Sizes = new[] { 0x4000 },
        TestedMd5 = "5f0bee59710e55f5880e74890912ed78")]
    [MachineRom("ic18", Required = true,
        Description = "Dragon 64 IC18 ROM — 64K-mode BASIC (16 KB).",
        Files = new[] { "dragon64ic18.rom", "d64ic18.rom", "dragon64_ic18.rom" },
        Sizes = new[] { 0x4000 },
        TestedMd5 = "fd91edce7be5e7c2d88e46b76956a8aa")]
    // OPTIONAL DragonDOS slot: the ROM of the DragonDOS disk cartridge, 8 KB. The machine starts
    // without it; it is needed only to use the floppy drives. With no file, putting in the DragonDOS
    // cartridge or mounting a floppy fails and the log says which file is missing. The file is
    // looked for in this machine's ROMs folder and then in the Dragon 32's (see DragonRomLookup).
    [MachineRom("dragondos", Required = false,
        Description = "DragonDOS disk cartridge ROM (8 KB) — needed to use the floppy drives.",
        Files = new[] { "dragondos-1.0.rom", "ddos10.rom" },
        Sizes = new[] { 0x2000 },
        TestedMd5 = "1c965da49b6c5459b8353630aa1482e7")]
    // Quick load for .cas tapes. OFF by default: the tape then loads at real speed through the ROM's own routines.
    [MachineOption(Tab = MachineOptionTab.Media, Name = CasRomQuickLoader.OptionName, Kind = MachineOptionKind.Bool, Default = "false",
        Description = CasRomQuickLoader.OptionDescription)]
    // Optional MOOH cartridge (512 KB DAT + 65SPI + micro-SD + 64 KB banked ROM), switched on from the command line:
    //   machine.start dragon64 --args "--cart=mooh --cart-rom=<boot rom> --sd=<sd image>"
    // Without --cart=mooh the Dragon 64 is exactly the machine it was before.
    [MachineOption(Tab = MachineOptionTab.Media, Name = "cart", Default = "none", Values = "none|mooh",
        Description = "Cartridge fitted at power-on: none (empty slot, the default) or mooh (MOOH 512 KB RAM + SD card cartridge; needs --cart-rom).")]
    [MachineOption(Tab = MachineOptionTab.Media, Name = "cart-rom",
        Description = "EPROM image for the MOOH ROM socket (8, 16, 32 or 64 KB), for example the SDBOOT boot ROM. Not shipped with RetroCore.")]
    [MachineOption(Tab = MachineOptionTab.Media, Name = "sd",
        Description = "SD card image for the MOOH micro-SD slot (raw 512-byte blocks).")]
    [MachineOption(Tab = MachineOptionTab.Media, Name = "sd-readonly", Default = "false", Values = "true|false", Kind = MachineOptionKind.Bool,
        Description = "Mount the SD card image read-only: the card answers writes with a write error and the file is never changed.")]
    // Becker port (DriveWire over TCP) at $FF49/$FF4A, off unless asked for:
    //   machine.start dragon64 --args "--becker"   or   --becker=HOST:PORT
    [MachineOption(Tab = MachineOptionTab.Ports, Name = "becker", RequiresReset = false,
        Description = "Becker port: connect $FF49 (status) and $FF4A (data) to a DriveWire server over TCP. Give HOST:PORT, a PORT, or nothing for 127.0.0.1:65504. Off by default.")]
    // The colour knob of the television. The colours are worked out from the chip's voltages; the softer step
    // turns the colour signal down, see VdgColour.
    [MachineOption(Name = VdgColour.Option, Kind = MachineOptionKind.Enum, Default = VdgColour.Full, RequiresReset = false,
        Values = VdgColour.Values, ValueLabels = VdgColour.Labels, ValueDescriptions = VdgColour.ValueDescriptions,
        Description = VdgColour.Description)]
    [MachineHelp("Dragon")]
    public class Dragon64Machine : MachineBase, IGraphicsMachine, IInputMachine, IMatrixKeyboardMachine, IVirtualKeyboardMachine, IAudioMachine, ICartridgeMachine, IConfigurableMachine, ITapeDeckMachine,
        IPrinterMachine, IPrinterPortMachine, IScreenTextMachine
    {
        private const uint NominalCpuClockHz = 894_886;

        // Where the bootstrap of the 64K mode puts the copy of IC18 in RAM, and the address IC18 is assembled
        // for (Dragon ROM listing, DoBoot64: LDX #$8000, LDY #$C000; "Inside the Dragon", 1983, page 334).
        private const int Ic18RamCopyBase = 0xC000;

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

        private readonly MC6850ACIA _acia;
        private readonly MC6847VDG _vdg;
        private readonly DragonKeyboardMatrix _keyboard;
        private readonly DragonSoundChip _sound;
        private readonly CasTape _cassette;
        private readonly DragonJoystick _joystick;
        private readonly SoundMixer _soundMixer;
        private readonly DefaultExpansionHost _expansionHost;

        // NX32 512 KB RAM expansion (banks $8000-$FEFF via $FFBE/$FFBF). Always
        // present but inert until software writes $FFBF, so NitrOS-9 Level 1
        // (64 KB) is unaffected while Level 2 / >64 KB software can page it in.
        private readonly Nx32Expansion _nx32 = new Nx32Expansion();

        // The cartridge port, shared code with the Dragon 32: cartridge install/eject, DragonDOS and its drives.
        private readonly DragonCartridgePort _cartPort;

        // Becker port at $FF49/$FF4A (DriveWire over TCP). Off until --becker connects it.
        private readonly BeckerPort _becker = new BeckerPort(BeckerPort.DragonStatusAddress, "Becker");

        // ── Quick load (the "quick-load" machine option) ────────────────────
        private readonly CasRomQuickLoader _quickLoader;
        // Records what the ROM sends to the cassette (DAC on PIA1 port A) onto the attached tape.
        private readonly CasTapeRecorder _recorder;
        // The tape routines of each BASIC ROM, found through that ROM's jump table; null for a ROM that does not
        // hold the known routines. ApplyRomMapping gives the quick loader the ones of the BASIC that can run in
        // the map: IC17 at $8000, or the copy of IC18 in RAM at $C000.
        private readonly CasRomRoutines? _quickLoadIc17;
        private readonly CasRomRoutines? _quickLoadIc18;
        private bool _quickLoad;

        // The MOOH cartridge when --cart=mooh fitted it, else null. It is then also the card in _cartPort.
        private MoohCartridge? _mooh;

        // The "sd" storage slot is added the first time a MOOH is fitted and stays (slots are not removed).
        private bool _sdSlotRegistered;

        /// <summary>
        /// Quick load for <c>.cas</c> tapes (the <c>quick-load</c> machine option). Off by default.
        /// </summary>
        /// <remarks>
        /// When on, each time the CPU reaches one of the tape read routines of the BASIC ROM that is mapped,
        /// <see cref="CasRomQuickLoader"/> does the routine in one step, without spending its cycles. When off, the
        /// ROM runs the routine itself.
        /// </remarks>
        public bool QuickLoad
        {
            get => _quickLoad;
            set => _quickLoad = value;
        }

        /// <summary>
        /// The quick loader: which of the ROM's tape routines it does in one step.
        /// </summary>
        public CasRomQuickLoader QuickLoader => _quickLoader;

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

        private bool _rom32kModeActive = true;  // PIA1-PB2 default = 1 (32K-compat)

        // SAM TY (map-type) bit. false = TY=0 normal RAM/ROM map; true = TY=1
        // "all RAM" 64K map — the BASIC code ROMs vanish and $8000-$FEFF becomes
        // RAM. OS-9 / Flex switch this on (via $FFDF) to get the full 64 KB.
        // (MC6883 data sheet, figure 15, page 5-340: with TY=1 RAM goes up to $FEFF.)
        private bool _samAllRam;

        /// <summary>
        /// Strongly-typed CPU accessor.
        /// </summary>
        public CpuMC6809 Cpu6809 => _cpu;

        /// <summary>
        /// The NX32 512 KB RAM expansion (paged $8000-$FEFF via $FFBE/$FFBF).
        /// </summary>
        public Nx32Expansion Nx32 => _nx32;

        /// <summary>
        /// The MOOH cartridge, or null when it is not fitted (the default).
        /// </summary>
        public MoohCartridge? Mooh => _mooh;

        /// <summary>
        /// The Becker port at $FF49/$FF4A (DriveWire over TCP); off until the <c>becker</c> option connects it.
        /// </summary>
        public BeckerPort Becker => _becker;

        /// <summary>
        /// The VDG — framebuffer for host runners.
        /// </summary>
        public MC6847VDG Vdg => _vdg;

        /// <summary>
        /// The MC6883 SAM — its display offset says which 512-byte page of RAM the VDG is showing.
        /// </summary>
        public MC6883SAM Sam => _sam;

        /// <summary>
        /// Keyboard matrix — call <see cref="MatrixKeyboardBase.KeyDown"/> / <see cref="MatrixKeyboardBase.KeyUp"/> from the host input layer.
        /// </summary>
        public DragonKeyboardMatrix Keyboard => _keyboard;

        /// <summary>
        /// MC6850 ACIA at $FF04-$FF07 — Dragon 64 RS-232 port.
        /// </summary>
        /// <remarks>
        /// Hosts wire <see cref="MC6850ACIA.OnTransmitData"/> / <c>ReceiveData</c> to their serial transport.
        /// </remarks>
        public MC6850ACIA Acia => _acia;

        /// <summary>
        /// Sound mixer output.
        /// </summary>
        public SoundMixer Mixer => _soundMixer;

        /// <summary>
        /// The sound output (DAC, analogue mux, 1-bit line), for tests and diagnostics.
        /// </summary>
        public DragonSoundChip Sound => _sound;

        /// <summary>
        /// Cassette tape reader.
        /// </summary>
        public CasTape Cassette => _cassette;

        /// <summary>
        /// Analogue joystick interface (two ports). Hosts feed it indirectly
        /// through the machine's controller ports (<see cref="MachineBase.ControllerPorts"/>).
        /// </summary>
        public DragonJoystick Joystick => _joystick;

        /// <summary>
        /// The currently-installed cartridge, or <c>null</c> when the cart slot is empty.
        /// </summary>
        public IExpansionCard? InstalledCartridge => _cartPort.InstalledCard;

        /// <summary>
        /// True while PIA1-PB2 selects IC17, the BASIC ROM of the 32K mode; false while it selects IC18 (PB2 an output and low).
        /// </summary>
        public bool Rom32KModeActive => _rom32kModeActive;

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
            => DragonKeyTops.Place(_keyboard.BuildKeyboardLayout("Dragon 64"), DragonKeyTops.Dragon64Colour, DragonKeyTops.Dragon64Case);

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
        /// Default constructor — 64 KB RAM, IC17 at $8000 (boot mode), ACIA at $FF04, keyboard + sound pre-wired.
        /// </summary>
        public Dragon64Machine()
            : this(BuildComponents())
        {
        }

        private Dragon64Machine((SystemBus.SystemBus bus, CpuMC6809 cpu) components)
            : base(components.bus, components.cpu)
        {
            _bus = components.bus;
            _cpu = components.cpu;

            // Throttle the MC6809 to its real ~0.895 MHz clock. Ported
            // from Emulated.Machines/DragonData/Dragon64/Dragon64Machine.cs
            // (cpu.ClockSpeed = 890_000f — close enough; NuGet uses the
            // more accurate 894_886 Hz from NominalCpuClockHz).
            CpuClockHz = NominalCpuClockHz;   // the machine-wide declared clock
            _cpu.ClockSpeed = NominalCpuClockHz;
            _speedLimiter = new SpeedLimiter(_cpu);

            _sam = new MC6883SAM(0xFFC0, 0x20, "SAM");
            _pia0 = new MC6821PIA(0xFF00, 0x04, "PIA0");
            _pia1 = new MC6821PIA(0xFF20, 0x04, "PIA1");
            _acia = new MC6850ACIA(0xFF04, 0x04, "ACIA");
            _vdg = new MC6847VDG(name: "VDG", padding: VdgFieldPadding.ClockStopped);
            _keyboard = new DragonKeyboardMatrix();
            _sound = new DragonSoundChip(NominalCpuClockHz);
            _cassette = new CasTape(NominalCpuClockHz);
            _sound.ConnectCassette(_cassette);
            _quickLoader = new CasRomQuickLoader(_cassette, _bus, _cpu);
            _recorder = new CasTapeRecorder(_cassette, NominalCpuClockHz);
            _joystick = new DragonJoystick();
            _soundMixer = new SoundMixer(sampleRate: 44100, bufferSize: 512);

            // Wire the NX32 RAM expansion as a pre-overlay bus intercept so its
            // paged $8000-$FEFF window overrides the BASIC ROM + base RAM when
            // software maps it in (writes $FFBF). Inert otherwise.
            _bus.SetMemoryIntercept(_nx32);

            // ── Memory map ──────────────────────────────────────────────────
            //
            // CRITICAL: the ic17 slot must hold the genuine IC17 image (CRC-32 $60A4634C),
            // not a copy of IC18 (CRC-32 $17893A42). The code once carried an
            // IC18 duplicate under the IC17 name (see the legacy
            // EmulatedMachines.Dragon64Machine.ConfigureMemoryAndHardware note) — mapping IC18
            // at $8000-$BFFF puts its code at the wrong base address, JMP extended targets
            // become garbage, and the CPU wanders into the BASIC keyword table.
            //
            // Both BASIC ROMs answer at $8000-$BFFF in map type 0 of the SAM, one at a time: PIA1-PB2
            // selects IC17 (1) or IC18 (0), and the vectors at $FFF0-$FFFF come from the end of the
            // same chip. The bootstrap of the 64K mode in IC17 shows it (Dragon ROM listing, DoBoot64;
            // the bytes at $BF8E-$BFB8 of IC17): it clears PB2, looks for "64" ($3634) at $BFF0 and
            // answers ?FC ERROR when it is not there, and then reads the 64K BASIC from $8000 up. IC18
            // is assembled for $C000, where the bootstrap puts its copy in RAM; the chip itself is
            // never seen at $C000.
            // The ROMs are the 16 KB files of the ic17 and ic18 slots (ROM Manager picks or files in
            // the ROMs folder). There is deliberately NO built-in ROM to fall back to: with no good
            // file that region is empty (all zero bytes) and the ROM report says what is missing, so
            // the host can tell the user.
            RomSlotResult[] romReport = DragonRomLookup.Resolve(typeof(Dragon64Machine));
            SetRomReport(romReport);
            byte[] ic17 = DragonRomLookup.BasicRomOrEmpty(romReport, "ic17");
            byte[] ic18 = DragonRomLookup.BasicRomOrEmpty(romReport, "ic18");
            _quickLoadIc17 = DragonQuickLoad.Routines(romReport, "ic17", ic17, 0x8000);
            // The addresses IC18 is assembled for, which are the addresses of its copy in RAM.
            _quickLoadIc18 = DragonQuickLoad.Routines(romReport, "ic18", ic18, Ic18RamCopyBase);

            _bus.InstallOverlay(0x8000, 0xBFFF, ic17, readOnly: true, "KernelROM_IC17", enabled: true);
            _bus.InstallOverlay(0x8000, 0xBFFF, ic18, readOnly: true, "KernelROM_IC18", enabled: false);

            // Vector mirrors MUST come from the same ROM bytes installed above.
            byte[] ic17Mirror = new byte[16];
            System.Array.Copy(ic17, ic17.Length - 16, ic17Mirror, 0, 16);
            _bus.InstallOverlay(0xFFF0, 0xFFFF, ic17Mirror, readOnly: true, "VectorMirror_IC17", enabled: true);

            byte[] ic18Mirror = new byte[16];
            System.Array.Copy(ic18, ic18.Length - 16, ic18Mirror, 0, 16);
            _bus.InstallOverlay(0xFFF0, 0xFFFF, ic18Mirror, readOnly: true, "VectorMirror_IC18", enabled: false);

            _bus.AttachMemoryDevice(_sam);
            _bus.AttachMemoryDevice(_pia0);
            _bus.AttachMemoryDevice(_pia1);
            _bus.AttachMemoryDevice(_acia);
            // Off (claims no address) until the becker option connects it. $FF49/$FF4A sit beside the DragonDOS
            // controller's window ($FF40-$FF48), not inside it.
            _bus.AttachMemoryDevice(_becker);

            // VDG isn't memory-mapped (DMA-style memory reads via callback) —
            // register for lifecycle tracking so Cli chip browser sees it.
            _bus.RegisterDevice(_vdg);

            // Dragon sound chip is PIA1-driven, not memory-mapped — register
            // for chip-browser visibility and `sound.list` gate activation.
            _bus.RegisterDevice(_sound);

            _soundMixer.AddChip(_sound);

            // ── Event wiring ────────────────────────────────────────────────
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

            // Cartridge connector wiring (as in the Color Computer 2 service manual, pages 8
            // and 54, a machine with the same two PIAs; no Dragon drawing was seen):
            //   • The cart /CART (FIRQ) pin is wired to PIA1 CB1 — NOT straight to
            //     the CPU. The PIA latches the edge (so the BASIC ROM's autostart /
            //     DragonDOS poll of PIA1-CRB bit 7 sees it) and, when CB1 interrupts
            //     are enabled, raises the CPU FIRQ via _pia1.OnInterrupt (wired in
            //     WirePiaInterrupts). DragonDOS routes its /DRQ to this pin.
            //   • The cart /NMI pin goes directly to the CPU NMI line as a level.
            //   • IRQ is owned by PIA0 and not exposed to the cart slot.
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
            _cartPort.CardRemoved = OnCartridgeRemoved;

            // Device scheduler — drives the DragonDOS WD2797 with emulated time so
            // its Accurate /INTRQ completion timing advances. The FDC registers
            // itself with the scheduler when the DragonDOS cart is installed
            // (see DragonCartridgePort). ProcessTick is
            // pumped once per CPU cycle in Run().
            EnableDeviceScheduler(NominalCpuClockHz);

            // The VDG is the Dragon's system-clock SOURCE: its 50 Hz VSYNC drives
            // PIA0 CB1 (→ NitrOS-9's field-sync IRQ tick) and its per-scanline HSYNC
            // drives PIA0 CA1. Register it with the device scheduler at interval 1
            // (one Clock per CPU cycle) so the field-sync clock is ticked BY THE
            // SCHEDULER like every other timed chip — not hand-ticked outside it.
            // The VDG's Clock() is a per-cycle accumulator, so interval 1 reproduces
            // the old `_vdg.Tick(cycles)` exactly while making the clock a proper
            // scheduled device. (RegisterDeviceByInterval, not ByFrequency: the VDG
            // counts master cycles internally, unlike the RBV's per-frame counter.)
            RegisterDeviceByFrequency(_vdg, CpuClockHz, "VDG");

            // The sound output is clocked only to hand the samples of a steady level to the mixer
            // on time; its timing comes from the cycle stamp on each PIA write (see Dragon32Machine).
            RegisterDeviceByInterval(_sound, Dragon32Machine.DragonSoundFlushTicks, "Dragon Sound");

            RegisterStorageSlots();
            Reset();
        }

        /// <summary>
        /// Reads the 32 x 16 text screen through the MC6847 (<see cref="MC6847VDG.ReadTextScreen"/>):
        /// the display RAM the SAM points the VDG at. A debug read.
        /// </summary>
        /// <returns>16 rows of 32 characters, or an empty array in a graphics mode.</returns>
        public string[] ReadScreenText() => _vdg.ReadTextScreen();

        /// <inheritdoc/>
        public override void Reset()
        {
            _sam.Reset();
            _pia0.Reset();
            _pia1.Reset();
            _printerPort.Reset();
            _acia.Reset();
            _vdg.Reset();
            _keyboard.Reset();
            _sound.Reset();
            _cassette.Reset();
            _joystick.Reset();
            _nx32.Reset();   // NX32 paging off, bank 0
            _mooh?.Reset();  // MOOH DAT off, ROM bank 0, 65SPI reset (the SD card has no reset pin)
            // Power-on: PIA1 DDR = 0 → PB2 = input with external pull-up →
            // 32K-compat mode (IC17 visible at $8000-$BFFF, IC18 hidden); SAM TY=0
            // (normal RAM/ROM map, not the OS-9 all-RAM map).
            _rom32kModeActive = true;
            _samAllRam = false;
            ApplyRomMapping();
            _cpu.RaiseInterrupt(IrqType.RESET);
            _cpu.Reset();
            RunState = MachineRunState.Stopped;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Power-cycle: zero the 32 KB of lower RAM first, then reset. Clearing RAM wipes the BASIC
        /// ROM's warm-start flag so the ROM takes its COLD-start path — which is the path that probes
        /// the cartridge slot ("DK" signature) and autostarts DragonDOS. A warm <see cref="Reset"/>
        /// alone keeps the flag set and the cart is never detected.
        /// </remarks>
        public override void ColdReset()
        {
            ResetDeviceScheduler();    // time starts at power-on

            // Power the MOOH up first, so its DAT is off and the RAM clear below reaches the computer's own RAM, and
            // the SD card starts again in SD mode.
            _mooh?.PowerOn();

            for (uint addr = 0x0000; addr <= 0x7FFF; addr++)
            {
                _bus.WriteMemory(addr, 0);
            }

            Reset();
        }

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

        /// <inheritdoc/>
        public override long Run(int maxInstructions) => RunScheduled(new BoardStep(this), maxInstructions);

        // One instruction, and the time it took for every chip. At a breakpoint no instruction runs: the CPU gives 0
        // cycles, so the chips stand still too.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void Step()
        {
            // Quick load: at the first instruction of one of the ROM's tape read routines the routine is done at
            // once, in place of this one instruction. Not while the NX32 window covers the ROM.
            if (_quickLoad && _quickLoader.IsNearEntry(_cpu.Registers.State.PC) && !_nx32.WindowActive
                && DragonQuickLoad.Step(_cpu, _quickLoader))
            {
                return;
            }

            int cycles = _cpu.ExecuteOne();
            // One scheduler tick is one CPU clock. It drives the VDG (field sync and HSYNC) and the /INTRQ
            // timing of the DragonDOS WD2797.
            DeviceScheduler?.ProcessTicks(cycles);
            _speedLimiter.Add(cycles);
        }

        // One turn of the shared run loop (MachineBase.RunScheduled).
        private readonly struct BoardStep : IScheduledCpuStep
        {
            private readonly Dragon64Machine _machine;

            public BoardStep(Dragon64Machine machine) => _machine = machine;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Execute() => _machine.Step();
        }

        // ─── Bus construction ───────────────────────────────────────────────

        private static (SystemBus.SystemBus bus, CpuMC6809 cpu) BuildComponents()
        {
            // 64 KB RAM split into:
            //   $0000-$7FFF — lower 32 KB, fast-path (no overlay competition).
            //   $8000-$FEFF — upper 32 KB minus the top 256-byte I/O page,
            //                 useFastPath:false so the IC17 / IC18 ROM overlays
            //                 and the PIA / ACIA / SAM memory devices installed
            //                 via AttachMemoryDevice at $FF00-$FFDF shadow it.
            //                 Per feedback_vram_fastpath_shadow — fast-path RAM
            //                 would silently swallow overlay / device writes.
            //                 Top 256 bytes ($FF00-$FFFF) are always I/O +
            //                 vectors on the Dragon 64 — keeping RAM out of
            //                 that range lets the memory devices claim it.
            SystemBus.SystemBus bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.MC6809)
                .Memory()
                    .Ram(0x0000, 0x7FFF, "Lower_RAM_32KB")
                    .Ram(0x8000, 0xFEFF, "Upper_RAM_28KB_minus_IO", useFastPath: false)
                .Build();

            CpuMC6809 cpu = new CpuMC6809(bus);
            return (bus, cpu);
        }

        // ─── Event wiring (mirrors Dragon32Machine) ─────────────────────────

        private void WireVdgToPia0Sync()
        {
            _vdg.OnVsync += isActive =>
                _pia0.SetControlLine(ControlPin.CB1, isActive ? SignalEdge.HIGH_LOW : SignalEdge.LOW_HIGH);
            _vdg.OnHsync += isActive =>
                _pia0.SetControlLine(ControlPin.CA1, isActive ? SignalEdge.HIGH_LOW : SignalEdge.LOW_HIGH);
        }

        private void WireVdgMemoryReads()
        {
            // VDG video DMA must read DRAM, NOT the CPU's ROM overlay. In 64K mode
            // OS-9 points the SAM video base at $8000 — the CPU reads the IC17 BASIC
            // ROM there, but the screen OS-9 drew lives in the DRAM underneath (its
            // writes fall through the read-only overlay). ReadVideoMemory bypasses
            // the overlays so the VDG fetches that DRAM, exactly as the real SAM
            // video fetch does (MC6883 data sheet, figure 17: RAM is shared by MPU and VDG). Using
            // _bus.ReadMemory here rendered the BASIC keyword table instead of the
            // OS-9 console.
            _vdg.OnReadMemory += (ushort address, ref byte value) =>
            {
                value = _bus.ReadVideoMemory(address);
            };
        }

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
            // ACIA IRQ routes to the CPU IRQ line (shared with PIA0 on real hardware via open-drain wiring).
            _acia.OnIRQ += asserted =>
            {
                if (asserted) _cpu.RaiseInterrupt(IrqType.IRQ);
                else _cpu.ClearInterrupt(IrqType.IRQ);
            };
        }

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
                    // Joystick PA0 / PA1 / PA7 overlay — see DragonJoystick.OverlayPortAByte.
                    value = _joystick.OverlayPortAByte(_pia0.IsPeeking ? _keyboard.PeekStrobedRows() : _keyboard.ReadKeyboardRow());
                }
            };
        }

        private void WirePia1Sound()
        {
            _pia1.OnPortWrite += (PortType pt, byte value) =>
            {
                switch (pt)
                {
                    case PortType.PORT_A:
                        // DAC on PA2-PA7 (6 bits, right-shifted by 2). Shared with the joystick comparator on PIA0 PA7.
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
                        // PIA1-PB bits 7-3 carry the VDG mode pins (¬A/G, GM2,
                        // GM1, GM0/¬INT-EXT, CSS). The VDG's mode decoder expects
                        // them right-justified (¬A/G = bit4 ... CSS = bit0), so
                        // shift down by 3 — NOT just masked in place. Passing the
                        // unshifted bits made the decoder read GM0 as ¬A/G (so
                        // graphics PMODEs rendered as alphanumeric garbage) and
                        // dropped CSS entirely.
                        _vdg.UpdateFromPia((byte)((value >> 3) & 0x1F));
                        UpdateRomBankFromPia(value);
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
        /// The CPU cycle count now, used to time-stamp writes to the sound lines.
        /// </summary>
        /// <remarks>
        /// A PIA write happens inside <c>ExecuteOne</c>, before <c>Run</c> advances the scheduler by
        /// that instruction's cycles, so the stamp is the cycle the instruction started on. Every
        /// write is stamped the same way, so the spacing between changes is exact.
        /// </remarks>
        private long SoundTick => DeviceScheduler?.CurrentTick ?? 0;

        private void WirePia1Cassette()
        {
            _pia1.OnPortRead += (PortType pt, ref byte value) =>
            {
                if (pt == PortType.PORT_A)
                {
                    if (_pia1.IsPeeking ? _cassette.InputLevel : _cassette.ReadBit(SoundTick)) value |= 0b0000_0001;
                    else value &= 0b1111_1110;
                }
            };
            _pia1.OnControlLine2Update += (PortType pt, bool active) =>
            {
                if (pt == PortType.PORT_A)
                {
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

        private void WireSamOverlays()
        {
            _sam.OnUpdateRegisters += regs =>
            {
                // SAM TY (map-type) bit drives the ROM/RAM vs all-RAM map. OS-9
                // boots by setting TY=1 ($FFDF) → the BASIC code ROMs must vanish
                // so it can run its kernel/modules from RAM at $8000-$FEFF. We were
                // ignoring TY entirely, so OS-9 read the BASIC ROM where it expected
                // RAM and stalled at "NITROS9 BOOT".
                bool allRam = regs.MapType == MapType.Alternate;
                if (allRam != _samAllRam)
                {
                    _samAllRam = allRam;
                    ApplyRomMapping();
                }

                _vdg.UpdateFromSam((byte)regs.VdgMode, (byte)regs.DisplayOffset);
            };
        }

        /// <summary>
        /// Bridge <see cref="MachineBase"/> joystick events to the
        /// <see cref="DragonJoystick"/> model, and connect PIA0 CA2 / CB2
        /// (the 4529 mux selects) to axis / port selection.
        /// </summary>
        private void WireDragonJoystick()
        {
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

        // ── Dragon 64 ROM selection ────────────────────────────────────────
        //
        // PIA1-PB2 with DDR bit 2 = OUTPUT chooses which BASIC ROM answers at
        // $8000-$BFFF in map type 0 (Dragon ROM listing, MaskROMSEL = %00000100,
        // "ROM select output on Dragon 64", and DoBoot64):
        //   PB2 = 1 → IC17, the BASIC of the 32K mode; vectors from the end of IC17.
        //   PB2 = 0 → IC18, the BASIC of the 64K mode, there to be copied to RAM;
        //             vectors from the end of IC18.
        // The cartridge space at $C000-$FEFF is the same for both.
        // When DDR bit 2 = INPUT the external pull-up forces PB2 high, so
        // the machine starts with IC17 out of reset.
        //
        // Both ROMs and both vector mirrors are installed once, and the overlay
        // enables are set on every PIA1 Port B write.
        private void UpdateRomBankFromPia(byte pbValue)
        {
            byte ddrB = _pia1.GetDataDirection(PortType.PORT_B);
            bool ddrOutput = (ddrB & 0x04) != 0;
            bool pb2High = (pbValue & 0x04) != 0;
            // DDR=input → pull-up → IC17 active (32K-compat).
            bool select32K = !ddrOutput || pb2High;

            if (select32K == _rom32kModeActive) return;
            _rom32kModeActive = select32K;
            ApplyRomMapping();
        }

        /// <summary>
        /// Applies the ROM and RAM map that the two controls give together: PIA1-PB2 and the map type bit of the SAM.
        /// </summary>
        /// <remarks>
        /// The two controls:
        ///  - PIA1-PB2 selects which BASIC ROM answers at $8000-$BFFF, IC17 or IC18, when ROM is mapped at all.
        ///  - SAM TY (<see cref="_samAllRam"/>) selects map type 0 (RAM and ROM) or map type 1 (all RAM): with TY=1
        ///    the code ROMs are gone and $8000-$FEFF is RAM, the map the 64K BASIC and OS-9 run in.
        /// The reset and interrupt vectors at $FFF0-$FFFF always come from the end of the selected ROM: the SAM
        /// maps $FFE0-$FFFF from ROM in map type 1 as well (MC6883 data sheet, figure 15, page 5-340: S = 2).
        /// Safe to call again with nothing changed, from the PB2 path and from the SAM path.
        /// </remarks>
        private void ApplyRomMapping()
        {
            bool codeRom = !_samAllRam;   // TY=1 → no code ROM, full RAM $8000-$FEFF
            _bus.SetOverlayEnabled("KernelROM_IC17", codeRom && _rom32kModeActive);
            _bus.SetOverlayEnabled("KernelROM_IC18", codeRom && !_rom32kModeActive);

            // CARTRIDGE ROM must ALSO vanish in all-RAM mode. On the MC6883 SAM,
            // the TY=1 map makes EVERY CPU read of $0000-$FEFF select DRAM (device
            // select S=0) — the BASIC code ROMs AND the cartridge ROM at
            // $C000-$DFFF are all bypassed; ROM/cart selects (S=1/2/3/6) only occur
            // for $8000+ reads while TY=0. Without this, NitrOS-9 — which sets TY=1
            // ($FFDF) and runs its kernel from RAM at $C000-$FEFF — would read the
            // DragonDOS cart ROM (zero-padded above its 8 KB) where it expects the
            // relocated kernel RAM. SetOverlayEnabled is a no-op when no cart is
            // installed (the "CartROM" overlay simply does not exist), so this is
            // safe for the cartridge-less machine. The cartridge's own
            // Install/Uninstall still owns the enable across (un)plug; here we only
            // gate it by the live SAM TY map type.
            _bus.SetOverlayEnabled("CartROM", codeRom);

            _bus.SetOverlayEnabled("VectorMirror_IC17", _rom32kModeActive);

            // Quick load follows the BASIC that can run in the map. With ROM: the one of IC17 while IC17 is
            // selected, none while IC18 is (it is assembled for $C000 and only read there, as data). In the
            // all-RAM map: the one of IC18 at the addresses of its copy in RAM, whichever ROM is selected (a
            // reset in the 64K mode leaves PB2 an input), and the bytes of a routine are compared with memory
            // each time before it is stepped over, since RAM can hold anything.
            _quickLoader.Routines = codeRom ? (_rom32kModeActive ? _quickLoadIc17 : null) : _quickLoadIc18;
            _quickLoader.CheckMemory = !codeRom;
            _bus.SetOverlayEnabled("VectorMirror_IC18", !_rom32kModeActive);
        }

        // ─── Storage slots ──────────────────────────────────────────────────

        private void RegisterStorageSlots()
        {
            // The cart slot and the DragonDOS disk slot (one unit per WD2797 drive). Mounting a disk
            // inserts the DragonDOS cartridge when it is not in, as on a real Dragon. See DragonCartridgePort.
            _cartPort.RegisterSlots();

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

        // ─── Command-line options (IConfigurableMachine) ────────────────────

        /// <summary>
        /// Applies the machine's command-line options.
        /// </summary>
        /// <remarks>
        /// The tokens are the ones declared by the <c>[MachineOption]</c> attributes on this class, in the
        /// <c>--name=value</c> form <c>machine.start dragon64 --args "..."</c> and the retrocore-cli command line pass:
        ///
        /// - <c>--cart=mooh</c> fits the MOOH cartridge; it needs <c>--cart-rom=FILE</c>.
        ///   <c>--cart=none</c> takes it out again.
        /// - <c>--sd=FILE</c> puts an SD card image in the MOOH's micro-SD slot; <c>--sd-readonly=true</c>
        ///   mounts it read-only.
        /// - <c>--quick-load=true|false</c> switches quick load of <c>.cas</c> tapes (see <see cref="QuickLoad"/>).
        /// - <c>--colour=full|soft|none</c> sets how strong the colours of the picture are, from the next picture
        ///   on; see <see cref="VdgColour"/>.
        /// - <c>--becker[=HOST:PORT]</c> connects the Becker port ($FF49/$FF4A) to a DriveWire server; see
        ///   <see cref="BeckerPort.ApplyOption"/>.
        ///
        /// Tokens this machine does not know are ignored (the CLI demo hands over its whole command line). When the
        /// options changed the hardware the machine is power-cycled, so the BASIC ROM finds the cartridge at power-on.
        /// </remarks>
        /// <param name="args">
        /// The command-line tokens.
        /// </param>
        /// <exception cref="ArgumentException">
        /// An option value is wrong: an unknown cartridge, a missing file, --cart=mooh without --cart-rom, --sd
        /// without the MOOH, or a colour choice that is not there; or the becker server cannot be reached.
        /// </exception>
        public void ConfigureFromArgs(string[] args)
        {
            if (args == null) return;

            _quickLoad = CasRomQuickLoader.ParseQuickLoad(args, _quickLoad);
            VdgColour.Apply(_vdg, args);
            _becker.ApplyOption(args);

            string? cart = null;
            string? cartRom = null;
            string? sd = null;
            bool sdReadOnly = false;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (TryOptionValue(a, "--cart=", out string value))
                {
                    cart = value;
                }
                else if (TryOptionValue(a, "--cart-rom=", out value))
                {
                    cartRom = value;
                }
                else if (TryOptionValue(a, "--sd=", out value))
                {
                    sd = value;
                }
                else if (TryOptionValue(a, "--sd-readonly=", out value))
                {
                    if (!bool.TryParse(value, out sdReadOnly))
                    {
                        throw new ArgumentException("--sd-readonly: expected true or false, got '" + value + "'.");
                    }
                }
            }

            bool changed = false;
            if (cart != null)
            {
                if (string.Equals(cart, "mooh", StringComparison.OrdinalIgnoreCase))
                {
                    if (string.IsNullOrEmpty(cartRom))
                    {
                        throw new ArgumentException("--cart=mooh needs --cart-rom=<EPROM image>; RetroCore ships no MOOH boot ROM.");
                    }

                    if (!System.IO.File.Exists(cartRom))
                    {
                        throw new ArgumentException("--cart-rom: file not found: " + cartRom);
                    }

                    InstallMoohCartridge(System.IO.File.ReadAllBytes(cartRom));
                    changed = true;
                }
                else if (string.Equals(cart, "none", StringComparison.OrdinalIgnoreCase))
                {
                    if (_cartPort.InstalledCard != null)
                    {
                        _cartPort.Eject();
                        changed = true;
                    }
                }
                else
                {
                    throw new ArgumentException("--cart: unknown cartridge '" + cart + "'. Valid: none, mooh.");
                }
            }

            if (sd != null)
            {
                if (_mooh == null)
                {
                    throw new ArgumentException("--sd needs the MOOH cartridge (--cart=mooh).");
                }

                if (!MountSdCard(sd, sdReadOnly))
                {
                    throw new ArgumentException("--sd: could not mount " + sd);
                }

                changed = true;
            }

            if (changed)
            {
                ColdReset();
            }
        }

        /// <summary>
        /// Fits the MOOH cartridge in the cartridge slot, replacing any cartridge there.
        /// </summary>
        /// <remarks>
        /// The MOOH takes the slot, so the NX32 RAM window (an always-present part of this model, inert until
        /// software writes $FFBF) is taken off the bus and the MOOH DAT goes in front of it instead. The 65SPI is
        /// clocked by the device scheduler at the CPU clock. Call <see cref="MachineBase.ColdReset"/> afterwards to
        /// power on with it.
        /// </remarks>
        /// <param name="romImage">
        /// The EPROM image for the ROM socket.
        /// </param>
        /// <returns>
        /// The fitted cartridge.
        /// </returns>
        public MoohCartridge InstallMoohCartridge(byte[] romImage)
        {
            MoohCartridge mooh = new MoohCartridge(romImage, NominalCpuClockHz);
            // The port takes out the cartridge in it first (OnCartridgeRemoved undoes a MOOH that was there).
            _cartPort.InstallCard(mooh, isBuiltIn: false);
            _mooh = mooh;
            _bus.SetMemoryIntercept(mooh);
            if (DeviceScheduler != null)
            {
                DeviceScheduler.UnregisterDevice(mooh.Spi);
            }

            RegisterDeviceByFrequency(mooh.Spi, CpuClockHz, "MOOH-65SPI");
            RegisterSdSlot();
            // The SAM map type decides whether the cartridge ROM is visible; apply it to the new "CartROM" overlay.
            ApplyRomMapping();
            return mooh;
        }

        /// <summary>
        /// Puts an SD card image in the MOOH's micro-SD slot.
        /// </summary>
        /// <param name="path">
        /// The image file: raw 512-byte blocks.
        /// </param>
        /// <param name="readOnly">
        /// True to mount it read-only.
        /// </param>
        /// <returns>
        /// True when the image was mounted.
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// The MOOH cartridge is not fitted.
        /// </exception>
        public bool MountSdCard(string path, bool readOnly)
        {
            if (_mooh == null)
            {
                throw new InvalidOperationException("The SD card slot is on the MOOH cartridge, which is not fitted.");
            }

            return Storage.MountFile("sd", 0, path, readOnly);
        }

        private void RegisterSdSlot()
        {
            if (_sdSlotRegistered)
            {
                return;
            }

            _sdSlotRegistered = true;
            Storage.RegisterSlot(
                new StorageSlotDescriptor("sd", MachineMediaType.HardDisks, 1,
                    "MOOH micro-SD card (65SPI, select line 0)", new[] { ".img", ".sd" }),
                mountHandler: (_, stream, name, readOnly) =>
                {
                    byte[] bytes = ReadAllBytes(stream);
                    return bytes.Length > 0
                        && StorageManager.MountFromData(MoohCartridge.SdControllerId, 0, name ?? "sd", bytes, readOnly);
                },
                mountFileHandler: (_, path, readOnly) =>
                    StorageManager.Mount(MoohCartridge.SdControllerId, 0, path, readOnly),
                unmountHandler: _ =>
                {
                    StorageManager.Unmount(MoohCartridge.SdControllerId, 0);
                    return true;
                });
        }

        private static bool TryOptionValue(string arg, string prefix, out string value)
        {
            if (arg != null && arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                value = arg.Substring(prefix.Length);
                return true;
            }

            value = string.Empty;
            return false;
        }

        // ─── Cartridge removal (DragonCartridgePort.CardRemoved) ────────────

        /// <summary>
        /// Undoes what this machine wired for a cartridge that is leaving the port.
        /// </summary>
        /// <remarks>
        /// Called by the port for every way a cartridge leaves it: <c>--cart=none</c>, a ROM put in the cart slot, or
        /// a disk mount that brings in DragonDOS. When the MOOH leaves, its 65SPI stops being clocked and the NX32 RAM
        /// window goes back in front of the bus, as on the machine without the option.
        /// </remarks>
        /// <param name="card">
        /// The cartridge that is leaving.
        /// </param>
        private void OnCartridgeRemoved(IExpansionCard card)
        {
            if (card is MoohCartridge mooh)
            {
                if (DeviceScheduler != null) DeviceScheduler.UnregisterDevice(mooh.Spi);
                _bus.SetMemoryIntercept(_nx32);
                _mooh = null;
            }
        }

        // ─── ICartridgeMachine ────────────────────────────────────────────────

        /// <inheritdoc/>
        public IReadOnlyList<CartridgeDescriptor> BuiltInCartridges => DragonCartridgePort.BuiltInCatalogue;

        /// <inheritdoc/>
        public string[] CartridgeFileExtensions => DragonCartridgePort.CartridgeExtensions;

        /// <inheritdoc/>
        public CartridgeInfo? CurrentCartridge => _cartPort.CurrentCartridge;

        /// <inheritdoc/>
        public bool InsertBuiltInCartridge(string id)
        {
            // DragonDOS is the only built-in; its ROM is the file of the dragondos ROM slot. With no
            // file nothing is put in.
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
            // Cold-reboot so the inserted cartridge's autostart / DOS hooks are detected at power-on.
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
        /// Insert a floppy image into DragonDOS drive <paramref name="drive"/> (0..3)
        /// from a file path, auto-inserting the DragonDOS cartridge if necessary.
        /// The WD2797 auto-identifies the .dsk/.vdk/.jvc geometry.
        /// </summary>
        /// <param name="drive">Drive number 0..3.</param>
        /// <param name="path">Path to the disk image.</param>
        /// <param name="writeProtected">When <c>true</c>, guest writes are rejected.</param>
        /// <returns><c>true</c> when the image was inserted and recognised.</returns>
        public bool MountDisk(byte drive, string path, bool writeProtected = false)
        {
            if (!System.IO.File.Exists(path)) return false;
            return _cartPort.MountDisk(drive, System.IO.Path.GetFileName(path),
                System.IO.File.ReadAllBytes(path), writeProtected);
        }

        private static byte[] ReadAllBytes(System.IO.Stream stream)
        {
            if (stream is System.IO.MemoryStream ms)
                return ms.ToArray();
            using System.IO.MemoryStream copy = new System.IO.MemoryStream();
            stream.CopyTo(copy);
            return copy.ToArray();
        }
    }
}
