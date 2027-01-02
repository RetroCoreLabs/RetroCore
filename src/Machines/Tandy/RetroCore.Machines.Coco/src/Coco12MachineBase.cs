//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Chips.Motorola.PIA.MC6821;
using RetroCore.Chips.Motorola.SAM.MC6883;
using RetroCore.Chips.Motorola.Video.MC6847;
using RetroCore.CPU.Base;
using RetroCore.CPU.MC6809;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Expansion;
using RetroCore.Machines.Coco.Joystick;
using RetroCore.Machines.Coco.Keyboard;
using RetroCore.Machines.Coco.Rom;
using RetroCore.SystemBus;

namespace RetroCore.Machines.Coco
{
    /// <summary>
    /// Shared base for the VDG-based Color Computers (CoCo 1 and CoCo 2). Wires
    /// the MC6809 to the MC6883 SAM, two MC6821 PIAs, the MC6847 VDG and the
    /// CoCo keyboard matrix, and resolves the BASIC ROM(s) through the generic
    /// <see cref="RomManager"/>.
    /// </summary>
    /// <remarks>
    /// Hardware is essentially the same as the Dragon (the wiring here mirrors
    /// <c>Dragon32Machine</c>) with two differences: the CoCo keyboard matrix
    /// rotates the row order (<see cref="CocoKeyboardMatrix"/>), and the ROM map
    /// splits Extended Color BASIC (<c>$8000</c>) from Color BASIC (<c>$A000</c>)
    /// instead of a single 16 KB Dragon image (<see cref="CocoRomLoader"/>).
    ///
    /// The two joysticks are connected (<see cref="CocoJoystick"/>, one button each): the DAC on
    /// PIA1 PA2-PA7, the comparator on PIA0 PA7, the multiplexer on PIA0 CA2 and CB2, and the
    /// buttons on PIA0 PA0 and PA1. The cassette recorder is on PIA1 too
    /// (<see cref="CocoMachineBase.WireCassette"/>). Sound is left for a later phase.
    ///
    /// The cartridge slot holds a ROM only ($C000-$FEFF, the <c>cart</c> ROM
    /// slot, <c>--rom:cart=FILE</c>): no CART interrupt line. That is enough for
    /// a disk ROM such as HDB-DOS, which Extended Color BASIC finds by its "DK"
    /// signature. The disk interface ($FF40-$FF4B and its ROM) goes in with the
    /// first disk (<see cref="InsertDiskInterface"/>). The Becker port ($FF41/$FF42, DriveWire
    /// over TCP) is fitted and off by default; with HDB-DOS for the Becker port
    /// (<c>hdbdw3bck.rom</c>) in the slot, Disk BASIC runs from a DriveWire server.
    /// </remarks>
    // Becker port (DriveWire over TCP) at $FF41/$FF42, the same device and addresses as on the CoCo 3, off unless
    // asked for:
    //   machine.start coco2 --args "--becker"   or   --becker=HOST:PORT
    // [MachineOption] is inherited, so coco1 and coco2 both carry it. The cartridge ROM is the "cart" [MachineRom]
    // slot on each model (CocoVariants.cs), given with --rom:cart=FILE.
    [MachineOption(Tab = MachineOptionTab.Ports, Name = "becker", RequiresReset = false,
        Description = "Becker port: connect $FF41 (status) and $FF42 (data) to a DriveWire server over TCP. Give HOST:PORT, a PORT, or nothing for 127.0.0.1:65504. Off by default.")]
    // The colour knob of the television. The colours are worked out from the chip's voltages; the softer step
    // turns the colour signal down, see VdgColour.
    [MachineOption(Name = VdgColour.Option, Kind = MachineOptionKind.Enum, Default = VdgColour.Full, RequiresReset = false,
        Values = VdgColour.Values, ValueLabels = VdgColour.Labels, ValueDescriptions = VdgColour.ValueDescriptions,
        Description = VdgColour.Description)]
    public abstract class Coco12MachineBase : CocoMachineBase, IGraphicsMachine, IInputMachine, IMatrixKeyboardMachine, IVirtualKeyboardMachine, IConfigurableMachine, IScreenTextMachine
    {
        /// <summary>
        /// The machine option that picks the video chip of a CoCo 2.
        /// </summary>
        internal const string VdgOption = "vdg";

