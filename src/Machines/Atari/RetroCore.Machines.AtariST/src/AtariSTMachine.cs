//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Cpu;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Memory;
using RetroCore.Abstractions.Paths;
using RetroCore.Abstractions.Printing;
using RetroCore.Abstractions.Storage;
using RetroCore.Chips.Atari.ACSI;
using RetroCore.Chips.Atari.Blitter;
using RetroCore.Chips.Atari.Cartridge;
using RetroCore.Chips.Atari.DMA;
using RetroCore.Chips.Atari.IKBD;
using RetroCore.Chips.Atari.Mmu;
using RetroCore.Chips.Atari.Rtc;
using RetroCore.Chips.Atari.Shifter;
using RetroCore.Chips.Atari.Storage.Stx;
using RetroCore.Chips.Base;
using RetroCore.Chips.GeneralInstruments.YM2149;
using RetroCore.Chips.Motorola.ACIA.MC6850;
using RetroCore.Chips.Motorola.MFP.MC68901;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;
using RetroCore.Common;
using RetroCore.CPU.Base;
using RetroCore.CPU.MC68K;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Scheduler;
using RetroCore.Machines.Base.Storage;
using RetroCore.SystemBus;

namespace RetroCore.Machines.AtariST
{
    /// <summary>
    /// Atari ST family emulation (520ST / 1040ST / Mega ST 2 / Mega ST 4).
    /// </summary>
    /// <remarks>
    /// MC68000 @ 8 MHz, RAM size from <see cref="ConfigId"/>, TOS ROM loaded
    /// at runtime (not embedded). Chip layout:
    /// <code>
    /// $000000-$007FFF  System variables (RAM, supervisor-only on real HW)
    /// $008000-up       User RAM
    /// $E00000          TOS 2.x ROM (256 KB)
    /// $FC0000          TOS 1.x ROM (192 KB)
    /// $FF8200-$FF826F  Shifter (video registers + palette + resolution)
    /// $FF8604-$FF860D  DMA controller
    /// $FF8800-$FF88FF  YM2149 PSG (only A1 decoded → ports mirror every 4 bytes)
    /// $FFFA00-$FFFA3F  MC68901 MFP
    /// $FFFC00-$FFFC07  ACIAs (keyboard + MIDI)
    /// </code>
    ///
    /// Built on canonical <see cref="RetroCore.SystemBus.SystemBus"/>
    /// + <see cref="MachineBuilder"/>. Implements <see cref="IGraphicsMachine"/>
    /// (Shifter framebuffer) and <see cref="IInputMachine"/> (host keystrokes →
    /// IKBD scancodes via the <see cref="HostKey"/>-to-Atari mapping).
    ///
    /// The parameterless constructor (the one the machine catalogue uses via
    /// <c>Activator.CreateInstance</c>) auto-resolves a TOS ROM from
    /// <c>%MyDocuments%\RetroCore\Machines\AtariST\ROMs\tos.img</c> through
    /// <see cref="MachineBase.TryLoadFirmwareByFilename"/> and installs it
    /// before the reset, so <c>machine.start atarist</c> comes up executing the
    /// TOS reset vector ($E00030 for the verified TOS 2.06 image). When no ROM
    /// file is present the machine still constructs (wiring tests pass, the CPU
    /// resets to $000000 from zeroed RAM); call <see cref="LoadTosRom"/> to
    /// install one explicitly.
    /// </remarks>
    [Machine(
        CpuClockHz = 8_000_000,
        FolderName = "AtariST",
        WindowTitle = "Atari ST Emulator",
        Description = "Atari ST family — MC68000 @ 8 MHz, Shifter video, YM2149 PSG, MFP, IKBD, WD1772 floppy.",
        ScreenWidth = 320,
        ScreenHeight = 200,
        XFactor = 2,
        YFactor = 2,
        Mouse = MouseType.AtariIKBD,
        Id = "atarist",
        DisplayName = "Atari ST",
        Family = "MC68K",
        Vendor = "Atari",
        Tags = new[] { "atari", "atari-st", "1040st", "520st", "mc68000", "tos", "home-computer" })]
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "OS ROM images: emutos.img (free GPL EmuTOS, the default) or tos.img (original Atari TOS, 192 KB TOS 1.x / 256 KB TOS 2.x)")]
    [MediaDirectory(MachineMediaType.Disks, "Disks", "Floppy disk images (.st, .msa, .img)")]
    [MediaDirectory(MachineMediaType.HardDisks, "HardDisks", "ACSI hard-disk images (.img) — e.g. the EmuTOS bootloader sdcard-acsi.img. Mounted on the acsi0 slot; EmuTOS detects the disk and mounts its partition as GEMDOS drive C:. (IDE is not emulated — sdcard-ide.img will not mount.)")]
    [MediaDirectory(MachineMediaType.Cartridges, "Cartridges", "Atari ST cartridge ROM images ($FA0000-$FBFFFF, up to 128 KB)")]
    // Declarative OS ROM slot so the host ROM Manager can list + override it. The default-boot
    // resolver honours an override chosen here; with none it auto-resolves the first present file
    // below (EmuTOS first, then original TOS) — identical to the previous behaviour.
    [MachineRom("os", Required = true,
        Description = "Operating-system ROM — EmuTOS (emutos.img, the bundled GPL default) or original Atari TOS (tos.img: 192 KB TOS 1.x / 256 KB TOS 2.x).",
        Files = new[] { "emutos.img", "etos256us.img", "etos256uk.img", "etos256.img", "tos.img", "tos206.img", "tos.rom", "tos206.rom" },
        Sizes = new[] { 196608, 262144 })]
    [MachineOption(Name = "rom", Default = "emutos", Values = "emutos|tos",
        Description = "OS ROM family: emutos (free GPL EmuTOS, bundled, the default) or tos (original Atari TOS from the ROMs folder).")]
    [MachineOption(Name = "monitor", Default = "monochrome", Values = "color|monochrome",
        Description = "Connected monitor (sensed on MFP GPIP7): monochrome boots 640x400 High; color boots 320x200x16 Low.")]
    // Host-cursor visibility, the same option the Macintosh offers (name and parsing shared
    // through AbsolutePointerOptions). GEM draws its own arrow from the IKBD's relative mouse
    // packets, so the Windows arrow and the GEM arrow drift apart. On by default so nothing
    // changes until the user asks.
    [MachineOption(Name = AbsolutePointerOptions.HostCursor, Kind = MachineOptionKind.Bool, Default = "true", RequiresReset = false,
        Description = "Keep the Windows mouse cursor visible over the ST screen. Turn OFF for GEM, which draws its own arrow: the host hides its cursor over the display, and the first click holds the mouse for the machine (Ctrl+Alt+End gives it back).")]
    public class AtariSTMachine : MachineBase, IGraphicsMachine, IInputMachine, IConfigurableMachine, IPointerInputMachine, IAudioMachine, IHostCursorMachine,
        IPrinterMachine, IPrinterPortMachine
    {
        /// <summary>Backing field for <see cref="ShowHostCursor"/>; set by the <c>host-cursor</c> option.</summary>
        private bool _showHostCursor = true;

        /// <inheritdoc/>
        /// <remarks>
        /// True by default, which is how the host behaved before the option existed.
        /// </remarks>
        public bool ShowHostCursor => _showHostCursor;

        // The clocks of the 68000 that the run loop and the scheduler count, and the PAL picture in them.
        private const int Cpu68000ClockHz = 8_000_000;
        private const int CyclesPerHBL = 512;
        private const int ScanlinesPerFrame = 313;
        private const int VDE_Start = 63;
        private const int VDE_End = 263;

        private readonly SystemBus.SystemBus _bus;
        private readonly MC68KCpu _cpu;
        private readonly MC68901MFP _mfp;
        private readonly MC6850ACIA _kbdAcia;
        private readonly MC6850ACIA _midiAcia;
        private readonly YM2149 _psg;

        // The Centronics printer port (YM2149 port B data, port A bit 5 strobe, MFP GPIP0 busy)
        // and the lists IPrinterMachine and IPrinterPortMachine hand out.
        private readonly AtariStPrinterPort _printerPort;
        private readonly PrinterPortList _printerList;
        private readonly WD17XXFDC _fdc;     // drive A: (drive 0) — standard sector-image controller
        private readonly WD17XXFDC _fdcB;    // drive B: (drive 1) — standard sector-image controller

        // STX (PASTI) controllers, created lazily when a .stx copy-protected disk is mounted
        // on the corresponding drive (null = that drive holds a standard .st/.img disk). When
        // present, the drive routes to this controller instead of its WD17XX — see
        // ActiveFloppyDevice. Indexed by drive: [0] = A:, [1] = B:.
        private readonly StxFloppyController?[] _stx = new StxFloppyController?[2];

        private readonly AtariSTDMA _dma;
        private readonly AtariSTShifter _shifter;
        private readonly IKBDController _ikbd;
        private readonly AtariSTMmu _mmu;
        private readonly AtariSTCartridge _cartridge;
        private readonly AtariSTAddressTranslator _translator;
        private readonly AtariSTAcsiController _acsi;
        private readonly SoundMixer _soundMixer;
        private readonly string _configId;
        private readonly uint _ramBytes;

        // BLiTTER block-transfer coprocessor ($FF8A00-$FF8A3D). Null on a plain ST
        // (520/1040); constructed + installed only when HasBlitter is overridden
        // true (Mega ST onward). See WireBlitter / the AtariMegaSTMachine subclass.
        private readonly AtariBlitter? _blitter;

        // RP5C15 real-time clock ($FFFC21-$FFFC3F, odd bytes). Null on a plain ST;
        // constructed + installed only when HasRtc is overridden true (Mega ST
        // onward). See WireRtc / the AtariMegaSTMachine subclass.
        private readonly AtariMegaStRtc? _rtc;

        // HBL / VBL scheduling counters.
        private int _hblCounter;
        private int _scanline;

        // Pending interrupt sources (each a level signal). The CPU's
        // PendingInterruptLevel is always the HIGHEST asserted source; clearing
        // one (when its handler is acknowledged) re-asserts the next. This is the
        // GLUE/MFP interrupt priority encoder — a lower level must never clobber a
        // higher pending level (the bug the old `= 4` VBL assignment caused).
        private bool _mfpIrq;       // MC68901 MFP IRQ — level 6, vectored
        private bool _vblPending;   // GLUE vertical-blank — level 4, auto-vector
        private bool _hblPending;   // GLUE horizontal-blank — level 2, auto-vector

        // Disk interrupt line — MFP GPIP5 (active low). On the ST the FDC /INTRQ
        // and the ACSI/HDC interrupt are wire-OR'd onto this single line (the GLUE
        // combines them), so GPIP5 is LOW whenever EITHER source is asserted.
        // EmuTOS's timeout_gpip() polls (gpip & 0x20)==0 to wait for a disk command
        // (FDC RESTORE/SEEK/READ or an ACSI command) to complete. We must track
        // both sources and OR them — a single source driving GPIP5 directly would
        // clobber the other.
        private bool _fdcIntrq;     // WD1772 /INTRQ asserted (command complete)
        private bool _acsiIrq;      // ACSI/DMA interrupt asserted
        private bool _kbdAciaIrq;   // keyboard MC6850 /IRQ asserted (wire-AND onto GPIP4)
        private bool _midiAciaIrq;  // MIDI MC6850 /IRQ asserted (wire-AND onto GPIP4)

        // Monitor type sensed on MFP GPIP7 (the ST monochrome-monitor-detect line).
        // A monochrome monitor pulls GPIP7 LOW (0); a colour monitor leaves it HIGH
        // (1). TOS reads it at boot to pick high-res mono (640x400) vs colour
        // (320x200x16).
        //
        // Default = monochrome. Rationale: the mono path boots all the way to a
        // fully-painted GEM desktop today, whereas the colour path renders the
        // boot/memory-test screen correctly (320x200x16) but the GEM desktop
        // currently clears to a blank index-0 screen (colour-desktop paint is
        // still under investigation — see TODO.md). Defaulting to the path that
        // reaches a usable desktop avoids shipping a blank-screen default; select
        // colour explicitly with `--monitor=color`.
        private bool _colorMonitor = false;

        // The OS-ROM family currently installed. EmuTOS is the default because it
        // is free and GPL-licensed (legally bundled with this repo as a ready-to-
        // boot ROM), whereas original Atari TOS is copyrighted and must be supplied
        // by the user. ConfigureFromArgs (`--rom=tos` / `--rom=emutos`) re-resolves
        // and reloads the ROM when the user asks for a different family than this.
        private AtariSTRom _romFamily = AtariSTRom.EmuTos;

        // Base address of the currently-installed OS ROM fast-memory range (0 = none
        // yet). Tracked so a ROM hot-swap (LoadTosRom called again, e.g. the
        // `--rom=` switch) can REMOVE the previous range before installing the new
        // one — otherwise the bus's linear fast-range scan keeps returning the FIRST
        // (old) range and the swap is silently ignored.
        private uint _romBaseAddr;

        /// <summary>The configuration id this machine was constructed with (520 / 1040 / MEGA2 / MEGA4).</summary>
        public string ConfigId => _configId;

        /// <summary>RAM size in bytes resolved from <see cref="ConfigId"/>.</summary>
        public uint RamBytes => _ramBytes;

        /// <summary>Strongly-typed CPU accessor.</summary>
        public MC68KCpu Cpu68000 => _cpu;

        /// <summary>The Shifter video chip — exposes the framebuffer for tests / direct rendering.</summary>
        public AtariSTShifter Shifter => _shifter;

        /// <summary>The MC68901 MFP — exposed for tests + host wiring of timers / IRQs.</summary>
        public MC68901MFP MFP => _mfp;

        /// <summary>The keyboard ACIA — exposed for direct injection in tests.</summary>
        public MC6850ACIA KeyboardAcia => _kbdAcia;

        /// <summary>The MIDI ACIA.</summary>
        public MC6850ACIA MidiAcia => _midiAcia;

        /// <summary>The YM2149 PSG — exposed for direct register access in tests.</summary>
        public YM2149 PSG => _psg;

        /// <summary>
        /// The Centronics printer port: YM2149 port B data, port A bit 5 strobe, MFP GPIP0 busy.
        /// </summary>
        public AtariStPrinterPort PrinterPort => _printerPort;

        /// <inheritdoc/>
        /// <remarks>
        /// The printer on the printer port.
        /// </remarks>
        public IReadOnlyList<IPrinterDevice> Printers => _printerList.Printers;

        /// <inheritdoc/>
        /// <remarks>
        /// One port, id <c>parallel</c>: the Centronics printer port.
        /// </remarks>
        public IReadOnlyList<PortPrinter> PrinterPorts => _printerList.PrinterPorts;

        /// <inheritdoc/>
        /// <remarks>
        /// The port is fixed when the machine is built, so the list never changes and the event
        /// is never raised.
        /// </remarks>
        public event PrinterListChangedHandler PrintersChanged
        {
            add => _printerList.PrintersChanged += value;
            remove => _printerList.PrintersChanged -= value;
        }

        /// <summary>The WD1772 floppy controller — exposed for mounting test floppy images.</summary>
        public WD17XXFDC FDC => _fdc;

        /// <summary>The custom DMA controller bridging FDC to system RAM.</summary>
        public AtariSTDMA DMA => _dma;

        /// <summary>The ACSI hard-disk controller (target 0) — exposed for diagnostics.</summary>
        public AtariSTAcsiController Acsi => _acsi;

        /// <summary>The IKBD keyboard / mouse / joystick controller.</summary>
        public IKBDController IKBD => _ikbd;

        /// <summary>
        /// The audio mixer the YM2149 PSG renders into. The host audio callback
        /// pulls mixed stereo frames from here (see <see cref="IAudioMachine"/>).
        /// </summary>
        public SoundMixer Mixer => _soundMixer;

        /// <inheritdoc/>
        ISoundMixer IAudioMachine.Mixer => _soundMixer;

        /// <summary>The MMU gate array — owns the $FF8001 memory-configuration register.</summary>
        public AtariSTMmu Mmu => _mmu;

        /// <summary>The cartridge port — the $FA0000-$FBFFFF ROM window.</summary>
        public AtariSTCartridge Cartridge => _cartridge;

        /// <summary>
        /// The BLiTTER block-transfer coprocessor, or <see langword="null"/> on a
        /// plain ST (520/1040) that has none. Non-null on the Mega ST and later.
        /// </summary>
        public AtariBlitter? Blitter => _blitter;

        /// <summary>
        /// Whether this model is fitted with a BLiTTER ($FF8A00-$FF8A3D). The base
        /// Atari ST (520/1040) has none; a subclass that ships the blitter (the
        /// Mega ST onward) overrides this to <see langword="true"/>. The constructor
        /// reads it to decide whether to construct, install, and decode the blitter.
        /// </summary>
        /// <remarks>
        /// Overrides must return a CONSTANT (no instance-field access): the base
        /// constructor reads this before the subclass body runs, so a field-backed
        /// override would still be its default value at that point.
        /// </remarks>
        protected virtual bool HasBlitter => false;

        /// <summary>
        /// The Mega ST real-time clock (RP5C15), or <see langword="null"/> on a
        /// plain ST (520/1040) that has none. Non-null on the Mega ST and later.
        /// </summary>
        public AtariMegaStRtc? Rtc => _rtc;

        /// <summary>
        /// Whether this model is fitted with an RP5C15 RTC ($FFFC21-$FFFC3F). The
        /// base Atari ST (520/1040) has none (its clock comes from the IKBD); the
        /// Mega ST onward overrides this to <see langword="true"/>. Same
        /// constant-override rule as <see cref="HasBlitter"/>.
        /// </summary>
        protected virtual bool HasRtc => false;

        /// <summary>
        /// The OS ROM family currently installed (<see cref="AtariSTRom.EmuTos"/>
        /// by default, or <see cref="AtariSTRom.Tos"/> after a successful
        /// <c>--rom=tos</c> / <see cref="SelectRom"/> switch).
        /// </summary>
        /// <remarks>
        /// Reflects the family that was actually installed, so a failed switch
        /// (image missing or wrong size) leaves this at the previously loaded
        /// family. Tests use it to detect whether a specific ROM is present.
        /// </remarks>
        public AtariSTRom RomFamily => _romFamily;

        /// <summary>
        /// The connected monitor type — the single boot-time video knob on a
        /// stock ST, sensed by TOS on MFP GPIP7. Takes effect on the next
        /// <see cref="Reset"/> (TOS only samples the sense line during boot).
        /// </summary>
        /// <remarks>
        /// <para>
        /// The ST has three Shifter resolutions, but they are NOT three boot
        /// settings — the monitor strap is the only thing the user (or a real
        /// owner, by which monitor they plug in) chooses, and TOS derives the
        /// boot resolution from it:
        /// </para>
        /// Monitor → boot resolution, and what software can switch to at runtime:
        ///  - <see cref="AtariSTMonitor.Color"/> — boots 320×200×16 Low. GEM's
        ///    Options menu can switch to 640×200×4 Medium at runtime (both colour
        ///    modes share the colour monitor's sense line).
        ///  - <see cref="AtariSTMonitor.Monochrome"/> — boots, and is locked to,
        ///    640×400×2 High.
        /// <para>
        /// Medium res is therefore a runtime GEM choice, not a strap: there is no
        /// honest way to force a "boot in Medium" without patching TOS's video
        /// init (which this port does not do). The Shifter emulates all three
        /// resolutions correctly; software drives <c>$FF8260</c> to switch them.
        /// A stock ST goes no higher — a TT030 / Falcon030 (a future port that
        /// extends <see cref="AtariSTMonitor"/> with VGA / TV) is needed for more.
        /// </para>
        /// </remarks>
        public AtariSTMonitor Monitor
        {
            get => _colorMonitor ? AtariSTMonitor.Color : AtariSTMonitor.Monochrome;
            set
            {
                // _colorMonitor is the single monitor master-signal: the MFP
                // GPIP7 read hook (WireInterrupts) samples it live on every GPDR
                // read, and it selects the boot resolution. No direct GPIP poke
                // here — the hook is the single source of truth.
                _colorMonitor = value == AtariSTMonitor.Color;
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Two forward-extensible switches, each parsed straight off its enum so a
        /// future variant that adds new values needs no parser edit:
        ///  - <c>--monitor=&lt;type&gt;</c> selects the connected monitor, where
        ///    <c>&lt;type&gt;</c> is any <see cref="AtariSTMonitor"/> name
        ///    (<c>Color</c> or <c>Monochrome</c>, case-insensitive). See
        ///    <see cref="Monitor"/> for why the monitor (not the resolution) is the
        ///    boot-time knob.
        ///  - <c>--rom=&lt;family&gt;</c> selects the OS ROM family, where
        ///    <c>&lt;family&gt;</c> is any <see cref="AtariSTRom"/> name
        ///    (<c>EmuTos</c> — the free default — or <c>Tos</c>, case-insensitive).
        ///    When the requested family differs from the one already installed the
        ///    ROM is re-resolved from disk, reinstalled, and the machine is
        ///    <see cref="Reset"/> so the 68000 boots the new reset vector.
        /// </remarks>
        /// <param name="args">
        /// The command-line arguments forwarded by the runner.
        /// </param>
        /// <exception cref="System.ArgumentException">
        /// Thrown when a <c>--monitor=</c> value does not name an
        /// <see cref="AtariSTMonitor"/>, or a <c>--rom=</c> value does not name an
        /// <see cref="AtariSTRom"/>.
        /// </exception>
        public void ConfigureFromArgs(string[] args)
        {
            if (args == null) return;

            // Host-cursor choice. The CURRENT value is the fallback, so an argument list that
            // does not mention it leaves it alone.
            _showHostCursor = AbsolutePointerOptions.ParseHostCursor(args, _showHostCursor);

            const string monitorKey = "--monitor=";
            const string romKey = "--rom=";
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];

                if (arg.StartsWith(monitorKey, System.StringComparison.OrdinalIgnoreCase))
                {
                    // Parse the value directly against the enum names — the single,
                    // forward-extensible way to name a monitor type.
                    string value = arg.Substring(monitorKey.Length);
                    if (!System.Enum.TryParse(value, ignoreCase: true, out AtariSTMonitor monitor)
                        || !System.Enum.IsDefined(typeof(AtariSTMonitor), monitor))
                    {
                        throw new System.ArgumentException(
                            $"--monitor: unknown monitor type '{value}'. Valid types: Color, Monochrome.");
                    }

                    Monitor = monitor;
                    continue;
                }

                if (arg.StartsWith(romKey, System.StringComparison.OrdinalIgnoreCase))
                {
                    // Parse the value directly against the enum names — same
                    // forward-extensible pattern as the monitor switch.
                    string value = arg.Substring(romKey.Length);
                    if (!System.Enum.TryParse(value, ignoreCase: true, out AtariSTRom family)
                        || !System.Enum.IsDefined(typeof(AtariSTRom), family))
                    {
                        throw new System.ArgumentException(
                            $"--rom: unknown ROM family '{value}'. Valid families: EmuTos, Tos.");
                    }

                    SelectRom(family);
                    continue;
                }
            }
        }

        /// <summary>
        /// Switch the installed OS ROM to the requested family, re-resolving the
        /// image from the ROMs folder and resetting the machine when the family
        /// actually changes.
        /// </summary>
        /// <remarks>
        /// A no-op when <paramref name="family"/> already matches the installed
        /// family. Otherwise the new image is resolved strictly (no fallback to the
        /// other family), installed with
        /// <see cref="LoadTosRom"/>, and the machine is <see cref="Reset"/> so the
        /// 68000's reset fetch lands on the new ROM's reset vector. If no image for
        /// the requested family is on disk the current ROM is kept (a warning is
        /// logged) — the machine never ends up ROM-less because of a failed switch.
        /// </remarks>
        /// <param name="family">The OS ROM family to install.</param>
        public void SelectRom(AtariSTRom family)
        {
            if (family == _romFamily) return;

            // Strict resolve — an explicit ROM switch must boot exactly the
            // requested family or keep the current ROM, never substitute the other.
            byte[] image = AutoResolveRom(family);
            if (image.Length == 0)
            {
                Logger.Log(
                    $"[AtariST] --rom={family}: no {family} image found in the ROMs folder — keeping the current {_romFamily} ROM.",
                    Logger.LogLevel.Warning);
                return;
            }

            if (!LoadTosRom(image))
            {
                Logger.Log(
                    $"[AtariST] --rom={family}: resolved image is not a valid ROM size — keeping the current {_romFamily} ROM.",
                    Logger.LogLevel.Warning);
                return;
            }

            _romFamily = family;

            // The reset vector now points into the freshly installed ROM; reset so
            // the 68000 re-reads SSP/PC from it instead of continuing in the old
            // ROM's already-running boot. The monitor sense (GPIP7) is read live by
            // the MFP hook, so it survives the reset unchanged.
            Reset();

            Logger.Log($"[AtariST] OS ROM switched to {family} ({image.Length / 1024} KB).", Logger.LogLevel.Machine);
        }

        /// <inheritdoc/>
        IDisplayChip IGraphicsMachine.Display => _shifter;

        /// <summary>
        /// Default constructor — 1040ST configuration (1 MB RAM), with the OS ROM
        /// auto-resolved from <c>%MyDocuments%\RetroCore\Machines\AtariST\ROMs\</c>.
        /// This is the ctor the machine catalogue instantiates, so
        /// <c>machine.start atarist</c> boots a ready-to-run image on disk.
        /// </summary>
        /// <remarks>
        /// The default ROM family is <see cref="AtariSTRom.EmuTos"/> — the free,
        /// GPL-licensed EmuTOS that this repo can legally bundle, so the machine
        /// boots out of the box without the user supplying a copyrighted Atari TOS.
        /// Pass <c>--rom=tos</c> (see <see cref="ConfigureFromArgs"/>) to boot an
        /// original Atari TOS image instead. Use the <c>configId</c> overload to
        /// pick another RAM size.
        /// </remarks>
        public AtariSTMachine() : this("1040", ResolveOsRomOverrideAware())
        {
            // Record the family the parameterless (catalogue) ctor ACTUALLY installed
            // (not merely the EmuTOS preference): the resolver honours a roms.override.json
            // pick (set via the host ROM Manager) and otherwise falls back to an original TOS
            // image when no EmuTOS image is on disk, and RomFamily must reflect what truly
            // booted so a later `--rom=` switch — and the boot-progress tests — see the real family.
            _romFamily = ResolveOsRomFamily();

            // Host-facing ctor only: auto-mount the default ACSI hard disk so drive C:
            // is present out of the box (a real ST hard disk is permanently connected).
            // Test ctors that pass an explicit config never call this, so unit tests are
            // unaffected.
            AutoMountDefaultHardDisk();
        }

        /// <summary>
        /// Construct an Atari ST with the given RAM configuration and no TOS ROM
        /// installed (the historical behaviour the wiring tests rely on).
        /// </summary>
        /// <param name="configId">"520" (512 KB), "1040" (1 MB), "MEGA2" (2 MB), or "MEGA4" (4 MB). Falls back to 1 MB on unknown values.</param>
        public AtariSTMachine(string configId) : this(configId, null)
        {
        }

        /// <summary>
        /// Construct an Atari ST with the given RAM configuration and an optional
        /// pre-resolved TOS ROM image. The ROM (when non-empty) is installed via
        /// <see cref="LoadTosRom"/> before the in-constructor <see cref="Reset"/>,
        /// so the CPU's reset fetch lands on the TOS reset vector instead of
        /// zeroed RAM.
        /// </summary>
        /// <param name="configId">"520" (512 KB), "1040" (1 MB), "MEGA2" (2 MB), or "MEGA4" (4 MB). Falls back to 1 MB on unknown values.</param>
        /// <param name="tosRom">TOS ROM bytes (192 KB or 256 KB), or <c>null</c> / empty for a ROM-less machine.</param>
        public AtariSTMachine(string configId, byte[]? tosRom) : this(BuildComponents(configId), tosRom)
        {
        }

        private AtariSTMachine((SystemBus.SystemBus bus, MC68KCpu cpu, string configId, uint ramBytes,
                                MC68901MFP mfp, MC6850ACIA kbd, MC6850ACIA midi, YM2149 psg,
                                WD17XXFDC fdc, AtariSTDMA dma, AtariSTShifter shifter, IKBDController ikbd,
                                AtariSTMmu mmu, AtariSTCartridge cartridge, AtariSTAddressTranslator translator,
                                AtariSTAcsiController acsi) p,
                               byte[]? tosRom)
            : base(p.bus, p.cpu)
        {
            _bus = p.bus;
            _cpu = p.cpu;
            _configId = p.configId;
            _ramBytes = p.ramBytes;
            _mfp = p.mfp;
            _kbdAcia = p.kbd;
            _midiAcia = p.midi;
            _psg = p.psg;
            _printerPort = new AtariStPrinterPort(_psg, _mfp);
            _printerList = new PrinterPortList(_printerPort.Printer);
            _fdc = p.fdc;
            // Drive B: — a second WD1772 instance multiplexed over the single DMA/FDC
            // register window by the PSG drive-select line (the codebase's canonical
            // multi-drive pattern, as used by the Dragon's DragonDosFloppyController:
            // one FDC instance per drive mechanism, the active one selected on the bus).
            // The ST ships with both drive A: and B: wired, so both must be detectable.
            _fdcB = new WD17XXFDC(name: "WD1772-B", chip: ChipType.WD1772);
            _dma = p.dma;
            _shifter = p.shifter;
            _ikbd = p.ikbd;
            _mmu = p.mmu;
            _cartridge = p.cartridge;
            _translator = p.translator;
            _acsi = p.acsi;

            // Construct the BLiTTER only on a model that ships one (Mega ST onward,
            // HasBlitter overridden true). WireBlitter() then installs it into the
            // physical space, wires its RAM access + the GPU-done MFP line, and
            // tells the address decoder to acknowledge the $FF8A00 window.
            if (HasBlitter)
            {
                _blitter = new AtariBlitter("BLiTTER");
            }

            // The Mega ST adds an RP5C15 real-time clock (a plain ST has none — its
            // clock comes from the IKBD). WireRtc installs it into the physical space.
            if (HasRtc)
            {
                _rtc = new AtariMegaStRtc(timeProvider: null, name: "RP5C15-RTC");
            }

            WireInterrupts();
            WireFdcDma();
            WireKeyboardChain();
            WireJoysticks();
            WireFloppyStorage();
            WireAcsiStorage();
            WireBlitter();
            WireRtc();

            // Audio: the YM2149 PSG is the ST's only sound source. The mixer pulls
            // ISoundChip.Render at the host audio rate (the SDL2 host's audio
            // callback calls Mixer.Render); AddChip binds the chip's sample rate and
            // mixer reference. The PSG runs at its default 2 MHz ST clock.
            _soundMixer = new SoundMixer(sampleRate: 44100, bufferSize: 512);
            _soundMixer.AddChip(_psg);

            _cpu.ClockSpeed = Cpu68000ClockHz;

            // The scheduler counts clocks of the 68000. The Shifter gets one tick for each picture,
            // at the same number of clocks as the vertical interrupt that the run loop counts, so
            // the two stay together.
            EnableDeviceScheduler(Cpu68000ClockHz);
            RegisterDeviceByFrequency(_shifter, Cpu68000ClockHz / (double)(CyclesPerHBL * ScanlinesPerFrame), "AtariSTShifter (one tick a PAL picture)");

            // Every time-driven chip is scheduler-owned — NOT hand-ticked in
            // Run(). Each is registered at its real silicon clock so the chip's
            // own internal divider lands the observable event on the documented
            // period:
            //   MFP   — Y1 timer crystal 2.4576 MHz (XTAL1/XTAL2). The MC68901
            //           timers are clocked by this crystal, NOT the ~4 MHz CLK
            //           pin; MC68901MFP.Tick() advances the timer prescalers at
            //           exactly this rate (SeparateTimerClock=false). This is the
            //           rate the chip's own doc prescribes and makes Timer C/D's
            //           200 Hz system tick period correct. (Timer B EVENT-COUNT
            //           mode is driven separately by the display-enable edge, not
            //           by this clock — that wiring is Phase 3/4, and is the
            //           current boot's actual blocker.)
            //   PSG   — 2 MHz audio clock.
            //   ACIAs — 500 kHz E-clock (the /16 or /64 baud divider lands the
            //           7812.5 baud keyboard / 31250 baud MIDI line rates).
            //   FDC   — its 8 MHz controller clock drives the motor/index timing.
            //   IKBD  — HD6301 output-queue heartbeat; cpuHz is fine (its own
            //           queue counter decides emit timing).
            // Sun3 is the precedent for "register at the silicon clock, internal
            // divider decides events".
            RegisterDeviceByFrequency(_mfp, 2_457_600.0, "MC68901 MFP (Y1 2.4576 MHz timer clock)");
            // IKBD scheduled at 500 kHz (one tick per 16 CPU clocks), NOT the
            // CPU clock. The HD6301's work — scan the mouse/joystick ~100x/s, drain
            // its serial output queue, run the power-on reset delay — needs nowhere
            // near per-instruction resolution. Its internal cadence constants
            // (MouseReportTicks, ResetDelayDefault) are scaled 1/16 to match, so the
            // wall-clock behaviour is identical while the scheduler skips it 15 ticks
            // out of 16 (the per-instruction tick was a real throughput cost).
            RegisterDeviceByFrequency(_ikbd, 500_000.0, "AtariST IKBD (500 kHz)");
            // The WD1772 is rate-INDEPENDENT: its Clock(in SchedulerTick) advances
            // off the nanosecond timestamp, so the registration frequency only sets
            // the time GRANULARITY, not the timing. 250 kHz gives 4 µs granularity —
            // comfortably finer than the 32 µs double-density per-byte /DRQ period —
            // while ticking the FDC 32x less often than the CPU clock (it does NOT
            // need a per-instruction tick like the Dragon's interval-1 WD2797). This
            // is a pure throughput win; floppy timing is unchanged.
            RegisterDeviceByFrequency(_fdc, 250_000.0, "WD1772 FDC A: (motor/index timing, 4 µs granularity)");
            RegisterDeviceByFrequency(_fdcB, 250_000.0, "WD1772 FDC B: (motor/index timing, 4 µs granularity)");
            RegisterDeviceByFrequency(_psg, 2_000_000.0, "YM2149 PSG (2 MHz audio clock)");
            RegisterDeviceByFrequency(_kbdAcia, 500_000.0, "Keyboard MC6850 ACIA (500 kHz E-clock)");
            RegisterDeviceByFrequency(_midiAcia, 500_000.0, "MIDI MC6850 ACIA (500 kHz E-clock)");

            // Install the TOS ROM (if one was resolved) BEFORE Reset so the
            // 68000's reset fetch reads SSP/PC from the ROM vector mirror at
            // $0/$4 rather than zeroed RAM. Without a ROM the machine still
            // constructs and resets — it just has nothing to execute.
            if (tosRom != null && tosRom.Length > 0)
            {
                LoadTosRom(tosRom);
            }

            Reset();

            string romState = (tosRom != null && tosRom.Length > 0)
                ? $"TOS ROM installed ({tosRom.Length / 1024} KB)"
                : "no TOS ROM loaded — call LoadTosRom";
            Logger.Log($"[AtariST] Initialized: {_configId} with {_ramBytes / 1024} KB RAM ({romState})", Logger.LogLevel.Machine);
        }

        /// <summary>
        /// Resolve the default OS ROM image (host-override aware), for use by a
        /// subclass constructor that selects a different RAM configuration (e.g. the
        /// Mega ST). Mirrors what the parameterless <see cref="AtariSTMachine()"/>
        /// constructor installs, so a subclass boots the same ready-to-run ROM.
        /// </summary>
        /// <returns>OS ROM bytes, or <see cref="Array.Empty{T}"/> when nothing is found.</returns>
        protected static byte[] ResolveDefaultOsRom() => ResolveOsRomOverrideAware();

        /// <summary>
        /// Record the OS ROM family actually installed (host-override aware), so the
        /// <see cref="RomFamily"/> property and a later <c>--rom=</c> switch see the
        /// real family. Called by a subclass constructor after it forwards a resolved
        /// ROM to the base — the base's two-argument constructor path does not infer
        /// the family the way the parameterless one does.
        /// </summary>
        protected void RecordInstalledRomFamily() => _romFamily = ResolveOsRomFamily();

        /// <summary>
        /// Resolve the OS ROM honouring a host-set override (<c>roms.override.json</c>) via
        /// <see cref="RomManager"/>, falling back to the legacy family-preference auto-resolver so
        /// the default boot is unchanged when no override exists.
        /// </summary>
        /// <returns>OS ROM bytes, or <see cref="Array.Empty{T}"/> when nothing is found.</returns>
        private static byte[] ResolveOsRomOverrideAware()
        {
            RomSlotResult? os = ResolveOsSlot();
            if (os != null && os.Data != null && os.Data.Length > 0)
            {
                return os.Data;
            }

            // No override / nothing via RomManager — keep the original EmuTOS-preferred resolve.
            return AutoResolveDefaultRom(AtariSTRom.EmuTos);
        }

        /// <summary>
        /// Determine the ROM family actually installed by <see cref="ResolveOsRomOverrideAware"/>:
        /// inferred from an override/resolved file name, else the legacy default-family probe.
        /// </summary>
        /// <returns>The installed ROM family.</returns>
        private static AtariSTRom ResolveOsRomFamily()
        {
            RomSlotResult? os = ResolveOsSlot();
            if (os != null && os.Data != null && os.Data.Length > 0 && !string.IsNullOrEmpty(os.ResolvedPath))
            {
                string name = System.IO.Path.GetFileName(os.ResolvedPath!).ToLowerInvariant();
                // EmuTOS images are named emutos*/etos*; original Atari TOS is tos*.
                if (name.Contains("emutos") || name.StartsWith("etos"))
                {
                    return AtariSTRom.EmuTos;
                }

                if (name.Contains("tos"))
                {
                    return AtariSTRom.Tos;
                }
            }

            return ResolveDefaultRomFamily();
        }

        /// <summary>
        /// Resolve the declared <c>os</c> ROM slot via <see cref="RomManager"/> (override-aware), or
        /// <c>null</c> when the slot is unresolved.
        /// </summary>
        /// <returns>The <c>os</c> slot result, or <c>null</c>.</returns>
        private static RomSlotResult? ResolveOsSlot()
        {
            System.Collections.Generic.IReadOnlyList<RomSlotResult> results = RomManager.Resolve(typeof(AtariSTMachine));
            for (int i = 0; i < results.Count; i++)
            {
                if (string.Equals(results[i].Slot, "os", StringComparison.OrdinalIgnoreCase))
                {
                    return results[i];
                }
            }

            return null;
        }

        /// <summary>
        /// Resolve the OS ROM image for the requested family, falling back to the
        /// other family so the machine still boots when only one is on disk.
        /// </summary>
        /// <remarks>
        /// The machine home root comes from the shared
        /// <see cref="RetroCorePaths.GetMachineHome(Type)"/> (derives
        /// <c>%MyDocuments%\RetroCore\Machines\AtariST</c> from this class's
        /// <see cref="MachineAttribute.FolderName"/>, OneDrive- and
        /// cross-platform-aware); <see cref="MachineBase.TryLoadFirmwareByFilename"/>
        /// then walks this class's <see cref="MediaDirectoryAttribute"/> firmware
        /// dirs (the <c>ROMs</c> subfolder) for the candidate filenames.
        /// The <paramref name="preference"/> family's filenames are tried first;
        /// if none exist, the other family's filenames are tried as a fallback so
        /// <c>machine.start atarist</c> still boots whatever ROM the user has.
        /// Returns an empty array when nothing is found, so the machine still
        /// constructs ROM-less. Same shape as the Sun-3 / Sun-4m auto-resolve.
        /// </remarks>
        /// <param name="preference">The preferred ROM family to resolve first.</param>
        /// <returns>OS ROM bytes, or <see cref="Array.Empty{T}"/> when no candidate file exists.</returns>
        private static byte[] AutoResolveDefaultRom(AtariSTRom preference)
        {
            // Try the preferred family first, then the OTHER family as a fallback so
            // the catalogue boot always lands on whatever ROM the user has on disk.
            // (This fallback is ONLY for the default boot — an explicit `--rom=`
            // switch uses the strict resolver below, which never substitutes the
            // other family.)
            byte[] image = AutoResolveRom(preference);
            if (image.Length > 0) return image;

            AtariSTRom other = preference == AtariSTRom.EmuTos ? AtariSTRom.Tos : AtariSTRom.EmuTos;
            return AutoResolveRom(other);
        }

        /// <summary>
        /// Report which OS ROM family the default (EmuTOS-preferred) auto-resolve
        /// actually finds on disk, mirroring <see cref="AutoResolveDefaultRom(AtariSTRom)"/>'s
        /// preference order so <see cref="RomFamily"/> is honest after the
        /// parameterless constructor.
        /// </summary>
        /// <remarks>
        /// EmuTOS is checked first (the default + bundled family); an original TOS
        /// image is the fallback. Returns <see cref="AtariSTRom.EmuTos"/> when
        /// nothing is on disk (the machine boots ROM-less; the nominal default
        /// family is still EmuTOS). This re-reads the candidate files — a one-time
        /// construction cost, never on a hot path.
        /// </remarks>
        /// <returns>The family whose image the default boot installed.</returns>
        private static AtariSTRom ResolveDefaultRomFamily()
        {
            if (AutoResolveRom(AtariSTRom.EmuTos).Length > 0) return AtariSTRom.EmuTos;
            if (AutoResolveRom(AtariSTRom.Tos).Length > 0) return AtariSTRom.Tos;
            return AtariSTRom.EmuTos;
        }

        /// <summary>
        /// Strictly resolve the ROM image for ONE family from the ROMs folder, with
        /// no fallback to the other family.
        /// </summary>
        /// <remarks>
        /// Used by <see cref="SelectRom"/> for an explicit <c>--rom=</c> switch: when
        /// the user asks for a specific family the machine must boot that family or
        /// keep the current ROM — never silently substitute the other one.
        /// </remarks>
        /// <param name="family">The ROM family to resolve.</param>
        /// <returns>OS ROM bytes for that family, or <see cref="Array.Empty{T}"/> when none exist.</returns>
        private static byte[] AutoResolveRom(AtariSTRom family)
        {
            // EmuTOS candidate filenames. `emutos.img` is the name this repo ships
            // the bundled GPL build under; `etos256*.img` are the upstream SourceForge
            // release names for the 256 KB English builds (US / UK) that match the
            // $E00000 TOS-2.x layout.
            //
            // Original Atari TOS candidate filenames. `tos.img` is the verified image
            // on disk (TOS 2.06, 256 KB); the alternates cover common archive names
            // without forcing a rename.
            string[] candidates = family == AtariSTRom.EmuTos
                ? new[] { "emutos.img", "etos256us.img", "etos256uk.img", "etos256.img" }
                : new[] { "tos.img", "tos206.img", "tos.rom", "tos206.rom" };

            return TryResolveRomFiles(candidates);
        }

        /// <summary>
        /// Walk the firmware dirs for the first existing file in
        /// <paramref name="candidates"/> and return its bytes.
        /// </summary>
        /// <param name="candidates">Candidate filenames in priority order.</param>
        /// <returns>The file bytes, or <see cref="Array.Empty{T}"/> when none exist.</returns>
        private static byte[] TryResolveRomFiles(string[] candidates)
        {
            if (MachineBase.TryLoadFirmwareByFilename(
                    typeof(AtariSTMachine),
                    RetroCorePaths.GetMachineHome(typeof(AtariSTMachine)),
                    candidates,
                    out byte[] image,
                    out _)
                && image != null && image.Length > 0)
            {
                return image;
            }

            return Array.Empty<byte>();
        }

        // ── Bus construction ───────────────────────────────────────────────

        private static (SystemBus.SystemBus, MC68KCpu, string, uint, MC68901MFP, MC6850ACIA, MC6850ACIA, YM2149, WD17XXFDC, AtariSTDMA, AtariSTShifter, IKBDController, AtariSTMmu, AtariSTCartridge, AtariSTAddressTranslator, AtariSTAcsiController) BuildComponents(string configId)
        {
            string id = string.IsNullOrEmpty(configId) ? "1040" : configId.ToUpperInvariant();

            uint ramBytes = id switch
            {
                "520" => 512u * 1024u,
                "1040" => 1024u * 1024u,
                "MEGA1" => 1u * 1024u * 1024u,
                "MEGA2" => 2u * 1024u * 1024u,
                "MEGA4" => 4u * 1024u * 1024u,
                _ => 1024u * 1024u,
            };

            // Construct every chip up front. The Shifter and DMA stay
            // bus-agnostic (no ISystemBus reference): the Shifter fetches video
            // bytes through an AtariSTShifterRamRead callback and the DMA reads /
            // writes RAM during sector transfers through its own accessors. Both
            // callbacks are wired AFTER Build() to the PHYSICAL bus (space 0).
            AtariSTMmu mmu = new AtariSTMmu(0xFF8000, 2, "MMU");
            MC68901MFP mfp = new MC68901MFP(0xFFFA00, 0x40, "MFP");
            // The keyboard + MIDI ACIAs are PURE MC6850s (status at base+0, data at
            // base+1 — the natural single-chip RS=A0 layout). The ST actually wires
            // RS to A1 and hangs them off the upper data byte, so its registers are
            // 2 bytes apart ($FFFC00/$FFFC02 keyboard, $FFFC04/$FFFC06 MIDI). That
            // board-level spacing is decoded by AtariSTAciaDecoder (installed on the
            // bus below) — NOT baked into the chip — so the silicon model stays
            // pure. (EmuTOS/TOS read the keyboard data register at $FFFC02; the
            // decoder routes it to the chip's data register so the RX FIFO is
            // dequeued and RDRF clears — without that, ikbd_reset()'s drain loop
            // while(ikbd_readb(5)) spins forever and EmuTOS hangs at the version line.)
            MC6850ACIA kbd = new MC6850ACIA(0xFFFC00, 2, "KBD-ACIA");
            MC6850ACIA midi = new MC6850ACIA(0xFFFC04, 2, "MIDI-ACIA");
            AtariSTAciaDecoder aciaDecoder = new AtariSTAciaDecoder(kbd, midi, 0xFFFC00, "ACIA-decoder");
            // The PSG occupies the whole $FF8800-$FF88FF sound window. The ST glue
            // decodes ONLY A1 (select vs data), so the two ports mirror every 4 bytes
            // across the window; mapping the full 256 bytes makes those mirrors
            // ($FF8804/$FF8806/...) resolve to the chip instead of bus-erroring (some
            // games poke the PSG through the mirror addresses — see YM2149.WriteByte).
            YM2149 psg = new YM2149(0xFF8800, 0x100, "YM2149");
            WD17XXFDC fdc = new WD17XXFDC(name: "WD1772", chip: ChipType.WD1772);
            AtariSTDMA dma = new AtariSTDMA(fdc, 0xFF8604, 10, "AtariST-DMA");
            // ACSI hard-disk target — the DMA routes to it when the host selects
            // the ACSI gate (mode bit 0x08). Block-backed via AddController/acsi0.
            AtariSTAcsiController acsi = new AtariSTAcsiController("AtariST-ACSI");
            dma.AttachAcsi(acsi);
            AtariSTShifter shifter = new AtariSTShifter(
                ramRead: null,            // wired post-Build via SetRamRead
                onLayout: null,
                startAddress: 0xFF8200,
                length: 0x70,
                name: "Shifter");
            AtariSTCartridge cartridge = new AtariSTCartridge(0xFA0000, 0x20000, "Cartridge");
            IKBDController ikbd = new IKBDController("AtariST-IKBD");

            // Canonical MMU-machine composition. The ST has no paging, but the
            // address decode + bus-error generation lives in an
            // AtariSTAddressTranslator plugged into the CPU (see below), and the
            // CPU reaches memory through cpu.State.Translator → ReadPhysical(pa,
            // space) — the same path the Sun / Mac MMU machines use. So RAM and
            // every memory-mapped chip are declared inside a single physical
            // space (space 0) via .Space(...).Device(...); the chips go in the
            // space's slow-path mapper (no auto-scheduling — they are scheduled
            // explicitly at their silicon clocks in the constructor). The TOS ROM
            // is installed into this space by LoadTosRom (the bytes are not known
            // at build time).
            SystemBus.SystemBus bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.MC68000)
                .Memory()
                    .Space((int)AtariSTSpace.Physical, "ST")
                        .Ram(0x000000, ramBytes - 1, "Main_RAM")
                        .Device(mmu, "MMU")             // $FF8000-$FF8001 memory config
                        .Device(shifter, "Shifter")     // $FF8200-$FF826F video registers
                        .Device(dma, "AtariST-DMA")     // $FF8604-$FF860D FDC/HDC DMA
                        .Device(psg, "YM2149")          // $FF8800-$FF88FF PSG (A1-decoded, mirrored)
                        .Device(mfp, "MFP")             // $FFFA00-$FFFA3F MC68901
                        .Device(aciaDecoder, "ACIA-decoder") // $FFFC00-$FFFC07 → keyboard/MIDI MC6850s (RS=A1 board decode)
                        .Device(cartridge, "Cartridge") // $FA0000-$FBFFFF cartridge window
                .Build();
            // Endian flows automatically when MC68KCpu is constructed —
            // CpuBase reads it from the [CpuDescription] attribute.

            // The bus-agnostic chips read/write RAM through the PHYSICAL bus
            // (space 0) — the video base / DMA address are already physical
            // addresses, so they bypass the translator (correct: hardware DMA /
            // video fetch reads the bus directly, not through the CPU decode).
            shifter.SetRamRead(addr => bus.ReadPhysical(addr, (int)AtariSTSpace.Physical));
            dma.SetMemoryAccessors(
                read: addr => bus.ReadPhysical(addr, (int)AtariSTSpace.Physical),
                write: (addr, v) => bus.WritePhysical(addr, (int)AtariSTSpace.Physical, v));

            AtariSTAddressTranslator translator = new AtariSTAddressTranslator();

            MC68KCpu cpu = new MC68KCpu(bus, CpuLevel.M68000);
            // Plug the ST address decoder into the CPU (Option-E translator path).
            // Every CPU access now flows translator.Translate(va) → either a bus
            // error (TranslationFault.BusError → 68K vector 2) or
            // bus.ReadPhysical(pa, space). The ST is the first NuGet machine on
            // this canonical path; MMU translation is identity, the decode does
            // the work.
            cpu.State.PhysicalBus = bus;
            cpu.State.Translator = translator;

            return (bus, cpu, id, ramBytes, mfp, kbd, midi, psg, fdc, dma, shifter, ikbd, mmu, cartridge, translator, acsi);
        }

        // ── Wiring ──────────────────────────────────────────────────────────

        private void WireInterrupts()
        {
            // VECTORED MFP at CPU IPL 6 (Phase 3). The MC68901 supplies a vector
            // during the 68000's interrupt-acknowledge cycle: TOS programs the MFP
            // Vector Register (observed VR = $48 → base $40, software-EOI) and
            // installs its handlers at the vectored addresses $40 + channel — NOT
            // the level-6 autovector ($78). So an autovector dispatch lands on the
            // wrong handler and the device interrupt is never serviced (e.g. the
            // IKBD-response handler that clears the keyboard busy flag never runs).
            //
            // Two-step, per the MC68901 IACK protocol:
            //  1. When the MFP asserts its IRQ, raise CPU level 6 and set the
            //     pending VECTOR by PEEKING the MFP (read-only — no state change).
            //  2. When the CPU actually acknowledges level 6, drive the MFP's
            //     acknowledge cycle: set in-service (software-EOI), clear the
            //     pending bit, and re-edge the IRQ so a still-pending lower-
            //     priority channel re-asserts.
            _mfp.OnIRQ += asserted =>
            {
                // Track the MFP IRQ as a LEVEL signal (not a one-shot) so it can't
                // be lost if a lower-priority HBL/VBL is also pending.
                _mfpIrq = asserted;
                RecomputeInterruptLevel();
            };

            _cpu.OnInterruptAcknowledged += (level, vector) =>
            {
                switch (level)
                {
                    case 6:
                        // Drive the MFP acknowledge cycle (software-EOI in-service
                        // set, pending clear, IRQ re-edge). Its OnIRQ callback
                        // updates _mfpIrq, so the recompute below re-asserts the
                        // next-highest pending source.
                        _mfp.HandleInterruptAcknowledge();
                        break;
                    case 4:
                        _vblPending = false;
                        break;
                    case 2:
                        _hblPending = false;
                        break;
                }
                RecomputeInterruptLevel();
            };

            // ACIA IRQs (keyboard + MIDI) are wired-AND onto MFP GPIP4 (active low): the
            // line is LOW while EITHER ACIA asserts its /IRQ. Track both and OR them rather
            // than letting each ACIA poke GPIP4 independently — otherwise one ACIA
            // deasserting would raise the line and lose the other's still-asserted IRQ
            // (the same wire-OR pattern UpdateDiskInterrupt uses for GPIP5).
            _kbdAcia.OnIRQ += asserted => { _kbdAciaIrq = asserted; UpdateAciaInterrupt(); };
            _midiAcia.OnIRQ += asserted => { _midiAciaIrq = asserted; UpdateAciaInterrupt(); };

            // GPIP7 = monochrome-monitor detect — a COMBINATIONAL input the MFP
            // samples live on every GPDR ($FFFA01) read (the reference computes
            // it on read, not as a latched level). On a plain STF it is simply
            // the monitor strap: colour monitor → GPIP7 = 1, monochrome → 0.
            //
            // _colorMonitor is the single monitor master-signal: this same field
            // selects the boot resolution (see the Monitor property). Wiring the
            // detect here — through the PIA-style ref-byte OnGpipRead hook —
            // instead of a one-shot poke keeps it correct across every read and
            // every Reset (the subscription is installed once at construction).
            //
            // STE/TT additionally XOR this bit with the DMA-sound XSINT line and
            // Falcon uses DMA-sound alone; those variants compose their own bit
            // in this same hook when those machines are ported — the machine owns
            // the formula, the generic MC68901 chip does not.
            _mfp.OnGpipRead += (ref byte value) =>
            {
                if (_colorMonitor)
                    value |= 0x80;                      // colour monitor → GPIP7 = 1
                else
                    value &= unchecked((byte)~0x80);    // mono monitor   → GPIP7 = 0
            };
        }

        /// <summary>
        /// GLUE/MFP interrupt priority encoder: set the CPU's pending interrupt
        /// level + vector to the highest currently-asserted source. MFP (level 6)
        /// is vectored (the CPU IACKs the MFP for <c>(VR &amp; 0xF0) | channel</c>);
        /// VBL (4) and HBL (2) are auto-vectored. A source stays asserted until
        /// its handler is acknowledged, so a higher level never permanently loses
        /// a lower pending one — they re-assert in priority order.
        /// </summary>
        private void RecomputeInterruptLevel()
        {
            if (_mfpIrq)
            {
                _cpu.PendingInterruptLevel = 6;
                _cpu.PendingInterruptVector = _mfp.PeekInterruptVector();
            }
            else if (_vblPending)
            {
                _cpu.PendingInterruptLevel = 4;
                _cpu.PendingInterruptVector = 0;   // auto-vector ($78 = 24+4 → vector 28)
            }
            else if (_hblPending)
            {
                _cpu.PendingInterruptLevel = 2;
                _cpu.PendingInterruptVector = 0;   // auto-vector ($68 = 24+2 → vector 26)
            }
            else
            {
                _cpu.PendingInterruptLevel = 0;
                _cpu.PendingInterruptVector = 0;
            }
        }

        private void WireFdcDma()
        {
            // Both drive mechanisms (A: and B:) feed the same shared disk-interrupt and
            // DMA data phase, so wire each drive's WD1772 the same way. Only the
            // currently-selected drive runs a command at a time, so routing both drives'
            // /DRQ and /INTRQ to the one DMA + GPIP5 is safe (the inactive drive is idle).
            WireFdcIrq(_fdc);
            WireFdcIrq(_fdcB);

            _fdc.SetReady(true);
            _fdcB.SetReady(true);

            // The ST's floppy drives are permanently wired, so each drive must be
            // DETECTABLE (and show its desktop icon) even with no disk inserted —
            // EmuTOS's flop_detect_drive() RESTORE must succeed on an empty-but-present
            // drive. Without this, booting with no floppy left _nflops = 0 and NO drive
            // icon, forcing a reboot to insert a disk. An empty drive still fails
            // READ/WRITE (NOT_READY), so accessing it surfaces a read error rather than
            // a missing drive — and a disk can be inserted after boot without rebooting.
            _fdc.SetAllowEmptyDrivePresent(true);
            _fdcB.SetAllowEmptyDrivePresent(true);

            // The DMA starts mediating for drive A:; the PSG drive-select line below
            // swaps it to drive B: when that drive is selected.
            _dma.SetActiveFdc(_fdc);

            // ACSI bus _IRQ shares MFP GPIP5 with the FDC /INTRQ (wire-OR). Track it
            // and OR it in rather than driving GPIP5 directly, so the FDC and ACSI
            // sources never clobber each other.
            _dma.SetAcsiIrqCallback(asserted =>
            {
                _acsiIrq = asserted;
                UpdateDiskInterrupt();
            });

            // YM2149 PSG port A carries the floppy drive-select + side lines (EmuTOS
            // bios/floppy.c convert_drive_and_side): bit 0 = side (0 → side 1), bit 1
            // = drive 0 (A:) select (active LOW), bit 2 = drive 1 (B:) select (active
            // LOW). Exactly one drive is normally selected at a time; we route the DMA
            // and the head-side line to that drive and mark it present. When neither is
            // selected, the current drive is marked absent. Both drives exist, so EmuTOS
            // detects A: AND B: and shows both desktop icons.
            _psg.OnPortAWrite += portA =>
            {
                bool drive0Selected = (portA & 0x02) == 0;
                bool drive1Selected = (portA & 0x04) == 0;

                // Drive 1 (B:) takes precedence if both lines are asserted (a degenerate
                // state real software avoids); otherwise drive 0 (A:), else none.
                int drive = drive1Selected ? 1 : 0;
                bool present = drive0Selected || drive1Selected;

                // Head side select — bit 0, active LOW: bit0=1 → side 0, bit0=0 →
                // side 1 (MAME atarist.cpp floppy->ss_w(BIT(data,0)?0:1); Hatari
                // Side=(~io_porta)&1). The WD1772 has no side pin, so this external
                // line IS the head side. Without it every double-sided disk read only
                // side 0, and a single-sided disk's side-1 probe wrongly succeeded —
                // making TOS mis-detect the format and report "drive A: not responding".
                int side = (portA & 0x01) == 0 ? 1 : 0;

                // Route the DMA + control lines to the drive's ACTIVE controller — the STX
                // controller when a .stx copy-protected disk is in that drive, otherwise the
                // standard WD17XX. The STX controller is always "present" (it only exists
                // when a disk is inserted); the WD path honours the drive-select present line.
                StxFloppyController? stx = _stx[drive];
                if (stx != null)
                {
                    _dma.SetActiveFdc(stx);
                    stx.SetSide(side);
                }
                else
                {
                    WD17XXFDC active = drive == 1 ? _fdcB : _fdc;
                    _dma.SetActiveFdc(active);
                    active.SetDrivePresent(present);
                    active.SetSide(side);
                }
            };
        }

        /// <summary>
        /// Wire one drive's WD1772 interrupt lines to the shared DMA data phase and the
        /// MFP GPIP5 disk-interrupt line. Shared by both drive A: and drive B: so the two
        /// mechanisms behave identically — only the selected drive is ever active.
        /// </summary>
        /// <param name="fdc">The drive's floppy controller to wire.</param>
        private void WireFdcIrq(WD17XXFDC fdc)
        {
            fdc.OnIrqtRequest += (it, value) =>
            {
                switch (it)
                {
                    case InterruptType.DataRequest:
                        if (value) _dma.HandleDRQ();
                        break;
                    case InterruptType.Interrupt:
                        // On the RISING edge, let the DMA finish its data phase
                        // (flush FIFO, decrement sector count).
                        if (value) _dma.HandleINTRQ();
                        // The WD1772 /INTRQ is wired to MFP GPIP5 (the shared disk
                        // interrupt). Track it and OR it with the ACSI source so a
                        // completed FDC command (e.g. the RESTORE that EmuTOS's
                        // flop_detect_drive issues) pulls GPIP5 low and releases
                        // timeout_gpip — WITHOUT this the floppy drive is never
                        // detected (no drive A: on the desktop) because flopcmd()
                        // always times out before it can read the TRACK0 status bit.
                        _fdcIntrq = value;
                        UpdateDiskInterrupt();
                        break;
                }
            };
        }

        /// <summary>
        /// Get (creating + wiring on first use) the STX (PASTI) controller for a drive. Its
        /// /DRQ and /INTRQ feed the SAME DMA data phase and shared MFP GPIP5 disk interrupt
        /// as the WD path, so a protected disk behaves identically on the bus — only the
        /// data source (weak bits, etc.) differs.
        /// </summary>
        /// <param name="drive">Drive number: 0 = A:, 1 = B:.</param>
        /// <returns>The drive's STX controller.</returns>
        private StxFloppyController EnsureStxController(int drive)
        {
            StxFloppyController? existing = _stx[drive];
            if (existing != null) return existing;

            StxFloppyController stx = new StxFloppyController(name: drive == 0 ? "STX-FDC-A" : "STX-FDC-B");
            stx.OnDataRequest += () => _dma.HandleDRQ();
            stx.OnInterruptRequest += asserted =>
            {
                if (asserted) _dma.HandleINTRQ();
                _fdcIntrq = asserted;
                UpdateDiskInterrupt();
            };
            _stx[drive] = stx;
            return stx;
        }

        /// <summary>
        /// Drive the shared disk-interrupt line on MFP GPIP5 (active low) from the
        /// wire-OR of the WD1772 /INTRQ and the ACSI/HDC interrupt. GPIP5 is held
        /// LOW while either source is asserted; it returns HIGH only when both are
        /// clear. EmuTOS polls this line via <c>timeout_gpip()</c> to wait for FDC
        /// and ACSI commands to complete.
        /// </summary>
        private void UpdateDiskInterrupt()
        {
            bool asserted = _fdcIntrq || _acsiIrq;
            _mfp.gpio_input(5, !asserted);
        }

        /// <summary>
        /// Drive MFP GPIP4 (active low) from the wire-AND of the keyboard and MIDI MC6850
        /// ACIA interrupt lines. GPIP4 is held LOW while EITHER ACIA asserts its /IRQ and
        /// returns HIGH only when both are clear, so neither ACIA can drop the other's IRQ.
        /// </summary>
        private void UpdateAciaInterrupt()
        {
            bool asserted = _kbdAciaIrq || _midiAciaIrq;
            _mfp.gpio_input(4, !asserted);
        }

        private void WireKeyboardChain()
        {
            // Host writes from TOS to $FFFC02 (keyboard ACIA TX) → IKBD command parser.
            _kbdAcia.OnTransmitData += b => _ikbd.ReceiveFromHost(b);

            // IKBD response bytes → keyboard ACIA RX register.
            _ikbd.OnSendByte += b => _kbdAcia.ReceiveData(b);
        }

        // The joystick byte the IKBD takes (IKBDController.SetJoystick): the four direction
        // switches in socket-pin order and the fire button in bit 7. Which bit is which direction
        // is not in the ikbd protocol document: Nuget/BUGS.md row "Atari ST joystick direction
        // bits".
        private const byte JoyUp = 0x01;
        private const byte JoyDown = 0x02;
        private const byte JoyLeft = 0x04;
        private const byte JoyRight = 0x08;
        private const byte JoyFire = 0x80;

        /// <summary>
        /// The id of the controller port on the mouse socket (port 0).
        /// </summary>
        public const string Joystick0PortId = "joystick0";

        /// <summary>
        /// The id of the controller port on the joystick socket (port 1).
        /// </summary>
        public const string Joystick1PortId = "joystick1";

        /// <summary>
        /// Gets the mouse socket as a controller port: joystick 0. The IKBD reads it as a mouse
        /// after a reset and as a joystick after a joystick command (ikbd protocol, section 8).
        /// By default it takes pad 2 and the arrow keys.
        /// </summary>
        public static ControllerPortInfo Joystick0Port { get; } = ControllerPortInfo.SwitchPort(Joystick0PortId, "Joystick 0 (mouse socket)", fireButtons: 1, padIndex: 1);

        /// <summary>
        /// Gets the joystick socket as a controller port: joystick 1, the one the IKBD reports
        /// after a reset. By default it takes pad 1 and the numeric keypad.
        /// </summary>
        public static ControllerPortInfo Joystick1Port { get; } = ControllerPortInfo.SwitchPort(Joystick1PortId, "Joystick 1", fireButtons: 1, padIndex: 0);

        private void WireJoysticks()
        {
            // The IKBD's two joystick sockets, in the machine's order (port 0, port 1), through the
            // shared controller code. "The ikbd defaults to mouse position reporting ... and
            // joystick event reporting mode for joystick 1" (ikbd protocol, section 8), so pad 1
            // goes to joystick 1 by the port's own default, not by its place in the list.
            AddControllerPort(Joystick0Port, OnJoystick0Changed);
            AddControllerPort(Joystick1Port, OnJoystick1Changed);
        }

        // The mouse socket changed: hand joystick 0's switches to the IKBD.
        private void OnJoystick0Changed(ControllerPort port)
        {
            _ikbd.SetJoystick(0, port.State.ToSwitchBits(JoyUp, JoyDown, JoyLeft, JoyRight, JoyFire));
        }

        // The joystick socket changed: hand joystick 1's switches to the IKBD.
        private void OnJoystick1Changed(ControllerPort port)
        {
            _ikbd.SetJoystick(1, port.State.ToSwitchBits(JoyUp, JoyDown, JoyLeft, JoyRight, JoyFire));
        }

        /// <summary>Storage slot id for the ST floppy drives (the slot exposes both units).</summary>
        private const string FloppyControllerId = "floppy0";

        /// <summary>Per-drive StorageManager controller id for a floppy drive (0 = A:, 1 = B:).</summary>
        /// <param name="drive">Drive number: 0 for A:, 1 for B:.</param>
        /// <returns>The controller id the drive's WD1772 reads its blocks from.</returns>
        private static string FloppyDriveControllerId(int drive) => drive == 0 ? "floppy0" : "floppy1";

        private void WireFloppyStorage()
        {
            // Each drive's WD1772 reads its blocks from its OWN StorageManager controller
            // id (the canonical multi-drive pattern, as the Dragon's DragonDosCartridge
            // does for its four drives): InsertMountedFloppy always reads (ControllerId,
            // unit 0), so the drive number is encoded in the controller id, not the unit.
            AddController(FloppyDriveControllerId(0), _fdc);    // drive A:
            AddController(FloppyDriveControllerId(1), _fdcB);   // drive B:

            // One "floppy0" slot exposing two units (A: = unit 0, B: = unit 1). The host
            // (retrocore-cli mount / AutoMount of the declared Disks MediaDirectory) mounts
            // a .st/.img/.msa image on either unit; the mount routes to the matching drive's
            // WD1772, which re-reads the geometry from its StorageManager-backed unit.
            // Both drives are permanently present (see WireFdcDma), so EmuTOS shows both
            // A: and B: desktop icons; an empty drive fails on access rather than vanishing.
            Storage.RegisterSlot(
                new StorageSlotDescriptor(FloppyControllerId, MachineMediaType.Disks, 2,
                    "Atari ST floppy drive", new[] { ".st", ".img", ".msa", ".stx" }),
                mountHandler: (unit, stream, name, readOnly) =>
                {
                    if (unit != 0 && unit != 1) return false;
                    byte[] bytes = ReadAllBytes(stream);
                    if (bytes.Length == 0) return false;

                    // Route by format: a PASTI (.stx) copy-protected image goes to the STX
                    // controller for this drive; everything else (.st / .img / .msa) uses
                    // the standard WD17XX sector-image path. The two are mutually exclusive
                    // per drive, so inserting one clears the other.
                    if (StxDiskImage.LooksLikeStx(bytes))
                        return MountStxDisk(unit, bytes, readOnly);

                    if (IsMsaName(name))
                    {
                        byte[]? sectors = MsaStorageHandle.Unpack(bytes, out _, out string? problem);
                        if (sectors == null)
                        {
                            Logger.Log($"[AtariST] {name} refused on drive {unit}: {problem}", Logger.LogLevel.Warning);
                            return false;
                        }
                        bytes = sectors;
                    }

                    // Standard sector-image disk: drop any STX disk first, then mount via
                    // the WD path (StorageManager-backed block reads).
                    _stx[unit]?.EjectDisk();
                    string ctrl = FloppyDriveControllerId(unit);
                    if (!StorageManager.MountFromData(ctrl, 0, name, bytes, readOnly))
                        return false;
                    return InsertMountedDisk(unit, readOnly);
                },
                mountFileHandler: MountFloppyFile,
                unmountHandler: unit =>
                {
                    if (unit != 0 && unit != 1) return false;
                    EjectFloppy(unit);
                    return true;
                },
                isMountedHandler: unit =>
                    (unit == 0 || unit == 1)
                    && ((_stx[unit]?.HasDisk ?? false) || StorageManager.IsMounted(FloppyDriveControllerId(unit), 0)),
                mediaProblemHandler: FindFloppyProblem);
            Storage.SetMountNote(FloppyControllerId, unit => DriveFile.WriteProtectNote(StorageManager, FloppyDriveControllerId(unit), 0));
        }

        // A floppy from a file: what the guest writes goes to the file at once (the storage manager's
        // file handle does it, as for the hard disks of other machines). The stream handler of the slot,
        // for a host without files, keeps it in memory.
        private bool MountFloppyFile(int unit, string path, bool readOnly)
        {
            if (unit != 0 && unit != 1) return false;

            try
            {
                using FileStream file = DiskImageFile.Open(path, readOnly: true);
                byte[] start = new byte[16];
                file.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
                if (StxDiskImage.LooksLikeStx(start))
                {
                    file.Position = 0;
                    return MountStxDisk(unit, ReadAllBytes(file), readOnly);
                }
            }
            catch (IOException ex)
            {
                Logger.Log($"[AtariST] {path} cannot be read: {ex.Message}", Logger.LogLevel.Warning);
                return false;
            }

            WD17XXFDC drive = unit == 0 ? _fdc : _fdcB;
            if (!DriveFile.Mount(StorageManager, FloppyDriveControllerId(unit), 0, path, readOnly,
                drive.InsertMountedFloppy, drive.RemoveFloppy, IsMsaName(path) ? MsaStorageHandle.Open : null))
            {
                return false;
            }
            _stx[unit]?.EjectDisk();
            return true;
        }

        // Puts what the storage manager holds for the drive into it.
        private bool InsertMountedDisk(int unit, bool readOnly)
        {
            WD17XXFDC drive = unit == 0 ? _fdc : _fdcB;
            return DriveFile.Insert(StorageManager, FloppyDriveControllerId(unit), 0, readOnly, drive.InsertMountedFloppy, drive.RemoveFloppy);
        }

        private void EjectFloppy(int unit)
        {
            _stx[unit]?.EjectDisk();
            DriveFile.Eject(StorageManager, FloppyDriveControllerId(unit), 0, (unit == 0 ? _fdc : _fdcB).RemoveFloppy);
        }

        private static bool IsMsaName(string name) => name.EndsWith(".msa", System.StringComparison.OrdinalIgnoreCase);

        // Why the drive cannot take a file, in words for the user, or null. Only .msa files are looked
        // into; hosts ask this before they offer a file, and after a refused mount.
        private static string? FindFloppyProblem(int unit, string path)
        {
            if (!IsMsaName(path)) return null;
            try
            {
                using FileStream file = DiskImageFile.Open(path, readOnly: true);
                MsaStorageHandle.Unpack(ReadAllBytes(file), out _, out string? problem);
                return problem;
            }
            catch (IOException ex)
            {
                return ex.Message;
            }
            catch (System.UnauthorizedAccessException ex)
            {
                return ex.Message;
            }
        }

        /// <summary>
        /// Mount a PASTI (<c>.stx</c>) copy-protected image on a floppy drive: parse it,
        /// hand it to the drive's STX controller, and select that controller for the drive.
        /// </summary>
        /// <param name="unit">Drive unit: 0 = A:, 1 = B:.</param>
        /// <param name="bytes">The raw <c>.stx</c> image bytes.</param>
        /// <param name="readOnly"><see langword="true"/> to insert the disk write-protected.</param>
        /// <returns><see langword="true"/> when the image parsed and was inserted.</returns>
        private bool MountStxDisk(int unit, byte[] bytes, bool readOnly)
        {
            StxDiskImage image;
            try
            {
                image = StxDiskImage.Parse(bytes);
            }
            catch (System.Exception ex)
            {
                Logger.Log($"[AtariST] Failed to parse .stx image on drive {unit}: {ex.Message}",
                    Logger.LogLevel.Warning);
                return false;
            }

            // Drop any standard disk that was on this drive's WD controller, then insert the
            // protected image into the (lazily created + IRQ-wired) STX controller.
            (unit == 0 ? _fdc : _fdcB).RemoveFloppy();
            StorageManager.Unmount(FloppyDriveControllerId(unit), 0);
            EnsureStxController(unit).InsertDisk(image, readOnly);
            return true;
        }

        /// <summary>
        /// Launch a guest program through GEMDOS <c>Pexec(0)</c> (load-and-go) — the same
        /// call the GEM desktop makes when you double-click a <c>.PRG</c>. Use this to run a
        /// program from a mounted disk (e.g. a game's launcher) without navigating the
        /// desktop.
        /// </summary>
        /// <param name="guestPath">
        /// GEMDOS path of the program to run, e.g. <c>"A:\\MONKEY.PRG"</c>.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when the launch was injected; <see langword="false"/> when
        /// the machine is not yet booted to the desktop (no sane <c>_memtop</c>) or the path
        /// is empty.
        /// </returns>
        /// <remarks>
        /// The machine MUST already be booted to the GEM desktop (GEMDOS + AES live) — call
        /// this after the boot run-loop has reached the desktop idle. It writes a tiny 68000
        /// launcher stub + the filename just below the TPA top (<c>_memtop</c>), points the
        /// CPU at the stub in user mode, and returns; the program loads and runs on the next
        /// <see cref="Run(int)"/>. The filename region is consumed by GEMDOS before the child
        /// program's stack reaches it, so it is safe for the brief window required. See the
        /// <c>AtariStGameBootPanicDiagnostic</c> tests for the verified end-to-end flow.
        /// </remarks>
        public bool LaunchGuestProgram(string guestPath)
        {
            if (string.IsNullOrEmpty(guestPath)) return false;

            // _memtop ($436, big-endian long) — top of the TPA RAM. A sane value means
            // GEMDOS has booted and laid out memory; a zero/garbage value means "not booted".
            uint memtop = (uint)((_cpu.ReadByteForDebugger(0x436) << 24)
                                 | (_cpu.ReadByteForDebugger(0x437) << 16)
                                 | (_cpu.ReadByteForDebugger(0x438) << 8)
                                 | _cpu.ReadByteForDebugger(0x439));
            if (memtop <= 0x10000u || memtop >= 0x01000000u) return false;

            // Scratch just below the TPA top: launcher stub + filename + cmdline.
            uint scratch = (memtop - 0x100) & 0xFFFFFFFE;   // word-align
            uint fnameAddr = scratch + 0x40;
            uint cmdAddr = scratch + 0x60;

            // 68000 launcher stub:
            //   move.l #0,-(sp)          ; env = NULL (inherit)
            //   move.l #cmdAddr,-(sp)    ; command line (empty Pascal string)
            //   move.l #fnameAddr,-(sp)  ; filename
            //   move.w #0,-(sp)          ; mode 0 = load and go
            //   move.w #$4B,-(sp)        ; GEMDOS Pexec
            //   trap  #1
            //   bra.s *                  ; spin if it ever returns (it won't — program runs)
            byte[] stub =
            {
                0x2F, 0x3C, 0x00, 0x00, 0x00, 0x00,
                0x2F, 0x3C, (byte)(cmdAddr >> 24), (byte)(cmdAddr >> 16), (byte)(cmdAddr >> 8), (byte)cmdAddr,
                0x2F, 0x3C, (byte)(fnameAddr >> 24), (byte)(fnameAddr >> 16), (byte)(fnameAddr >> 8), (byte)fnameAddr,
                0x3F, 0x3C, 0x00, 0x00,
                0x3F, 0x3C, 0x00, 0x4B,
                0x4E, 0x41,
                0x60, 0xFE,
            };
            for (int i = 0; i < stub.Length; i++)
                _cpu.WriteByteForDebugger(scratch + (uint)i, stub[i]);

            // Filename as a NUL-terminated C string.
            byte[] fname = System.Text.Encoding.ASCII.GetBytes(guestPath + "\0");
            for (int i = 0; i < fname.Length; i++)
                _cpu.WriteByteForDebugger(fnameAddr + (uint)i, fname[i]);

            // Empty command line: a single length byte of 0 (GEMDOS Pascal string).
            _cpu.WriteByteForDebugger(cmdAddr, 0x00);

            // Run the stub in user mode with a private stack just below the scratch.
            ref CpuState st = ref _cpu.State;
            st.SupervisorFlag = 0;
            st.USP = scratch - 0x80;
            SRHelpers.SetSR(ref st, 0x0000);   // user mode, IPL 0
            st.PC = scratch;
            return true;
        }

        /// <summary>Storage controller id for the ST ACSI hard disk (target 0).</summary>
        private const string AcsiControllerId = "acsi0";

        private void WireAcsiStorage()
        {
            // Wire the ACSI controller to the machine's StorageManager (block
            // read/write). The controller implements IStorageCallbackReceiver, so
            // AddController hooks up its (controllerId, unit) block access — the
            // same canonical storage contract the WD1772 floppy uses.
            AddController(AcsiControllerId, _acsi);

            // acsi0 storage slot — the host (retrocore-cli mount / AutoMount of the
            // declared HardDisks MediaDirectory) mounts a .img here on unit 0, and
            // the ACSI controller reads/writes its sectors through the
            // StorageManager-backed unit. EmuTOS scans ACSI target 0 for a boot
            // sector and chains its boot code from the image (e.g. the EmuTOS
            // bootloader sdcard-acsi.img).
            Storage.RegisterSlot(
                new StorageSlotDescriptor(AcsiControllerId, MachineMediaType.HardDisks, 1,
                    "Atari ST ACSI hard disk", new[] { ".img", ".acsi", ".hd" }),
                mountHandler: (unit, stream, name, readOnly) =>
                {
                    if (unit != 0) return false;
                    byte[] bytes = ReadAllBytes(stream);
                    if (bytes.Length == 0) return false;
                    return StorageManager.MountFromData(AcsiControllerId, unit, name, bytes, readOnly);
                },
                mountFileHandler: (unit, path, readOnly) =>
                    DriveFile.Mount(StorageManager, AcsiControllerId, unit, path, readOnly, insert: null, remove: null),
                unmountHandler: unit =>
                {
                    StorageManager.Unmount(AcsiControllerId, unit);
                    return true;
                },
                isMountedHandler: unit => StorageManager.IsMounted(AcsiControllerId, unit));
            Storage.SetMountNote(AcsiControllerId, unit => DriveFile.WriteProtectNote(StorageManager, AcsiControllerId, unit));
        }

        /// <summary>
        /// Auto-mount a default ACSI hard-disk image from the machine's <c>HardDisks</c>
        /// folder so drive C: is present out of the box, the way a real ST's permanently
        /// connected hard disk is. Prefers the bundled EmuTOS bootloader image
        /// (<c>sdcard-acsi.img</c>); otherwise mounts the first <c>.img</c> found.
        /// </summary>
        /// <remarks>
        /// Called ONLY from the host-facing parameterless constructors. The host-side
        /// AutoMount only recognises convention-named files (<c>HD0.img</c>), so an image
        /// under any other name (e.g. <c>sdcard-acsi.img</c>) would otherwise never be
        /// picked up and the desktop would show no C: drive. An explicit later mount
        /// (a host <c>machine.mount acsi0 …</c>) simply replaces this default.
        /// </remarks>
        protected void AutoMountDefaultHardDisk()
        {
            try
            {
                string hddDir = System.IO.Path.Combine(
                    RetroCorePaths.GetMachineHome(typeof(AtariSTMachine)), "HardDisks");
                if (!System.IO.Directory.Exists(hddDir)) return;

                // Preferred default first (the bundled EmuTOS bootloader image), then the
                // first .img in the folder (sorted for a deterministic pick).
                string path;
                string preferred = System.IO.Path.Combine(hddDir, "sdcard-acsi.img");
                if (System.IO.File.Exists(preferred))
                {
                    path = preferred;
                }
                else
                {
                    string[] imgs = System.IO.Directory.GetFiles(hddDir, "*.img");
                    if (imgs.Length == 0) return;
                    System.Array.Sort(imgs);
                    path = imgs[0];
                }

                // Read the image fully and mount it from memory on the ACSI controller
                // (unit 0) — exactly what the slot's stream mount handler does, but
                // without holding a FileStream open. File.ReadAllBytes opens with
                // shared-read and closes immediately, so this never locks the image (the
                // slot's path mount keeps the stream open, which would otherwise collide
                // with a later explicit RW mount of the same file). EmuTOS scans the
                // partition during its boot run and assigns drive C:.
                byte[] bytes = System.IO.File.ReadAllBytes(path);
                if (bytes.Length == 0) return;
                StorageManager.MountFromData(
                    AcsiControllerId, 0, System.IO.Path.GetFileName(path), bytes, readOnly: false);
            }
            catch (System.Exception ex)
            {
                // A missing / locked / unreadable default image must never crash machine
                // construction — drive C: simply won't appear until an image is mounted.
                Logger.Log($"[AtariST] Default hard-disk auto-mount skipped: {ex.Message}",
                    Logger.LogLevel.Warning);
            }
        }

        private static byte[] ReadAllBytes(System.IO.Stream stream)
        {
            using System.IO.MemoryStream ms = new System.IO.MemoryStream();
            stream.CopyTo(ms);
            return ms.ToArray();
        }

        // ── BLiTTER ─────────────────────────────────────────────────────────

        /// <summary>
        /// Install + wire the BLiTTER on a blitter-equipped model. A no-op when the
        /// model has no blitter (<see cref="_blitter"/> is <see langword="null"/>).
        /// </summary>
        /// <remarks>
        /// Three hook-ups, mirroring the real Mega ST glue:
        ///  - RAM access — the blitter reads/writes 16-bit words straight from the
        ///    physical space (big-endian), exactly like the Shifter video fetch and
        ///    the FDC DMA: hardware block transfers go to the bus directly, not
        ///    through the CPU's address decode.
        ///  - Address decode — the decoder is told a blitter is fitted so the
        ///    <c>$FF8A00-$FF8A3F</c> window acknowledges instead of bus-erroring
        ///    (the plain-ST default that makes TOS record "no blitter").
        ///  - GPU-done interrupt — the blitter's completion drives MFP GPIP line 3
        ///    (<c>MFP_GPIP_LINE_GPU_DONE</c>, Hatari <c>blitter.c</c>): HIGH while
        ///    the blit runs, LOW on completion. That HIGH→LOW falling edge is the
        ///    active edge that requests the MFP interrupt. Our blit runs to
        ///    completion synchronously, so the edge is emitted from the done hook.
        ///  - Bus install — the chip is added to the physical space's slow-path
        ///    mapper (the same mapper the Shifter / MFP / PSG live in) so CPU
        ///    reads/writes to <c>$FF8A00-$FF8A3D</c> reach the chip.
        /// </remarks>
        private void WireBlitter()
        {
            if (_blitter == null) return;

            // Blitter block transfers read/write the physical space directly as
            // big-endian 16-bit words (ReadPhysical16/WritePhysical16 honour the
            // bus endian, which is big-endian for the 68000).
            _blitter.AttachRam(
                readWord: addr => _bus.ReadPhysical16(addr, (int)AtariSTSpace.Physical),
                writeWord: (addr, v) => _bus.WritePhysical16(addr, (int)AtariSTSpace.Physical, v));

            // GPU-done → MFP GPIP3 (active-low, falling edge on completion).
            _blitter.OnDone += OnBlitterDone;

            // The decoder must acknowledge the $FF8A00 window now that a blitter is
            // fitted (otherwise the CPU would bus-error before reaching the chip).
            _translator.SetBlitterPresent(true);

            // Map the chip into the physical space's slow-path mapper so CPU
            // accesses to $FF8A00-$FF8A3D land on it (same mapper as the Shifter).
            _bus.GetSpaceMapper((int)AtariSTSpace.Physical).InstallDevice(_blitter, "BLiTTER");
        }

        /// <summary>
        /// Drive the BLiTTER "GPU done" signal on MFP GPIP line 3. The line is HIGH
        /// while the blit runs and LOW on completion; the HIGH→LOW falling edge is
        /// the MFP active edge that requests the blitter-complete interrupt
        /// (Hatari <c>blitter.c</c> Blitter_Stop). Because our blit runs to
        /// completion synchronously inside the control-register write, both levels
        /// are emitted here so the falling edge is generated for the MFP.
        /// </summary>
        private void OnBlitterDone()
        {
            _mfp.gpio_input(3, true);    // busy: line HIGH
            _mfp.gpio_input(3, false);   // done: line LOW → falling-edge interrupt
        }

        // ── RTC ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Install the RP5C15 RTC on a model that ships one. A no-op when the model
        /// has no RTC (<see cref="_rtc"/> is <see langword="null"/>).
        /// </summary>
        /// <remarks>
        /// The RTC window <c>$FFFC21-$FFFC3F</c> is already acknowledged by the
        /// address decoder (a plain ST reads it as open-bus <c>$FF</c> = "no RTC"),
        /// so unlike the blitter no decoder flag is needed — the Mega ST simply maps
        /// the chip into the physical space's slow-path mapper so the reads land on
        /// it. The clock is host-driven (read-only); TOS/EmuTOS read its BCD digits
        /// at boot to seed the GEMDOS date and time.
        /// </remarks>
        private void WireRtc()
        {
            if (_rtc == null) return;

            _bus.GetSpaceMapper((int)AtariSTSpace.Physical).InstallDevice(_rtc, "RP5C15-RTC");
        }

        // ── TOS ROM ─────────────────────────────────────────────────────────

        /// <summary>
        /// Install a TOS ROM image. Auto-detects TOS 1.x (192 KB) vs TOS 2.x
        /// (256 KB) by file size and installs at the correct base address
        /// ($FC0000 or $E00000 respectively).
        /// </summary>
        /// <param name="romBytes">ROM image bytes.</param>
        /// <returns>True when the install succeeded; false when the ROM size doesn't match a known TOS variant.</returns>
        public bool LoadTosRom(byte[] romBytes)
        {
            if (romBytes == null) throw new ArgumentNullException(nameof(romBytes));
            uint baseAddr;
            switch (romBytes.Length)
            {
                case 192 * 1024:
                    baseAddr = 0xFC0000;
                    Logger.Log($"[AtariST] TOS 1.x ROM detected (192 KB) — installing at $FC0000", Logger.LogLevel.Machine);
                    break;
                case 256 * 1024:
                    baseAddr = 0xE00000;
                    Logger.Log($"[AtariST] TOS 2.x ROM detected (256 KB) — installing at $E00000", Logger.LogLevel.Machine);
                    break;
                default:
                    Logger.Log($"[AtariST] WARNING: TOS ROM size {romBytes.Length} bytes is not 192 KB or 256 KB — refusing to install.", Logger.LogLevel.Warning);
                    return false;
            }

            uint endAddr = baseAddr + (uint)romBytes.Length - 1;

            // Hot-swap support: if a ROM was already installed (a previous
            // LoadTosRom — e.g. the catalogue ctor installed EmuTOS and the user
            // then asked for `--rom=tos`), REMOVE the old fast-memory range first.
            // The bus's fast-range scan returns the FIRST match, so appending a
            // second range at the same base would leave the old ROM shadowing the
            // new one. Remove both the previous base and the new base to cover a
            // TOS-1.x ($FC0000) ↔ TOS-2.x ($E00000) family change.
            if (_romBaseAddr != 0)
            {
                _bus.RemoveSpaceFastMemory((int)AtariSTSpace.Physical, _romBaseAddr);
            }
            _bus.RemoveSpaceFastMemory((int)AtariSTSpace.Physical, baseAddr);

            // Install the ROM as fast ROM in the single physical space (space 0).
            // The CPU reaches it via the translator → ReadPhysical, so the ROM
            // must live in the space, not in the flat-bus overlay table.
            _bus.InstallSpaceFastMemory((int)AtariSTSpace.Physical, baseAddr, endAddr,
                romBytes, isReadOnly: true, name: "TOS-ROM");
            _romBaseAddr = baseAddr;

            // Tell the address decoder where the ROM lives. The decoder then
            // acknowledges the ROM window AND redirects the reset-vector fetch
            // ($0-$7) to the ROM header — the 68000 reads its initial SSP from $0
            // and PC from $4 at reset, and on real hardware the GLUE maps ROM low
            // for that initial fetch (the ROM header at offset 0 IS the SSP/PC
            // pair). Doing the redirect in the decoder avoids a fast-range
            // ordering hack and works whether the ROM is installed at construction
            // or later.
            _translator.SetRom(baseAddr, (uint)romBytes.Length);

            return true;
        }

        /// <summary>
        /// Convenience helper: read a TOS ROM file from disk and install it.
        /// </summary>
        /// <param name="path">Absolute or relative path to a TOS ROM image.</param>
        /// <returns>True when loaded + installed; false when the file is missing or the size is unsupported.</returns>
        public bool LoadTosRomFromFile(string path)
        {
            if (!File.Exists(path))
            {
                Logger.Log($"[AtariST] TOS ROM not found: {path}", Logger.LogLevel.Warning);
                return false;
            }
            return LoadTosRom(File.ReadAllBytes(path));
        }

        // ── Cartridge ───────────────────────────────────────────────────────

        /// <summary>
        /// Insert a cartridge image into the <c>$FA0000-$FBFFFF</c> window. The
        /// image is served from the window base; the window reads <c>0xFF</c>
        /// past the image and when no cartridge is inserted.
        /// </summary>
        /// <param name="image">Cartridge ROM bytes (up to 128 KB).</param>
        public void InsertCartridge(byte[] image) => _cartridge.InsertCartridge(image);

        /// <summary>
        /// Read a cartridge image from disk and insert it.
        /// </summary>
        /// <param name="path">Absolute or relative path to a cartridge image.</param>
        /// <returns>True when loaded + inserted; false when the file is missing.</returns>
        public bool InsertCartridgeFromFile(string path)
        {
            if (!File.Exists(path))
            {
                Logger.Log($"[AtariST] Cartridge not found: {path}", Logger.LogLevel.Warning);
                return false;
            }
            _cartridge.InsertCartridge(File.ReadAllBytes(path));
            return true;
        }

        /// <summary>Eject any inserted cartridge — the window reverts to all-<c>0xFF</c>.</summary>
        public void RemoveCartridge() => _cartridge.RemoveCartridge();

        // ── IInputMachine ──────────────────────────────────────────────────

        /// <inheritdoc/>
        public void KeyDown(HostKey key)
        {
            byte sc = MapHostKeyToAtariScancode(key);
            if (sc != 0) _ikbd.SendKeyDown(sc);
        }

        /// <inheritdoc/>
        public void KeyUp(HostKey key)
        {
            byte sc = MapHostKeyToAtariScancode(key);
            if (sc != 0) _ikbd.SendKeyUp(sc);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Translates a printable ASCII char into a HostKey + Shift modifier
        /// via <see cref="AsciiHostKeyMap"/> and cycles the IKBD scancode path.
        /// Receives both live SDL_TEXTINPUT and programmatic
        /// <c>kb.queue</c>/<c>kb.paste</c>.
        /// </remarks>
        public void TextInput(char c)
        {
            if (!AsciiHostKeyMap.TryMap(c, out HostKey hk, out bool needsShift)) return;
            byte sc = MapHostKeyToAtariScancode(hk);
            if (sc == 0) return;
            // Left-Shift Atari scancode is 0x2A.
            const byte LeftShift = 0x2A;
            if (needsShift) _ikbd.SendKeyDown(LeftShift);
            _ikbd.SendKeyDown(sc);
            _ikbd.SendKeyUp(sc);
            if (needsShift) _ikbd.SendKeyUp(LeftShift);
        }

        #region IPointerInputMachine — IKBD mouse

        /// <summary>
        /// Deliver host pointer movement + button state to the IKBD as a relative
        /// mouse packet. The IKBD (HD6301) emits the standard ST relative-position
        /// report — header <c>$F8 | (left?$02) | (right?$01)</c>, then signed dx,
        /// dy — onto the keyboard ACIA, which TOS/EmuTOS decode via the mouse
        /// vector. The packet button-bit encoding is verified against EmuTOS
        /// <c>bios/ikbd.c</c> (<c>MOUSE_REL_POS_REPORT=$F8</c>,
        /// <c>LEFT_BUTTON_DOWN=$02</c>, <c>RIGHT_BUTTON_DOWN=$01</c>).
        /// </summary>
        /// <param name="deltaX">Horizontal movement in host pixels (positive = right).</param>
        /// <param name="deltaY">Vertical movement in host pixels (positive = down, the host convention — the ST mouse uses the same down-positive convention by default).</param>
        /// <param name="button1">True while the primary (left) button is held.</param>
        /// <param name="button2">True while the secondary (right) button is held.</param>
        public void MovePointer(int deltaX, int deltaY, bool button1, bool button2)
        {
            // ACCUMULATE (don't emit per host event) — the IKBD coalesces and
            // reports at its scan rate, mirroring the Apple ADB mouse model. This
            // keeps the cursor responsive instead of flooding the keyboard ACIA.
            _ikbd.AccumulateMouse(deltaX, deltaY, button1, button2);
        }

        #endregion IPointerInputMachine — IKBD mouse

        // Subset of the legacy SDL→scancode map, ported to HostKey. Sufficient
        // for typing into TOS / GEM; expand as needed.
        private static byte MapHostKeyToAtariScancode(HostKey key)
        {
            return key switch
            {
                HostKey.Escape => 0x01,
                HostKey.D1 => 0x02,
                HostKey.D2 => 0x03,
                HostKey.D3 => 0x04,
                HostKey.D4 => 0x05,
                HostKey.D5 => 0x06,
                HostKey.D6 => 0x07,
                HostKey.D7 => 0x08,
                HostKey.D8 => 0x09,
                HostKey.D9 => 0x0A,
                HostKey.D0 => 0x0B,
                HostKey.OemMinus => 0x0C,
                HostKey.OemPlus => 0x0D,
                HostKey.Back => 0x0E,
                HostKey.Tab => 0x0F,
                HostKey.Q => 0x10,
                HostKey.W => 0x11,
                HostKey.E => 0x12,
                HostKey.R => 0x13,
                HostKey.T => 0x14,
                HostKey.Y => 0x15,
                HostKey.U => 0x16,
                HostKey.I => 0x17,
                HostKey.O => 0x18,
                HostKey.P => 0x19,
                HostKey.Oem4 => 0x1A,
                HostKey.Oem6 => 0x1B,            // [{ ]}
                HostKey.Return => 0x1C,
                HostKey.LeftCtrl => 0x1D,
                HostKey.A => 0x1E,
                HostKey.S => 0x1F,
                HostKey.D => 0x20,
                HostKey.F => 0x21,
                HostKey.G => 0x22,
                HostKey.H => 0x23,
                HostKey.J => 0x24,
                HostKey.K => 0x25,
                HostKey.L => 0x26,
                HostKey.Oem1 => 0x27,
                HostKey.Oem7 => 0x28,             // ;: '"
                HostKey.Oem3 => 0x29,
                HostKey.LeftShift => 0x2A,        // `~
                HostKey.Oem5 => 0x2B,                                    // \|
                HostKey.Z => 0x2C,
                HostKey.X => 0x2D,
                HostKey.C => 0x2E,
                HostKey.V => 0x2F,
                HostKey.B => 0x30,
                HostKey.N => 0x31,
                HostKey.M => 0x32,
                HostKey.OemComma => 0x33,
                HostKey.OemPeriod => 0x34,
                HostKey.Oem2 => 0x35,  // ,. /?
                HostKey.RightShift => 0x36,
                HostKey.Space => 0x39,
                HostKey.CapsLock => 0x3A,
                HostKey.F1 => 0x3B,
                HostKey.F2 => 0x3C,
                HostKey.F3 => 0x3D,
                HostKey.F4 => 0x3E,
                HostKey.F5 => 0x3F,
                HostKey.F6 => 0x40,
                HostKey.F7 => 0x41,
                HostKey.F8 => 0x42,
                HostKey.F9 => 0x43,
                HostKey.F10 => 0x44,
                HostKey.Home => 0x47,
                HostKey.Up => 0x48,
                HostKey.Left => 0x4B,
                HostKey.Right => 0x4D,
                HostKey.Down => 0x50,
                HostKey.Insert => 0x52,
                HostKey.Delete => 0x53,
                HostKey.LeftAlt => 0x38,
                _ => 0,
            };
        }

        // ── Lifecycle ───────────────────────────────────────────────────────

        /// <inheritdoc/>
        public override void Reset()
        {
            _mmu.Reset();
            _cartridge.Reset();
            _translator.Reset();
            _shifter.Reset();
            _mfp.Reset();
            _kbdAcia.Reset();
            _midiAcia.Reset();
            _psg.Reset();
            // After the PSG and the MFP: the ports are inputs again and GPIP0 reads busy.
            _printerPort.Reset();
            _fdc.Reset();
            _fdcB.Reset();
            _stx[0]?.Reset();
            _stx[1]?.Reset();
            _dma.Reset();
            // The ACSI controller holds live command state (the CDB shift-in position, the
            // data-phase byte counter and the pending sense data). Resetting the DMA and the CPU
            // without it would leave a half-shifted SCSI command believing it is mid-transfer.
            _acsi.Reset();
            _ikbd.Reset();
            _ikbd.PowerOn();
            _blitter?.Reset();
            _rtc?.Reset();
            // The MFP's reset forgot what is on its input pins. The interrupt lines are still there,
            // high while nobody asks, and the first request has to be a falling edge.
            UpdateAciaInterrupt();
            UpdateDiskInterrupt();
            _hblCounter = 0;
            _scanline = 0;
            _mfpIrq = false;
            _vblPending = false;
            _hblPending = false;

            // Monitor sense on MFP GPIP7 is no longer poked here: the MFP samples
            // it live on every GPDR read via the OnGpipRead hook installed in
            // WireInterrupts (which reads the _colorMonitor master-signal). The
            // hook subscription survives Reset, so TOS reads the correct sense
            // line during the next boot without any reset-time poke.
            // Re-zero the device scheduler's per-device tick counters so the
            // next Run() starts the Shifter's 50 Hz cadence from a clean slate.
            ResetDeviceScheduler();
            // MC68KCpu.Reset() reads the initial SSP/PC ($0/$4) through the active
            // address translator (MemoryAccess.FetchLong, supervisor program space FC=6),
            // so our decoder's $0-$7 → TOS ROM header redirect is honoured directly — the
            // machine no longer fixes up the reset vectors after the fact.
            _cpu.Reset();

            RunState = MachineRunState.Stopped;
        }

        /// <inheritdoc/>
        public override long Run(int maxInstructions)
        {
            if (maxInstructions <= 0)
            {
                RunState = MachineRunState.Stopped;
                return 0;
            }

            EnterRunning();
            long executed = 0;
            try
            {
                // Local copy so the inner loop doesn't reload the property per
                // iteration.
                DeviceScheduler? scheduler = DeviceScheduler;

                while (executed < maxInstructions && !StopRequested)
                {
                    int batch = Math.Min(1024, maxInstructions - (int)executed);
                    for (int i = 0; i < batch; i++)
                    {
                        // ExecuteOneSafe wraps ExecuteOne with try/catch for the
                        // translator's bus errors (TranslationFault.BusError →
                        // Cpu68KTrapException) so an unmapped/unassigned access
                        // produces a proper 68K bus-error exception frame
                        // (rollback + vector 2) — which TOS catches to size RAM
                        // and probe optional hardware — instead of escaping the
                        // Run loop.
                        int cycles = _cpu.ExecuteOneSafe();
                        executed++;

                        // The lines of the picture are counted in the same clocks: 512 of the 68000
                        // for a line, 313 lines for a PAL picture.
                        _hblCounter += cycles;
                        if (_hblCounter >= CyclesPerHBL)
                        {
                            _hblCounter -= CyclesPerHBL;
                            _scanline++;

                            // Display-enable (DE) → MFP Timer B event-count input
                            // (TBI). DE is asserted once per VISIBLE scanline
                            // (VDE_Start..VDE_End). TOS programs Timer B in
                            // event-count mode (TBCR=$08) and busy-polls TBDR at
                            // ROM+0x13EC, expecting it to count down one per
                            // visible line — without this the poll never
                            // terminates. One (assert, deassert) pulse generates
                            // exactly one AER-selected active edge = one count, so
                            // a 50 Hz PAL field yields ~200 counts. (Phase 4 makes
                            // the window follow the sync/resolution mode.)
                            if (_scanline >= VDE_Start && _scanline < VDE_End)
                            {
                                _mfp.TimerInputB(true);
                                _mfp.TimerInputB(false);
                            }

                            // HBL — auto-vector level 2. Latched as a pending
                            // source (the priority encoder picks the highest); it
                            // is masked while the CPU runs at IPL >= 2.
                            _hblPending = true;

                            if (_scanline >= ScanlinesPerFrame)
                            {
                                _scanline = 0;
                                // VBL — auto-vector level 4.
                                _vblPending = true;
                            }

                            // Re-encode the highest pending level for the CPU. A
                            // pending MFP level 6 (e.g. the Timer C 200 Hz tick or
                            // the IKBD-response ACIA IRQ) is NOT clobbered by the
                            // HBL/VBL we just latched.
                            RecomputeInterruptLevel();
                        }

                        // The chips' rates are set against the 68000's 8 MHz clock, so they move by
                        // the clocks this instruction took.
                        scheduler?.ProcessTicks(cycles);
                    }
                }
            }
            finally
            {
                if (RunState == MachineRunState.Running)
                {
                    EnterStopped();
                }
            }
            return executed;
        }
    }

    /// <summary>
    /// The monitor connected to the ST — the one boot-time video knob,
    /// sensed by TOS on MFP GPIP7. See <see cref="AtariSTMachine.Monitor"/>
    /// for how each type maps to the Shifter's boot resolution.
    /// </summary>
    /// <remarks>
    /// This is the ST-specific monitor set. A TT030 / Falcon030 port adds its
    /// own monitor types (VGA, TV) to its own enum; the
    /// <see cref="AtariSTMachine.ConfigureFromArgs"/> parser names them straight
    /// off the enum, so extending the family does not touch the parser.
    /// </remarks>
    public enum AtariSTMonitor
    {
        /// <summary>
        /// Colour monitor (e.g. Atari SC1224 RGB / a TV via the monitor port).
        /// Boots 320×200×16 Low; GEM can switch to 640×200×4 Medium at runtime.
        /// </summary>
        Color,

        /// <summary>
        /// High-resolution monochrome monitor (Atari SM124). Boots, and is
        /// locked to, 640×400×2 High.
        /// </summary>
        Monochrome,
    }

    /// <summary>
    /// The OS ROM family booted by the Atari ST — selected with the
    /// <c>--rom=&lt;family&gt;</c> switch (see
    /// <see cref="AtariSTMachine.ConfigureFromArgs"/>).
    /// </summary>
    /// <remarks>
    /// Both families install at the same TOS-2.x base (<c>$E00000</c>, 256 KB) or
    /// TOS-1.x base (<c>$FC0000</c>, 192 KB), auto-detected by image size in
    /// <see cref="AtariSTMachine.LoadTosRom"/>. The difference is licensing and
    /// origin, not the install mechanism.
    /// </remarks>
    public enum AtariSTRom
    {
        /// <summary>
        /// EmuTOS — the free, open-source, GPL-licensed TOS-compatible OS. The
        /// default because it is legally redistributable, so this repo can bundle
        /// it as a ready-to-boot ROM. Resolved from <c>emutos.img</c> /
        /// <c>etos256us.img</c> / <c>etos256uk.img</c> in the ROMs folder.
        /// </summary>
        EmuTos,

        /// <summary>
        /// Original Atari TOS — copyrighted and NOT bundled; the user must supply
        /// the image. Resolved from <c>tos.img</c> / <c>tos206.img</c> in the ROMs
        /// folder.
        /// </summary>
        Tos,
    }
}
