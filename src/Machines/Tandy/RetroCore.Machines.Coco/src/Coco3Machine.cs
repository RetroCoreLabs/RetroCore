//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Storage;
using RetroCore.Chips.Motorola.Input;
using RetroCore.Chips.Motorola.PIA.MC6821;
using RetroCore.Chips.Motorola.SAM.MC6883;
using RetroCore.Chips.Motorola.Video.MC6847;
using RetroCore.Buses.ATA;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;
using RetroCore.CPU.Base;
using RetroCore.CPU.MC6809;
using RetroCore.Devices.ATA;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Expansion;
using RetroCore.Machines.Coco.Cartridge;
using RetroCore.Machines.Coco.Chips;
using RetroCore.Machines.Coco.Floppy;
using RetroCore.Machines.Coco.Joystick;
using RetroCore.Machines.Coco.Keyboard;
using RetroCore.SystemBus;

namespace RetroCore.Machines.Coco
{
    /// <summary>
    /// Tandy Color Computer 3 (1986) — MC6809E + GIME (TCC1014). The GIME owns
    /// the 512 KB physical RAM and presents a banked view to the CPU; the two
    /// MC6821 PIAs and an MC6883 SAM-compat register block remain for keyboard /
    /// sound / cassette and CoCo-2 compatibility.
    /// </summary>
    /// <remarks>
    /// Memory map:
    /// - <c>$0000-$FEFF</c> — banked RAM / ROM via the GIME MMU (<see cref="GimeBankedMemory"/>).
    /// - <c>$FF00-$FF03</c> PIA0, <c>$FF20-$FF23</c> PIA1.
    /// - <c>$FF90-$FFBF</c> — GIME control / MMU / palette (<see cref="GimeRegisters"/>).
    /// - <c>$FFC0-$FFDF</c> — SAM-compat registers.
    /// - <c>$FFF0-$FFFF</c> — 6809 vectors, from the Super ECB ROM tail.
    ///
    /// This phase boots Super Extended Color BASIC. Video (the GIME display
    /// generator) and NitrOS-9 land in a later phase. The 60 Hz vertical-border
    /// interrupt and the programmable timer are driven from the run loop so the
    /// ROM's interrupt-based timing keeps ticking even before the video generator
    /// exists.
    /// </remarks>
    [Machine(
        FolderName = "Coco",
        CpuClockHz = 894_886,
        WindowTitle = "Tandy Color Computer 3",
        Description = "Tandy Color Computer 3 (1986) — MC6809E @ 0.895 MHz, GIME (TCC1014) banking MMU + enhanced video, 512 KB RAM, Super Extended Color BASIC.",
        // The active display is GimeVideo, whose resolution changes at runtime
        // (256x192 legacy VDG, up to 640x225 native). ScreenWidth/Height = 0 tells
        // the SDL blitter to follow the chip's dynamic DisplayCapabilities and
        // re-create its texture on a mode change, instead of a fixed size.
        // XFactor/YFactor = 1 (square 1:1 pixels): the blitter does INTEGER-only
        // upscaling, so a smaller natural unit lets it pick a larger integer scale
        // that fills the window — e.g. a 320x200 desktop scales 3x to exactly fill
        // the default 960x600 window, instead of being stuck at 1x (640x400) and
        // letter-boxed when the unit is pre-doubled (XFactor=2 → natural 640x400).
        ScreenWidth = 0, ScreenHeight = 0,
        XFactor = 1, YFactor = 1,
        Id = "coco3",
        DisplayName = "Tandy Color Computer 3",
        Family = "MC6809",
        Vendor = "Tandy / Radio Shack",
        Tags = new[] { "micro", "6809", "coco", "coco3", "gime", "tandy", "home-computer", "1986" })]
    [MediaDirectory(MachineMediaType.Cartridges, "Cartridges", "CoCo cartridge ROMs (.rom, .ccc)")]
    [MediaDirectory(MachineMediaType.Tapes, "Tapes", "Cassette tapes (.cas)")]
    [MediaDirectory(MachineMediaType.Disks, "Disks", "Disk BASIC / NitrOS-9 floppy images (.dsk, .vdk, .jvc)")]
    [MediaDirectory(MachineMediaType.HardDisks, "HardDisks", "IDE / CompactFlash hard-disk images (.vhd, .img) for the Glenside IDE cart")]
    [MediaDirectory(MachineMediaType.Programs, "Programs", "Programs and BASIC source")]
    [MachineRom("system", Required = true,
        Description = "Super Extended Color BASIC + GIME ROM (32 KB).",
        Files = new[] { "coco3.rom", "coco3b.rom", "coco3p.rom" },
        Sizes = new[] { 0x8000 })]
    [MachineRom("disk", Required = false,
        Description = "Disk Extended Color BASIC / HDB-DOS controller ROM (8 KB) at $C000 — boots Disk BASIC / NitrOS-9 floppy, (hdblba) the Glenside IDE hard disk, or (hdbdw3bc3, with --becker) a DriveWire server.",
        Files = new[] { "disk11.rom", "disk10.rom", "fd502.rom", "hdblba.rom" },
        Sizes = new[] { 0x2000 })]
    // Host-cursor visibility, the same option the Macintosh offers (name and parsing shared
    // through AbsolutePointerOptions). gshell / MultiVue draw their own arrow from the joystick
    // reading the host pointer feeds, so the Windows arrow sits on top of it. On by default so
    // nothing changes until the user asks.
    [MachineOption(Name = AbsolutePointerOptions.HostCursor, Kind = MachineOptionKind.Bool, Default = "true", RequiresReset = false,
        Description = "Keep the Windows mouse cursor visible over the CoCo screen. Turn OFF for gshell / MultiVue, which draw their own arrow: the host hides its cursor over the display, and the first click holds the mouse for the machine (Ctrl+Alt+End gives it back).")]
    // Becker port (DriveWire over TCP) at $FF41/$FF42, off unless asked for:
    //   machine.start coco3 --args "--becker"                  (127.0.0.1:65504, the DriveWire 4 default)
    //   machine.start coco3 --args "--becker=HOST:PORT"
    // Boot NitrOS-9 from the DriveWire server with an HDB-DOS DriveWire Becker ROM in the disk slot (--rom:disk=...).
    [MachineOption(Tab = MachineOptionTab.Ports, Name = "becker", RequiresReset = false,
        Description = "Becker port: connect $FF41 (status) and $FF42 (data) to a DriveWire server over TCP. Give HOST:PORT, a PORT, or nothing for 127.0.0.1:65504. Off by default.")]
    public sealed class Coco3Machine : CocoMachineBase, IGraphicsMachine, IInputMachine, IMatrixKeyboardMachine, IVirtualKeyboardMachine, IPointerInputMachine, IConfigurableMachine, IHostCursorMachine
    {
        /// <summary>Backing field for <see cref="ShowHostCursor"/>; set by the <c>host-cursor</c> option.</summary>
        private bool _showHostCursor = true;