        /// <summary>
        /// The option's value for the MC6847T1, with small letters.
        /// </summary>
        internal const string VdgT1 = "mc6847t1";

        /// <summary>
        /// The option's value for the MC6847.
        /// </summary>
        internal const string VdgFirst = "mc6847";

        private const string VdgArg = "--" + VdgOption + "=";

        private readonly SystemBus.SystemBus _bus;
        private readonly SpeedLimiter _speedLimiter;
        private readonly MC6883SAM _sam;
        private readonly MC6821PIA _pia0;
        private readonly MC6821PIA _pia1;
        private readonly MC6847VDG _vdg;
        private readonly CocoKeyboardMatrix _keyboard;

        // The two joystick sockets: DAC on PIA1 port A, comparator and buttons on PIA0 port A,
        // multiplexer on PIA0 CA2 / CB2.
        private readonly CocoJoystick _joystick = new CocoJoystick(coco3: false);

        // Becker port at $FF41/$FF42 (DriveWire over TCP). Off until --becker connects it.
        private readonly BeckerPort _becker = new BeckerPort(BeckerPort.CocoStatusAddress, "Becker");

        // The cartridge ROM window $C000-$FEFF. One overlay is installed over this buffer at construction and a new
        // cartridge ROM is copied into it: bus overlays are only ever added, and the first one installed answers, so
        // a second overlay for a new ROM would leave the old one in front.
        private const string CartridgeOverlayName = "CartridgeROM";
        private readonly byte[] _cartridgeWindow = new byte[CocoRomLoader.CartridgeWindowSize];

        // The ROM of the disk interface, from the "disk" slot, and whether that is what is in the cartridge port. It
        // goes in only with the first disk, so that a machine without one starts as it always did.
        private byte[]? _diskRom;
        private bool _hasDiskInterface;

        // BASIC looks for a disk ROM only at a cold start.
        private bool _needsColdStart;

        // Highest-precedence per-slot ROM overrides (populated from --rom:slot=path).
        private readonly Dictionary<string, string> _romOverrides =
            new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Direct VDG access for host framebuffer pulls and tests.
        /// </summary>
        public MC6847VDG Vdg => _vdg;

        /// <summary>
        /// CoCo keyboard matrix — host input drives its KeyDown / KeyUp entry points.
        /// </summary>
        public CocoKeyboardMatrix Keyboard => _keyboard;

        /// <summary>
        /// Gets the two joystick sockets (right joystick = socket 0).
        /// </summary>
        public CocoJoystick Joystick => _joystick;

        /// <summary>
        /// The Becker port at $FF41/$FF42 (DriveWire over TCP); off until the <c>becker</c> option connects it.
        /// </summary>
        public BeckerPort Becker => _becker;

        /// <summary>
        /// True when a cartridge ROM is in the slot at $C000-$FEFF.
        /// </summary>
        public bool HasCartridgeRom => _bus.IsOverlayEnabled(CartridgeOverlayName);

        /// <inheritdoc/>
        IDisplayChip IGraphicsMachine.Display => _vdg;

        /// <inheritdoc/>
        void IInputMachine.KeyDown(HostKey key) => _keyboard.KeyDown(key);

        /// <inheritdoc/>
        void IInputMachine.KeyUp(HostKey key) => _keyboard.KeyUp(key);

        /// <inheritdoc/>
        void IInputMachine.SetTextInputMode(bool textInputActive) => _keyboard.TextInputActive = textInputActive;

        /// <inheritdoc/>
        void IMatrixKeyboardMachine.QueueChar(char c) => _keyboard.QueueChar(c);

        /// <inheritdoc/>
        KeyboardLayout IVirtualKeyboardMachine.GetKeyboardLayout()
            => _keyboard.BuildKeyboardLayout(ModelConfig.DisplayName);

        /// <summary>
        /// Construct a VDG-based CoCo for <paramref name="model"/> — builds the
        /// bus + CPU from the model config, wires the chips, resolves the BASIC
        /// ROM(s), and performs the initial reset.
        /// </summary>
        /// <param name="model">
        /// The CoCo 1 / CoCo 2 model to build.
        /// </param>
        protected Coco12MachineBase(CocoModel model)
            : this(BuildComponents(CocoModelConfigs.For(model)), CocoModelConfigs.For(model))
        {
        }

        private Coco12MachineBase((SystemBus.SystemBus bus, CpuMC6809 cpu) components, CocoModelConfig config)
            : base(components.bus, components.cpu, config)
        {
            _bus = components.bus;

            // Throttle the MC6809 to the model's real NTSC clock.
            Cpu6809.ClockSpeed = config.CpuClockHz;
            _speedLimiter = new SpeedLimiter(Cpu6809);

            // Same I/O map as the Dragon: PIA0 $FF00, PIA1 $FF20, SAM $FFC0.
            _sam = new MC6883SAM(0xFFC0, 0x20, "SAM");
            // The SAM selects PIA0 for all of $FF00-$FF1F and PIA1 for all of $FF20-$FF3F, so each PIA's four
            // registers repeat through 32 bytes. Color BASIC relies on that: it sets PIA0 up with LDX #PIA1 then
            // CLR -3,X / CLR -1,X / CLR -4,X, which write $FF1D, $FF1F and $FF1C (bas.asm reset code; the equates
            // reserve the PIA0 images at $FF04-$FF1F). With a 4-byte window those writes were lost, CRB kept its DDR
            // select, the IRQ handler's LDA $FF02 read the DDR, the 60 Hz flag was never cleared and only one IRQ ran.
            _pia0 = new MC6821PIA(0xFF00, 0x20, "PIA0");
            _pia1 = new MC6821PIA(0xFF20, 0x20, "PIA1");
            _vdg = new MC6847VDG(name: "VDG", part: config.VdgPart);
            _keyboard = new CocoKeyboardMatrix(ModelConfig.Model);

            _bus.AttachMemoryDevice(_sam);
            _bus.AttachMemoryDevice(_pia0);
            _bus.AttachMemoryDevice(_pia1);
            // Off (claims no address) until the becker option connects it.
            _bus.AttachMemoryDevice(_becker);
            // Off as well, until a disk goes in; after the Becker port, whose two addresses lie in its window.
            Fdc.IsEnabled = false;
            _bus.AttachMemoryDevice(Fdc);

            // The VDG reads display memory through an OnReadMemory callback, not
            // the bus mapper — register it so the Cli chip browser still sees it.
            _bus.RegisterDevice(_vdg);

            WireVdgToPia0Sync();
            WireVdgMemoryReads();
            WirePiaInterrupts();
            WirePia0Keyboard();
            WirePia1VdgMode();
            WireJoystick();
            WireSamOverlays();
            WireCassette(_pia1);
            WireDiskInterface(InsertDiskInterface);

            // Empty cartridge slot until a cart ROM is resolved: the window reads as unmapped.
            _bus.InstallOverlay(CocoRomLoader.CartridgeBase, CocoRomLoader.CartridgeEnd, _cartridgeWindow,
                readOnly: true, CartridgeOverlayName, enabled: false);

            // Resolve + install the BASIC ROM(s) (records a RomReport; a missing
            // required ROM is surfaced to the host, no silent fallback).
            TryAutoloadRoms(installBasic: true);

            // Hand the clocked chips to the DeviceScheduler. Must precede Reset().
            RegisterScheduledDevices();

            Reset();
        }