        /// <inheritdoc/>
        /// <remarks>
        /// True by default, which is how the host behaved before the option existed. BASIC draws
        /// no pointer at all, and that is where the machine starts.
        /// </remarks>
        public bool ShowHostCursor => _showHostCursor;

        // 60 Hz vertical-border interrupt cadence (the keyboard-scan / TIMER tick).
        private const int Frames = 60;
        private const int ThrottleBatchSize = 30000;

        private readonly SystemBus.SystemBus _bus;
        private readonly Gime _gime;
        private readonly MC6821PIA _pia0;
        private readonly MC6821PIA _pia1;
        private readonly MC6883SAM _sam;
        private readonly MC6847VDG _vdg;
        private readonly GimeVideo _gimeVideo;
        private readonly CocoDiskController _fdc;

        // Becker port at $FF41/$FF42 (DriveWire over TCP). Off until --becker connects it.
        private readonly BeckerPort _becker;
        private readonly CocoKeyboardMatrix _keyboard;

        // Standard 6809-era analogue joystick (shared with the Dragon). gshell /
        // MultiVue read their mouse as the RIGHT joystick (port 0) via the PIA0
        // PA7 DAC-comparator, so the host pointer is mapped onto it (see MovePointer).
        private readonly CocoJoystick _joystick;

        // Host-pointer accumulator, in GIME-native screen pixels. The CoCo joystick
        // is an ABSOLUTE 6-bit reading (0..63 across the whole screen), but the host
        // delivers relative deltas — so we integrate them here and clamp to the
        // current display extent, then scale to 0..63 for the right-joystick axes.
        private int _mouseAccX;
        private int _mouseAccY;

        // Reusable ATA (IDE / CompactFlash) channel + the Glenside cartridge that
        // maps it at $FF50-$FF58. Inert until a disk is mounted (HDB-DOS / NitrOS-9
        // hard-disk path). Shared Buses.ATA / Devices.ATA, not CoCo-specific.
        private readonly AtaBus _ideBus;
        private readonly CocoIdeCartridge _ide;

        private readonly int _cyclesPerFrame;
        private int _frameCycleAcc;
        private int _timerCycleAcc;

        // Wired-OR interrupt latches: the CPU IRQ line is driven by PIA0 OR the
        // GIME, the FIRQ line by PIA1 OR the GIME.
        private bool _gimeIrq;
        private bool _piaIrq;
        private bool _gimeFirq;
        private bool _piaFirq;

        private readonly Dictionary<string, string> _romOverrides =
            new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);

        /// <summary>The GIME chip — exposes the physical RAM, MMU and register state for the host video pull and tests.</summary>
        public Gime Gime => _gime;

        /// <summary>
        /// Legacy CoCo-compatible display (MC6847 VDG) reading the GIME RAM —
        /// renders the VDG-compatible text / semigraphics modes the ROM boots
        /// into. The GIME native modes are rendered by <see cref="GimeVideo"/>,
        /// which delegates legacy frames back to this VDG.
        /// </summary>
        public MC6847VDG Vdg => _vdg;