        /// <summary>
        /// Register every clocked chip with the <see cref="MachineBase.DeviceScheduler"/>.
        /// </summary>
        /// <remarks>
        /// One scheduler tick is one MC6809 cycle: the scheduler is enabled at the model's
        /// clock and <c>Run</c> advances it with <c>ProcessTicks(cycles)</c>. That replaces
        /// the <c>_vdg.Tick(cycles)</c> hand-tick that used to sit in the run loop, which is
        /// forbidden — the DeviceScheduler owns chip ticking.
        ///
        /// Only the VDG is registered because only the VDG was ever ticked. The SAM and the
        /// two PIAs are driven by bus accesses, not by a clock, so scheduling them here would
        /// be inventing behaviour the machine never had.
        /// </remarks>
        private void RegisterScheduledDevices()
        {
            EnableDeviceScheduler(ModelConfig.CpuClockHz);

            RegisterDeviceByFrequency(_vdg, ModelConfig.CpuClockHz, "VDG");
            RegisterDeviceByFrequency(Fdc, ModelConfig.CpuClockHz, "CoCo-FDC");
        }

        /// <summary>
        /// Reads the 32 x 16 text screen through the MC6847 (<see cref="MC6847VDG.ReadTextScreen"/>):
        /// the display RAM the SAM points the VDG at. A debug read.
        /// </summary>
        /// <returns>
        /// 16 rows of 32 characters, or an empty array in a graphics mode.
        /// </returns>
        public string[] ReadScreenText() => _vdg.ReadTextScreen();

        // ─── MachineBase overrides ──────────────────────────────────────────