        /// <summary>
        /// The CoCo 3 video output — the GIME's own display generator. It renders
        /// the native graphics modes (to 640×225, 16-of-64 palette) and delegates
        /// CoCo-compatible (legacy) frames to <see cref="Vdg"/>. This is the
        /// machine's primary display.
        /// </summary>
        public GimeVideo GimeVideo => _gimeVideo;

        /// <summary>CoCo keyboard matrix.</summary>
        public CocoKeyboardMatrix Keyboard => _keyboard;

        /// <summary>
        /// Analogue joystick interface (two ports). gshell / MultiVue read their
        /// mouse as the right joystick (port 0). Hosts feed it indirectly through
        /// the machine's controller ports (<see cref="MachineBase.ControllerPorts"/>), or via the pointer path
        /// (<see cref="IPointerInputMachine.MovePointer"/>).
        /// </summary>
        public CocoJoystick Joystick => _joystick;

        /// <summary>The Disk BASIC floppy controller (WD179x) at $FF40-$FF4B.</summary>
        public CocoDiskController Fdc => _fdc;

        /// <summary>The Becker port at $FF41/$FF42 (DriveWire over TCP); off until the <c>becker</c> option connects it.</summary>
        public BeckerPort Becker => _becker;

        /// <summary>The CoCo IDE / CompactFlash cartridge (Glenside, $FF50-$FF58) — the reusable ATA channel.</summary>
        public CocoIdeCartridge Ide => _ide;

        /// <summary>
        /// Mount an IDE / CompactFlash hard-disk image into an ATA channel slot
        /// (0 = master, 1 = slave), backed by the machine's StorageManager. The
        /// drive geometry is derived from the image size; HDB-DOS / NitrOS-9 then
        /// drive it through the Glenside register window at $FF50-$FF58.
        /// </summary>
        /// <param name="slot">ATA channel slot: 0 (master) or 1 (slave).</param>
        /// <param name="imageName">Image filename (for the StorageManager mount).</param>
        /// <param name="imageBytes">Raw image bytes (a flat sector image / <c>.vhd</c> / <c>.img</c>).</param>
        /// <param name="writeProtected">When true, guest writes are rejected.</param>
        /// <returns>True when the image was mounted and the drive attached to the ATA channel.</returns>
        public bool MountIdeDisk(byte slot, string imageName, byte[] imageBytes, bool writeProtected = false)
        {
            if (StorageManager == null || slot > 1 || imageBytes == null || imageBytes.Length < AtaDevice.SectorSize)
                return false;

            string id = IdeControllerId(slot);
            AtaDiskConfig config = AtaDiskConfig.FromBytes(imageBytes.Length, model: "RETROCORE COCO IDE");
            AtaHardDisk disk = new AtaHardDisk(config, deviceId: slot);
            _ideBus.AttachDevice(disk, slot);

            // AddController wires the StorageManager block callbacks into the drive
            // (it implements IStorageCallbackReceiver); then mount the image so
            // those callbacks have backing data.
            if (!AddController(id, disk)) return false;
            return StorageManager.MountFromData(id, 0, imageName, imageBytes, writeProtected);
        }

        private static string IdeControllerId(byte slot)
            => "coco-ide" + slot.ToString(System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>
        /// Apply runtime configuration arguments. Supports the generic per-slot ROM
        /// override <c>--rom:&lt;slot&gt;=&lt;path&gt;</c> (used by the CLI
        /// <c>machine.rom &lt;slot&gt; &lt;path&gt;</c> command) — e.g.
        /// <c>--rom:disk=…\hdblba.rom</c> swaps the $C000 disk-controller cart from
        /// Disk BASIC to HDB-DOS LBA so the machine boots NitrOS-9 from the IDE.
        /// <c>--becker[=HOST:PORT]</c> connects the Becker port to a DriveWire server (see
        /// <see cref="BeckerPort.ApplyOption"/>).
        /// </summary>
        /// <param name="args">Whitespace-split argument tokens.</param>
        /// <exception cref="System.ArgumentException">The <c>becker</c> value is wrong or its server cannot be reached.</exception>
        public void ConfigureFromArgs(string[] args)
        {
            if (args == null) return;

            // Host-cursor choice. The CURRENT value is the fallback, so an argument list that
            // does not mention it (a ROM override) leaves it alone.
            _showHostCursor = AbsolutePointerOptions.ParseHostCursor(args, _showHostCursor);

            _becker.ApplyOption(args);

            bool changed = false;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (!a.StartsWith("--rom:", System.StringComparison.OrdinalIgnoreCase)) continue;

                string rest = a.Substring("--rom:".Length);
                int eq = rest.IndexOf('=');
                if (eq <= 0) continue;

                string slot = rest.Substring(0, eq).Trim();
                string path = rest.Substring(eq + 1).Trim();
                if (slot.Length > 0 && path.Length > 0)
                {
                    _romOverrides[slot] = path;
                    changed = true;
                }
            }

            if (changed)
            {
                // Re-resolve every slot with the new override(s) — this re-applies
                // _gime.Rom / _gime.CartRom — then power-cycle so the ROM re-runs.
                TryAutoloadRoms();
                Reset();
            }
        }

        /// <summary>
        /// Register the machine's mountable storage slots so the generic runners
        /// and host UI (<c>machine.mount</c> / <c>machine.slots</c>) can attach
        /// media: <c>disk</c> = the WD179x floppy drives, <c>ide</c> = the Glenside
        /// IDE / CompactFlash channel.
        /// </summary>
        private void RegisterStorageSlots()
        {
            Storage.RegisterSlot(
                new StorageSlotDescriptor("disk", MachineMediaType.Disks,
                    CocoDiskController.MaxDrives,
                    "CoCo Disk BASIC floppy drive (WD179x)", new[] { ".dsk", ".vdk", ".jvc" }),
                mountHandler: (unit, stream, name, readOnly) =>
                {
                    byte[] bytes = ReadStreamFully(stream);
                    return bytes.Length > 0 && MountDisk((byte)unit, name ?? "disk", bytes, readOnly);
                },
                unmountHandler: _ => true);

            Storage.RegisterSlot(
                new StorageSlotDescriptor("ide", MachineMediaType.HardDisks, 2,
                    "Glenside IDE / CompactFlash drive ($FF50) — HDB-DOS / NitrOS-9",
                    new[] { ".vhd", ".img" }),
                mountHandler: (unit, stream, name, readOnly) =>
                {
                    byte[] bytes = ReadStreamFully(stream);
                    return bytes.Length > 0 && MountIdeDisk((byte)unit, name ?? "ide", bytes, readOnly);
                },
                unmountHandler: _ => true);
        }

        private static byte[] ReadStreamFully(System.IO.Stream stream)
        {
            using System.IO.MemoryStream ms = new System.IO.MemoryStream();
            stream.CopyTo(ms);
            return ms.ToArray();
        }

        /// <summary>
        /// Mount a CoCo floppy image (.dsk / .jvc / .vdk) into a drive, backed by
        /// the machine's StorageManager. The WD179x auto-identifies the format and
        /// pulls sectors through the wired block callbacks.
        /// </summary>
        /// <param name="drive">Drive number 0..3.</param>
        /// <param name="imageName">Image filename (the extension drives format auto-ID).</param>
        /// <param name="imageBytes">Raw image bytes.</param>
        /// <param name="writeProtected">When true, guest writes are rejected.</param>
        /// <returns>True when the image was mounted and a recognised floppy inserted.</returns>
        public bool MountDisk(byte drive, string imageName, byte[] imageBytes, bool writeProtected = false)
        {
            if (StorageManager == null || drive >= CocoDiskController.MaxDrives) return false;
            WD17XXFDC? d = _fdc.GetDrive(drive);
            if (d == null) return false;

            if (!StorageManager.MountFromData(DriveControllerId(drive), 0, imageName, imageBytes, writeProtected))
                return false;
            return d.InsertMountedFloppy(writeProtected);
        }

        private static string DriveControllerId(byte drive)
            => "coco-floppy" + drive.ToString(System.Globalization.CultureInfo.InvariantCulture);

        /// <inheritdoc/>
        IDisplayChip IGraphicsMachine.Display => _gimeVideo;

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
        /// Host pointer → CoCo right-joystick mouse. gshell / MultiVue read their
        /// mouse as the right joystick's absolute position, so the host's relative
        /// deltas are integrated into a screen-pixel position, clamped to the current
        /// display extent, and turned into the right joystick's two voltages through
        /// the shared conversion (AnalogInput.Position, then AnalogInput.Microvolts).
        /// The left mouse button maps to the right joystick's button 1 (MultiVue
        /// "select"); the right button is unused (single-button protocol).
        /// </summary>
        /// <param name="deltaX">
        /// Horizontal pointer movement since the last event, in guest pixels; positive = right.
        /// </param>
        /// <param name="deltaY">
        /// Vertical pointer movement since the last event, in guest pixels; positive = down.
        /// </param>
        /// <param name="button1">
        /// <see langword="true"/> while the left mouse button is held (the select button).
        /// </param>
        /// <param name="button2">
        /// <see langword="true"/> while the right mouse button is held (ignored — the
        /// CoCo joystick has a single fire button).
        /// </param>
        void IPointerInputMachine.MovePointer(int deltaX, int deltaY, bool button1, bool button2)
        {
            // Current display extent (GIME native or legacy VDG). Fall back to a
            // nominal 320×200 if the generator has not produced a frame yet.
            int w = _gimeVideo.Capabilities.Width;
            int h = _gimeVideo.Capabilities.Height;
            if (w <= 1) w = 320;
            if (h <= 1) h = 200;

            // Integrate the relative deltas into an absolute screen position and
            // clamp to the visible area (the joystick reading is absolute).
            _mouseAccX += deltaX;
            _mouseAccY += deltaY;
            if (_mouseAccX < 0) _mouseAccX = 0;
            else if (_mouseAccX > w - 1) _mouseAccX = w - 1;
            if (_mouseAccY < 0) _mouseAccY = 0;
            else if (_mouseAccY > h - 1) _mouseAccY = h - 1;

            // The absolute position as a stick position, then as the voltages of the RIGHT
            // joystick (socket 0), the one gshell uses for the mouse.
            _joystick.SetMicrovolts(0, 0, AnalogInput.Microvolts(AnalogInput.Position(_mouseAccX, w - 1), 0, AnalogJoystick.SupplyMicrovolts));
            _joystick.SetMicrovolts(0, 1, AnalogInput.Microvolts(AnalogInput.Position(_mouseAccY, h - 1), 0, AnalogJoystick.SupplyMicrovolts));
            _joystick.SetButton(0, 1, button1); // left button = select
        }