        /// <inheritdoc/>
        public override void Reset()
        {
            _sam.Reset();
            _pia0.Reset();
            _pia1.Reset();
            _vdg.Reset();
            _keyboard.Reset();
            _joystick.Reset();
            Fdc.Reset();
            StopTape();
            Cpu6809.RaiseInterrupt(IrqType.RESET);
            Cpu6809.Reset();
            RunState = MachineRunState.Stopped;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Power-cycle: zero RAM first (wipes the BASIC ROM's warm-start flag so
        /// the cold-start path runs), then reset.
        /// </remarks>
        public override void ColdReset()
        {
            int visibleEnd = VisibleRamEnd(ModelConfig);
            for (uint addr = 0x0000; addr <= (uint)visibleEnd; addr++)
            {
                _bus.WriteMemory(addr, 0);
            }

            _needsColdStart = false;
            Reset();
        }

        /// <inheritdoc/>
        public override long Run(int maxInstructions) => RunScheduled(new BoardStep(this), maxInstructions);

        // One instruction, and the time it took for every chip. At a breakpoint no instruction runs: the CPU gives 0
        // cycles, so the chips stand still too.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void Step()
        {
            // Quick load: at the first instruction of one of the ROM's tape read routines the routine is done at
            // once, in place of this one instruction.
            if (TryQuickLoad()) return;

            int cycles = Cpu6809.ExecuteOne();
            // One scheduler tick is one MC6809 cycle, so the VDG, which drives the VSYNC and HSYNC lines
            // into PIA0, steps at the CPU clock.
            DeviceScheduler?.ProcessTicks(cycles);
            _speedLimiter.Add(cycles);
        }

        // One turn of the shared run loop (MachineBase.RunScheduled).
        private readonly struct BoardStep : IScheduledCpuStep
        {
            private readonly Coco12MachineBase _machine;

            public BoardStep(Coco12MachineBase machine) => _machine = machine;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Execute() => _machine.Step();
        }

        // ─── Bus construction ───────────────────────────────────────────────

        private static (SystemBus.SystemBus bus, CpuMC6809 cpu) BuildComponents(CocoModelConfig config)
        {
            // Visible RAM is capped at 32 KB for the VDG path; 64 KB machines
            // bank the upper half via the SAM TY bit (a later refinement).
            uint ramEnd = (uint)VisibleRamEnd(config);

            SystemBus.SystemBus bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.MC6809)
                .Memory()
                    .Ram(0x0000, ramEnd, "Main_RAM")
                .Build();

            CpuMC6809 cpu = new CpuMC6809(bus);
            return (bus, cpu);
        }

        /// <summary>
        /// Highest RAM address visible to the CPU in the VDG memory map (capped at <c>$7FFF</c>).
        /// </summary>
        /// <param name="config">
        /// The model the machine is built for.
        /// </param>
        /// <returns>
        /// The address of the last byte of RAM the CPU sees.
        /// </returns>
        private static int VisibleRamEnd(CocoModelConfig config)
        {
            int size = config.RamSizeBytes;
            if (size > 0x8000) size = 0x8000;   // cap visible RAM at 32 KB (SAM-TY banking handles the rest later)
            return size - 1;
        }

        // ─── IConfigurableMachine ───────────────────────────────────────────

        /// <summary>
        /// Applies the machine options.
        /// </summary>
        /// <remarks>
        /// Supports:
        ///
        /// - <c>--quick-load=true|false</c> switches quick load of <c>.cas</c> tapes (see
        ///   <see cref="CocoMachineBase.QuickLoad"/>).
        /// - <c>--vdg=mc6847t1</c> or <c>--vdg=mc6847</c> picks the video chip of a CoCo 2.
        /// - <c>--colour=full|soft|none</c> sets how strong the colours of the picture are, from the next picture
        ///   on; see <see cref="VdgColour"/>.
        /// - <c>--becker[=HOST:PORT]</c> connects the Becker port ($FF41/$FF42) to a DriveWire server; see
        ///   <see cref="BeckerPort.ApplyOption"/>.
        /// - <c>--rom:cart=FILE</c> puts a cartridge ROM (8 or 16 KB) in the slot at $C000 and power-cycles the
        ///   machine, so Extended Color BASIC finds a disk ROM at its cold start.
        ///
        /// Other tokens are ignored (the CLI demo hands over its whole command line).
        /// </remarks>
        /// <param name="args">
        /// The option switches.
        /// </param>
        /// <exception cref="System.ArgumentException">
        /// The becker value is wrong or its server cannot be reached; there is no such video chip in the model or
        /// no such colour choice; a
        /// <c>--rom:</c> override names a slot other than
        /// <c>cart</c> (the BASIC ROMs are read when the machine is built); or the cartridge file cannot be used.
        /// </exception>
        public void ConfigureFromArgs(string[] args)
        {
            if (args == null) return;

            ApplyQuickLoadOption(args);
            VdgColour.Apply(_vdg, args);
            _becker.ApplyOption(args);

            bool cartChanged = false;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a.StartsWith(VdgArg, System.StringComparison.OrdinalIgnoreCase))
                {
                    _vdg.Part = ReadVdgPart(a.Substring(VdgArg.Length).Trim());
                    continue;
                }
                if (!a.StartsWith("--rom:", System.StringComparison.OrdinalIgnoreCase)) continue;

                string rest = a.Substring("--rom:".Length);
                int eq = rest.IndexOf('=');
                if (eq <= 0) continue;

                string slot = rest.Substring(0, eq).Trim();
                string path = rest.Substring(eq + 1).Trim();
                if (!string.Equals(slot, "cart", System.StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(slot, "disk", System.StringComparison.OrdinalIgnoreCase))
                {
                    throw new System.ArgumentException(
                        $"--rom:{slot}: the CoCo 1/2 takes --rom:cart=FILE and --rom:disk=FILE only; its BASIC ROMs are read when the machine is built.");
                }

                if (path.Length > 0)
                {
                    _romOverrides[slot] = path;
                    cartChanged = true;
                }
            }

            if (cartChanged)
            {
                TryAutoloadRoms(installBasic: false);
                ColdReset();
            }
        }

        // The chip a --vdg value names. Only the CoCo 2 was made with either.
        private VdgPart ReadVdgPart(string value)
        {
            if (ModelConfig.Model != CocoModel.Coco2)
            {
                throw new System.ArgumentException(VdgArg + value + ": only the Color Computer 2 has a choice of video chip.");
            }
            if (string.Equals(value, VdgT1, System.StringComparison.OrdinalIgnoreCase)) return VdgPart.MC6847T1;
            if (string.Equals(value, VdgFirst, System.StringComparison.OrdinalIgnoreCase)) return VdgPart.MC6847;
            throw new System.ArgumentException(VdgArg + value + ": the video chip is " + VdgT1 + " or " + VdgFirst + ".");
        }