        /// <summary>Construct a CoCo 3 — GIME + 512 KB RAM, ROM resolved at construction.</summary>
        public Coco3Machine()
            : this(BuildComponents(CocoModelConfigs.For(CocoModel.Coco3)), CocoModelConfigs.For(CocoModel.Coco3))
        {
        }

        private Coco3Machine((SystemBus.SystemBus bus, CpuMC6809 cpu, Gime gime) components, CocoModelConfig config)
            : base(components.bus, components.cpu, config)
        {
            _bus = components.bus;
            _gime = components.gime;
            _cyclesPerFrame = (int)(config.CpuClockHz / Frames);

            Cpu6809.ClockSpeed = config.CpuClockHz;

            _pia0 = new MC6821PIA(0xFF00, 0x04, "PIA0");
            _pia1 = new MC6821PIA(0xFF20, 0x04, "PIA1");
            _sam = new MC6883SAM(0xFFC0, 0x20, "SAM");
            _vdg = new MC6847VDG(name: "VDG");
            _gimeVideo = new GimeVideo(_gime, _vdg);
            _fdc = new CocoDiskController();
            _becker = new BeckerPort(BeckerPort.CocoStatusAddress, "Becker");
            // The FDC keeps its default Accurate timing and is clocked by the
            // DeviceScheduler (RegisterScheduledDevices), so each data byte and
            // the end-of-command /INTRQ arrive at the WD179x's own pace. Instant
            // completion raised /INTRQ (and so the NMI) in the same instant the
            // last data byte was read, before Disk BASIC's HALT-mode loop could
            // store it: the last byte of every sector was lost, which broke the
            // DOS command's load of the NitrOS-9 kernel track.
            _keyboard = new CocoKeyboardMatrix();
            _joystick = new CocoJoystick(coco3: true);

            // Reusable ATA channel + Glenside IDE cartridge ($FF50-$FF58). Always
            // mapped (a free I/O region) but inert until MountIdeDisk attaches a
            // drive — the Glenside IDE is polled, so no interrupt is wired.
            _ideBus = new AtaBus();
            _ide = new CocoIdeCartridge(_ideBus);
            DebugBuses.Register("IDE", BusKind.Ata, _ideBus);   // discoverable by the bus-debug UI / tests

            _bus.AttachMemoryDevice(_pia0);
            _bus.AttachMemoryDevice(_pia1);
            _bus.AttachMemoryDevice(_sam);
            // The Becker port goes in before the floppy controller: the controller's window ($FF40-$FF4B) covers
            // $FF41/$FF42 too, and the bus gives an address to the first device that claims it. While the port is
            // off it claims nothing, so the controller is exactly as before.
            _bus.AttachMemoryDevice(_becker);
            _bus.AttachMemoryDevice(_fdc);
            _bus.AttachMemoryDevice(_ide);
            // The GIME's chip-browser face is the GimeRegisters facet (attached
            // above as a memory device); the core itself is not separately
            // registered, so chip.list shows a single "GIME TCC1014" entry.
            _bus.RegisterDevice(_vdg);
            _bus.RegisterDevice(_gimeVideo);

            // Register each WD179x drive as its own single-unit block controller
            // (coco-floppy0..N) so the StorageManager can back it with a .dsk image.
            for (byte d = 0; d < CocoDiskController.MaxDrives; d++)
            {
                WD17XXFDC? drive = _fdc.GetDrive(d);
                if (drive != null) AddController(DriveControllerId(d), drive);
            }

            WirePia0Keyboard();
            WireJoystick();
            WirePiaInterrupts();
            WireVdgToPia0Sync();
            WireGimeInterrupts();
            WireLegacyVideo();
            WireFloppyInterrupts();
            RegisterStorageSlots();

            TryAutoloadRoms();

            // Hand the clocked chips to the DeviceScheduler. Must precede Reset().
            RegisterScheduledDevices();

            Reset();
        }