        // ─── ROM autoload ───────────────────────────────────────────────────

        // Resolves every ROM slot and records the report. installBasic is true only once, at construction: the BASIC
        // overlays cannot be replaced (see _cartridgeWindow), while the cartridge window is refilled in place.
        private void TryAutoloadRoms(bool installBasic)
        {
            IReadOnlyList<RomSlotResult> report = RomManager.Resolve(GetType(), _romOverrides);
            SetRomReport(report);

            byte[]? basic = null;
            byte[]? extBasic = null;
            RomSlotResult? cart = null;
            for (int i = 0; i < report.Count; i++)
            {
                RomSlotResult r = report[i];
                // Kept even when it did not resolve, so a failed --rom:cart can say why.
                if (string.Equals(r.Slot, "cart", System.StringComparison.OrdinalIgnoreCase))
                {
                    cart = r;
                    continue;
                }

                if (!r.IsSatisfied) continue;

                if (string.Equals(r.Slot, "disk", System.StringComparison.OrdinalIgnoreCase))
                    _diskRom = r.Data;
                else if (string.Equals(r.Slot, "basic", System.StringComparison.OrdinalIgnoreCase))
                    basic = r.Data;
                else if (string.Equals(r.Slot, "extbasic", System.StringComparison.OrdinalIgnoreCase))
                    extBasic = r.Data;
            }

            if (installBasic && basic != null)
            {
                CocoRomLoader.Install(_bus, basic, extBasic);

                // The BASIC overlays stay mapped for good, so the ROM's own bytes are what the CPU runs. An 8 KB
                // image is Color BASIC at $A000; a 16 KB one has Extended Color BASIC in front, from $8000.
                SetQuickLoadRom(basic, basic.Length >= CocoRomLoader.CombinedSize ? 0x8000 : 0xA000, mayRunFromRam: false);
            }

            if (cart != null && cart.IsSatisfied)
            {
                CocoRomLoader.FillCartridgeWindow(_cartridgeWindow, cart.Data);
                _bus.SetOverlayEnabled(CartridgeOverlayName, true);
            }
            else
            {
                if (cart != null && _romOverrides.ContainsKey("cart"))
                {
                    // Asked for by name and not usable: say why instead of booting without it.
                    throw new System.ArgumentException("--rom:cart: " + cart.Message);
                }

                _bus.SetOverlayEnabled(CartridgeOverlayName, false);
                if (_hasDiskInterface) FitDiskRom();
            }
        }

        /// <summary>
        /// Puts the disk interface into the cartridge port: its registers at $FF40-$FF4B and its ROM at $C000.
        /// </summary>
        /// <remarks>
        /// Source: Radio Shack, Color Computer Disk Interface Service Manual, 26-3022, pages 2 and 4. A ROM given
        /// with <c>--rom:cart</c> stays: it is then the ROM in the interface (a DOS other than Disk BASIC).
        /// </remarks>
        /// <returns>
        /// False when there is no ROM for it; the log says which file is missing.
        /// </returns>
        private bool InsertDiskInterface()
        {
            if (_hasDiskInterface) return true;
            if (!HasCartridgeRom)
            {
                if (_diskRom == null)
                {
                    RetroCore.Common.Logger.Log("[CoCo] The disk interface has no ROM: put disk11.rom (Disk Extended Color BASIC, 8 KB) in the Coco ROMs folder, or give --rom:disk=FILE.",
                        RetroCore.Common.Logger.LogLevel.Error);
                    return false;
                }
                FitDiskRom();
                _needsColdStart = Cpu6809.TotalInstructionsExecuted > 0;
            }
            Fdc.IsEnabled = true;
            _hasDiskInterface = true;
            return true;
        }