        /// <summary>
        /// Register every clocked chip with the <see cref="MachineBase.DeviceScheduler"/>.
        /// </summary>
        /// <remarks>
        /// One scheduler tick is one MC6809 cycle: the scheduler is enabled at the model's
        /// clock and <c>Run</c> advances it with <c>ProcessTicks(cycles)</c>, so the VDG steps
        /// at the CPU clock exactly as the <c>_vdg.Tick(cycles)</c> hand-tick did. Hand-ticking
        /// a chip from the run loop is forbidden — the DeviceScheduler owns it.
        ///
        /// <c>DriveGimeTiming</c> is deliberately NOT moved here: it is machine-level frame
        /// accounting, not a chip tick.
        ///
        /// The floppy controller is clocked here once per CPU cycle, so its Accurate timing
        /// (byte-by-byte /DRQ and the end-of-command /INTRQ) runs in emulated time. A halted
        /// CPU still advances one cycle per step, so the controller keeps running while Disk
        /// BASIC's HALT-mode read waits for the next byte.
        /// </remarks>
        private void RegisterScheduledDevices()
        {
            EnableDeviceScheduler(ModelConfig.CpuClockHz);

            RegisterDeviceByFrequency(_vdg, ModelConfig.CpuClockHz, "VDG");
            RegisterDeviceByFrequency(_fdc, ModelConfig.CpuClockHz, "CoCo-FDC");
            // The IDE channel lets a drive's busy time pass on its clock; without it a
            // command written to the drive is never carried out (AtaBus.ClockHz).
            RegisterDeviceByFrequency(_ideBus, AtaBus.ClockHz, "IDE channel");
        }

        // ─── MachineBase overrides ──────────────────────────────────────────

        /// <inheritdoc/>
        public override void Reset()
        {
            _gime.Reset();
            _pia0.Reset();
            _pia1.Reset();
            _sam.Reset();
            _vdg.Reset();
            _gimeVideo.Reset();
            _fdc.Reset();
            _ide.Reset();
            _keyboard.Reset();
            _joystick.Reset();
            // Re-centre the synthesised mouse pointer (centre of a nominal screen).
            _mouseAccX = 160;
            _mouseAccY = 100;
            _frameCycleAcc = 0;
            _timerCycleAcc = 0;
            Cpu6809.RaiseInterrupt(IrqType.RESET);
            Cpu6809.Reset();
            RunState = MachineRunState.Stopped;
        }

        /// <inheritdoc/>
        /// <remarks>Power-cycle: zero the GIME's physical RAM, then reset.</remarks>
        public override void ColdReset()
        {
            System.Array.Clear(_gime.Ram, 0, _gime.Ram.Length);
            Reset();
        }

        /// <inheritdoc/>
        public override long Run(int maxInstructions)
        {
            EnterRunning();
            long executed = 0;
            int throttleAcc = 0;
            while (executed < maxInstructions && !StopRequested)
            {
                int batch = maxInstructions - (int)executed;
                if (batch > 1024) batch = 1024;
                for (int i = 0; i < batch; i++)
                {
                    int cycles = Cpu6809.ExecuteOne();
                    DriveGimeTiming(cycles);   // machine-level frame accounting, not a chip tick
                    // One scheduler tick is one MC6809 cycle, so the VDG steps at the CPU
                    // clock — the same rate the _vdg.Tick(cycles) hand-tick here gave it.
                    DeviceScheduler?.ProcessTicks(cycles);
                    throttleAcc += cycles;
                    if (throttleAcc >= ThrottleBatchSize)
                    {
                        Cpu6809.DelayClockSpeedTicks(throttleAcc);
                        throttleAcc = 0;
                    }
                }
                executed += batch;
            }
            EnterStopped();
            return executed;
        }

        // ─── Bus construction ───────────────────────────────────────────────

        private static (SystemBus.SystemBus bus, CpuMC6809 cpu, Gime gime) BuildComponents(CocoModelConfig config)
        {
            Gime gime = new Gime(config.RamSizeBytes);

            // No MachineBuilder RAM region — the GIME owns the RAM and exposes it
            // through its banked-memory facet over $0000-$FEFF.
            SystemBus.SystemBus bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.MC6809)
                .Build();

            bus.AttachMemoryDevice(new GimeBankedMemory(gime));
            bus.AttachMemoryDevice(new GimeRegisters(gime));