        private void FitDiskRom()
        {
            CocoRomLoader.FillCartridgeWindow(_cartridgeWindow, _diskRom!);
            _bus.SetOverlayEnabled(CartridgeOverlayName, true);
        }

        /// <inheritdoc/>
        protected override string? DiskNote(int unit)
        {
            string? note = base.DiskNote(unit);
            if (!_needsColdStart) return note;
            return "The disk interface is in the cartridge port now. Switch the machine off and on to start Disk BASIC."
                + (note == null ? string.Empty : " " + note);
        }

        // ─── Event wiring (ported from Dragon32Machine, CoCo keyboard) ───────

        /// <summary>
        /// Wires VDG VSYNC/HSYNC edges to PIA0 CB1/CA1 (inverted on the PCB).
        /// </summary>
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
                if (active) Cpu6809.RaiseInterrupt(IrqType.IRQ);
                else Cpu6809.ClearInterrupt(IrqType.IRQ);
            };

            _pia1.OnInterrupt += active =>
            {
                if (active) Cpu6809.RaiseInterrupt(IrqType.FIRQ);
                else Cpu6809.ClearInterrupt(IrqType.FIRQ);
            };
        }

        /// <summary>
        /// PIA0 Port B = keyboard columns (output), Port A = keyboard rows (input), with the joystick buttons and the comparator on the same port.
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
                    // PA0 / PA1 = the joysticks' buttons, PA7 = the comparator, on top of the
                    // keyboard rows like the real open-collector wiring (see AnalogJoystick).
                    value = _joystick.OverlayPortAByte(_pia0.IsPeeking ? _keyboard.PeekStrobedRows() : _keyboard.ReadKeyboardRow());
            };
        }

        /// <summary>
        /// The joysticks: PIA0 CA2 (SEL 1) and CB2 (SEL 2) pick the potentiometer, PIA1 port A
        /// bits 7-2 set the DAC the comparator compares it with (TRS-80 Color Computer Technical
        /// Reference Manual, 1981, page 30), and the two sockets are controller ports.
        /// </summary>
        private void WireJoystick()
        {
            _pia0.OnControlLine2Update += (PortType pt, bool active) =>
            {
                if (pt == PortType.PORT_A) _joystick.SelectAxis(active);
                else if (pt == PortType.PORT_B) _joystick.SelectPort(active);
            };

            _pia1.OnPortWrite += (PortType pt, byte value) =>
            {
                if (pt == PortType.PORT_A)
                    _joystick.SetDacFromPortA(value);
            };

            // The right joystick (socket 0) first, so pad 1 drives it and a port's index is its
            // socket.
            System.ReadOnlySpan<ControllerPortInfo> sockets = _joystick.Ports;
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

        /// <summary>
        /// PIA1 Port B bits 3-7 drive the VDG mode lines (CSS, GM0-2, *A/G).
        /// </summary>
        /// <remarks>
        /// Source: Radio Shack, Color Computer 2 Service Manual, 26-3026/3027, the schematic. With an MC6847T1,
        /// bit 4 (GM0) brings in the small letters, bit 5 (GM1) inverse text and bit 6 (GM2) the bright border.
        /// Sound (the 6-bit DAC on PA2-PA7 + 1-bit on PB1) is wired in a later phase.
        /// </remarks>
        private void WirePia1VdgMode()
        {
            _pia1.OnPortWrite += (PortType pt, byte value) =>
            {
                if (pt == PortType.PORT_B)
                {
                    // The VDG takes the five lines right-justified: bit 3 (CSS) as bit 0.
                    _vdg.UpdateFromPia((byte)((value >> 3) & 0x1F));
                }
            };
        }

        /// <summary>
        /// SAM register changes re-drive the VDG mode + display-offset mirror.
        /// </summary>
        private void WireSamOverlays()
        {
            _sam.OnUpdateRegisters += regs =>
            {
                _vdg.UpdateFromSam((byte)regs.VdgMode, (byte)regs.DisplayOffset);
            };
        }
    }
}