            CpuMC6809 cpu = new CpuMC6809(bus);
            return (bus, cpu, gime);
        }

        // ─── GIME timing (60 Hz vsync + programmable timer) ─────────────────

        /// <summary>
        /// Drive the GIME's time-based interrupt sources from the CPU cycle
        /// stream: a 60 Hz vertical-border interrupt and the programmable timer.
        /// </summary>
        /// <param name="cycles">CPU cycles consumed by the instruction just retired.</param>
        private void DriveGimeTiming(int cycles)
        {
            // Vertical-border (vsync) interrupt at the field rate.
            _frameCycleAcc += cycles;
            if (_frameCycleAcc >= _cyclesPerFrame)
            {
                _frameCycleAcc -= _cyclesPerFrame;
                _gime.RaiseInterrupt(GimeInterruptSource.VBorder);
            }

            // Programmable timer. The slow rate (TINS=0) ticks at ~63.5 µs
            // (≈ 57 CPU cycles); the fast rate (TINS=1) ticks roughly per cycle.
            // Approximate — refined when cycle-exact GIME timing lands.
            _timerCycleAcc += cycles;
            int divisor = _gime.TimerFastRate ? 1 : 57;
            int units = _timerCycleAcc / divisor;
            if (units > 0)
            {
                _timerCycleAcc -= units * divisor;
                _gime.TimerTick(units);
            }
        }

        // ─── Event wiring ───────────────────────────────────────────────────

        /// <summary>PIA0 Port B = keyboard columns (output), Port A = keyboard rows (input).</summary>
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
                    // PA0-PA3 = the joysticks' two buttons each, PA7 = the
                    // analogue comparator — overlaid onto the keyboard-row scan
                    // like the real open-collector wiring (see CocoJoystick).
                    value = _joystick.OverlayPortAByte(_keyboard.ReadKeyboardRow());
            };
        }

        /// <summary>
        /// Wire the analogue joystick the same way the Dragon does (identical
        /// hardware): PIA0 CA2 / CB2 drive the 4529 mux axis / port select, PIA1
        /// Port A bits 7..2 latch the 6-bit DAC the comparator compares against,
        /// and the host feeds axes / buttons through the machine's controller ports. gshell reads its mouse as the right joystick (port 0).
        /// </summary>
        private void WireJoystick()
        {
            // 4529 analogue-mux selects: CA2 = axis (0 = X, 1 = Y), CB2 = port.
            _pia0.OnControlLine2Update += (PortType pt, bool active) =>
            {
                if (pt == PortType.PORT_A) _joystick.SelectAxis(active);
                else if (pt == PortType.PORT_B) _joystick.SelectPort(active);
            };

            // PIA1 Port A bits 7..2 are the shared 6-bit DAC (sound + joystick
            // comparator reference). The CoCo 3 has no sound chip wired yet, so we
            // only set the value the comparator needs.
            _pia1.OnPortWrite += (PortType pt, byte value) =>
            {
                if (pt == PortType.PORT_A)
                    _joystick.SetDacFromPortA(value);
            };

            // The two joystick sockets, through the shared controller code: the right joystick
            // (socket 0) first, so pad 1 drives it and a port's index is its socket.
            // AnalogJoystick.Set turns the port state into the two voltages and both buttons.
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

        /// <summary>
        /// Wire the legacy CoCo-compatible display. The MC6847 VDG fetches its
        /// display bytes through the bus (which routes to the GIME RAM), and its
        /// mode follows the SAM-compat registers + PIA1 Port B exactly as on the
        /// CoCo 1/2 — that is the screen the Super ECB boots into.
        /// </summary>
        private void WireLegacyVideo()
        {
            _vdg.OnReadMemory += (ushort address, ref byte value) =>
            {
                value = _bus.ReadMemory(address);
            };

            _sam.OnUpdateRegisters += regs =>
            {
                _vdg.UpdateFromSam((byte)regs.VdgMode, (byte)regs.DisplayOffset);

                // The SAM-compat TY bit ($FFDE clear / $FFDF set) is the GIME's
                // ROM-vs-RAM master: TY=1 (Alternate / 64K) selects the all-RAM
                // map NitrOS-9 runs in. Feed it across to the GIME memory decode.
                _gime.SamTyRam = regs.MapType == MapType.Alternate;
            };

            _pia1.OnPortWrite += (PortType pt, byte value) =>
            {
                if (pt == PortType.PORT_B)
                    _vdg.UpdateFromPia((byte)(value & 0xF8));
            };
        }

        /// <summary>
        /// Combine the interrupt sources onto the single CPU IRQ / FIRQ lines
        /// (wired-OR). The CoCo 3 has TWO IRQ producers: the legacy PIA0 (used by
        /// Super ECB in CoCo-compat mode — its field-sync / timer interrupt) and
        /// the GIME native interrupt controller (used by NitrOS-9 native software).
        /// Driving the CPU line directly from each would let one source clear the
        /// other; instead each updates its own latch and we OR them here.
        /// </summary>
        private void UpdateCpuIrq()
        {
            if (_gimeIrq || _piaIrq) Cpu6809.RaiseInterrupt(IrqType.IRQ);
            else Cpu6809.ClearInterrupt(IrqType.IRQ);
        }

        private void UpdateCpuFirq()
        {
            if (_gimeFirq || _piaFirq) Cpu6809.RaiseInterrupt(IrqType.FIRQ);
            else Cpu6809.ClearInterrupt(IrqType.FIRQ);
        }

        /// <summary>The GIME native interrupt controller — its IRQ / FIRQ outputs feed the wired-OR CPU lines.</summary>
        private void WireGimeInterrupts()
        {
            _gime.OnIrq += asserted => { _gimeIrq = asserted; UpdateCpuIrq(); };
            _gime.OnFirq += asserted => { _gimeFirq = asserted; UpdateCpuFirq(); };
        }

        /// <summary>
        /// Route the PIA interrupt outputs to the CPU: PIA0 → IRQ (keyboard +
        /// the VDG field-sync / horizontal-sync timing Super ECB runs on), PIA1 →
        /// FIRQ (cartridge / sound). Without this the CoCo-compat boot's 60 Hz
        /// timing interrupt never reaches the CPU and the ROM spins waiting for it.
        /// </summary>
        private void WirePiaInterrupts()
        {
            _pia0.OnInterrupt += active => { _piaIrq = active; UpdateCpuIrq(); };
            _pia1.OnInterrupt += active => { _piaFirq = active; UpdateCpuFirq(); };
        }

        /// <summary>
        /// Wire the VDG's field-sync (VSYNC) and horizontal-sync (HSYNC) outputs to
        /// PIA0 CB1 / CA1, exactly as on a CoCo 1/2. In CoCo-compatible mode the
        /// GIME drives these PIA control inputs at the 60 Hz field rate, and Super
        /// ECB's PIA0 interrupt handler is the heartbeat the boot waits on.
        /// </summary>
        private void WireVdgToPia0Sync()
        {
            _vdg.OnVsync += isActive =>
                _pia0.SetControlLine(ControlPin.CB1, isActive ? SignalEdge.HIGH_LOW : SignalEdge.LOW_HIGH);

            _vdg.OnHsync += isActive =>
                _pia0.SetControlLine(ControlPin.CA1, isActive ? SignalEdge.HIGH_LOW : SignalEdge.LOW_HIGH);
        }

        /// <summary>
        /// Wire the Disk BASIC controller's interrupt outputs to the 6809: the
        /// HALT-mode handshake drives the CPU HALT line, and command-complete
        /// /INTRQ (gated by DSKREG b5) drives the NMI — exactly as MAME
        /// <c>coco_fdc.cpp</c> <c>update_lines()</c> resolves them.
        /// </summary>
        private void WireFloppyInterrupts()
        {
            _fdc.OnNmi += asserted =>
            {
                if (asserted) Cpu6809.RaiseInterrupt(IrqType.NMI);
                else Cpu6809.ClearInterrupt(IrqType.NMI);
            };

            // HALT freezes the CPU between data bytes during a HALT-mode read;
            // /DRQ (and command-complete) release it.
            _fdc.OnHalt += asserted => Cpu6809.HaltLine = asserted;
        }

        // ─── ROM autoload ───────────────────────────────────────────────────

        private void TryAutoloadRoms()
        {
            IReadOnlyList<RomSlotResult> report = RomManager.Resolve(GetType(), _romOverrides);
            SetRomReport(report);

            for (int i = 0; i < report.Count; i++)
            {
                RomSlotResult r = report[i];
                if (!r.IsSatisfied) continue;

                if (string.Equals(r.Slot, "system", System.StringComparison.OrdinalIgnoreCase))
                {
                    _gime.Rom = r.Data;
                    InstallVectorOverlay(r.Data);
                }
                else if (string.Equals(r.Slot, "disk", System.StringComparison.OrdinalIgnoreCase))
                {
                    // Disk Extended Color BASIC controller ROM at $C000 (CTS),
                    // mapped only in the 16K-internal + cartridge MMU modes.
                    _gime.CartRom = r.Data;
                }
            }
        }

        /// <summary>
        /// Insert a Disk Extended Color BASIC controller ROM (e.g. <c>disk11.rom</c>)
        /// at <c>$C000</c>. WORK IN PROGRESS — DECB autostarts (the CoCo cold-start
        /// detects the 'DK' signature and enters at <c>$C000</c>) but currently
        /// hangs early at <c>$C00F</c>; the DECB disk driver needs the FDC HALT-mode
        /// data handshake (and the RAM interrupt-vector path) before it boots.
        /// Exposed for that continued work and for the [Explicit] DECB diagnostic.
        /// </summary>
        /// <param name="diskRom">The 8 KB controller ROM image.</param>
        public void InsertDiskRom(byte[] diskRom)
        {
            _gime.CartRom = diskRom;
            Reset();
        }

        /// <summary>
        /// Install the 6809 vector table at <c>$FFF0-$FFFF</c> from the top 16
        /// bytes of the Super ECB ROM. The I/O page hides the ROM at
        /// <c>$FF00-$FFEF</c>, but the CPU still fetches its vectors from ROM.
        /// </summary>
        /// <param name="rom">The 32 KB Super ECB ROM image.</param>
        private void InstallVectorOverlay(byte[] rom)
        {
            byte[] vectors = new byte[16];
            int tail = rom.Length - 16;
            for (int i = 0; i < 16; i++)
            {
                vectors[i] = rom[tail + i];
            }

            _bus.InstallOverlay(0xFFF0, 0xFFFF, vectors, readOnly: true, "Coco3Vectors", enabled: true);
        }
    }
}
