//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Common;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Cpu;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Printing;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;
using RetroCore.Devices.SCSI;
using RetroCore.Machines.Base.Console;
using RetroCore.Adapters.Console.Zilog;
using RetroCore.Chips.Intersil;
using RetroCore.Chips.Sun;
using RetroCore.Chips.Sun.Ethernet;
using RetroCore.Chips.Sun.SCSI;
using RetroCore.Chips.Zilog.SCC.Z8530;
using RetroCore.CPU.MC68K;
using RetroCore.Chips.Amd;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Scheduler;
using RetroCore.Machines.Sun3.Devices;
using RetroCore.Machines.Sun3.Mmu;
using RetroCore.SystemBus;
using RetroCore.SystemBus.Memory;

namespace RetroCore.Machines.Sun3
{
    /// <summary>
    /// Sun-3 family workstation emulator. A single
    /// <see cref="MachineAttribute"/> class covers all seven Sun-3 within-family
    /// variants (3/50, 3/60, 3/75, 3/110, 3/140, 3/160, 3/260) via a
    /// constructor <c>configId</c>. Per the enum-variant pattern documented in
    /// <c>src/docs/architecture/sun3-machine-port-briefing.md</c>.
    /// </summary>
    /// <remarks>
    /// <para>The CPU runs with <see cref="Sun3BootTranslator"/> permanently
    /// installed on <c>cpu.State.Translator</c>. That translator wraps
    /// <see cref="Sun3MMU"/> + <see cref="Sun3EnableRegister"/> and implements
    /// the architectural FC=3 / boot-mode FC=6 dispatch documented in
    /// <c>Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs</c> lines 2101-2135
    /// and 2354-2358. Concretely:</para>
    /// <list type="bullet">
    ///   <item><description>FC=3 accesses route to a dedicated control-space
    ///   bucket (<see cref="Sun3BootTranslator.ControlSpace"/>) where the five
    ///   chip wrappers (IDPROM, PGMAP, SEGMAP, CONTEXT, ENABLE) are installed.
    ///   No overlap with RAM, so the PROM can program the MMU during boot
    ///   without RAM swallowing the writes.</description></item>
    ///   <item><description>FC=6 supervisor instruction fetches with NOTBOOT=0
    ///   redirect to PROM_BASE OR (VA AND PROM_MASK) in OBMEM. The PROM
    ///   stays reachable at every supervisor PC until POST flips NOTBOOT.</description></item>
    ///   <item><description>All other accesses walk the Sun-3 MMU normally and
    ///   land in the bus space the PTE selects (OBMEM, OBIO, VME_D16,
    ///   VME_D32).</description></item>
    /// </list>
    ///
    /// <para>The translator never toggles between null and the MMU --
    /// <see cref="Sun3EnableRegister.OnNotBootChanged"/> still fires (for
    /// host-level diagnostics) but the dispatch behaviour change happens
    /// inside <see cref="Sun3BootTranslator.Translate"/> by consulting the
    /// live NOTBOOT bit. This is "Option (a)" from the briefing: matches the
    /// legacy <c>MachineSun3Memory.ReadMemory</c> dispatch shape exactly.</para>
    ///
    /// <para>Legacy preservation notes: every comment and constant lifted
    /// from <c>Emulated.Machines/Sun/Sun3/MachineSun3.cs</c> +
    /// <c>MachineSun3Memory.cs</c> is preserved verbatim where applicable.
    /// The legacy bug around the v3.0.1 PROM stalling at 0xFFFFE0BA when the
    /// SCSI bus has no drive (see <c>MachineSun3Memory.cs</c> line ~397) is
    /// noted in the legacy preservation block at the end of this file for
    /// the future SCSI-wiring commit.</para>
    /// </remarks>
    [Machine(
        // The Sun abort key, shown in a host's window title (text kept beside the key mapping).
        KeyHints = new[] { RetroCore.Chips.Sun.SunKeyboardMapper.AbortKeyHint },
        // F11 is the Sun L1 (Stop) key: a host window gives it to the machine and keeps it off full screen.
        ClaimedHostKeys = new[] { RetroCore.Abstractions.Input.HostKey.F11 },
        CpuClockHz = 16_670_000,
        FolderName = "Sun3",
        WindowTitle = "Sun-3 Workstation Emulator",
        Description = "Sun-3 family (MC68020, Sun custom MMU). Seven within-family variants: 50, 60, 75, 110, 140, 160, 260.",
        Id = "sun3",
        DisplayName = "Sun-3",
        Family = "MC68K",
        Vendor = "Sun Microsystems",
        ScreenWidth = 1152,
        ScreenHeight = 900,
        XFactor = 1,
        YFactor = 1,
        Tags = new[] { "sun", "sun-3", "mc68020", "workstation" },
        // Mouse Systems 5-byte serial mouse on zs1 channel B (see _mouse).
        Mouse = MouseType.SunMouseSystems)]
    [MediaDirectory(MachineMediaType.HardDisks, "HardDisks", "Sun-3 SCSI disk images")]
    [MediaDirectory(MachineMediaType.Tapes, "Tapes", "Sun-3 SCSI QIC tape images (.tap, CPTP)")]
    [MediaDirectory(MachineMediaType.OpticalDisks, "CD", "Sun-3 SCSI CD-ROM images (.iso)")]
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "Sun-3 PROM images")]
    // The boot PROM is REQUIRED and there are no bytes of it in the code: it is the file
    // sun3_60_v3.0.1.bin in the ROMs folder (or one picked in the ROM Manager). With no good file
    // the PROM is empty (all zero bytes), the slot is reported missing in the ROM report, and the
    // host tells the user which file to put where.
    [MachineRom(PromSlot, Required = true,
        Description = "Sun-3/60 boot PROM, version 3.0.1 (sun3_60_v3.0.1.bin, 64 KB).",
        Files = new[] { Sun3_60PromFilename },
        Sizes = new[] { 65536 },
        Md5 = new[] { "28597f8a7f59b44395a398e152203505" })]
    // User-configurable runtime option, surfaced by the generic config window +
    // machine.info. Mirrors the --display= switch in ConfigureFromArgs, which patches
    // the EEPROM eed_console byte and resets so the PROM re-reads it. Empty default =
    // keep whatever the EEPROM already holds. (--keyboard= is a swallowed no-op now,
    // so it is intentionally not declared.)
    //
    // The display value also chooses WHICH framebuffer card sits on the bus, the
    // way the legacy MachineSun3 constructor / SetCpuConfigValue("display") did
    // (Emulated.Machines/Sun/Sun3/MachineSun3.cs, display switch): bw/bwtwo = bwtwo
    // only; color/cgtwo/cgfour = CG4 on the P4 bus instead of the bwtwo; cgsix/gx =
    // CG6 on the P4 bus; none/serial = no framebuffer. The legacy "both" (bwtwo
    // plus a cgtwo) is not offered: the cgtwo is a VME card and the 3/60 has no
    // VME bus (SunOS sun3/mem.c). See DOCS/TODO-TWO-SCREENS.md.
    [MachineOption(Name = "display", Default = "",
        Values = "bw|bwtwo|color|cgtwo|cgfour|cgsix|gx|serial-a|ttya|serial|none",
        ValueDescriptions =
            "bw=Black-and-white screen, 1152x900. The Sun-3/60's built-in display (Sun calls it bwtwo)." +
            "|bwtwo=Same as bw: the black-and-white built-in screen." +
            "|color=Colour screen, 256 colours at a time (Sun's CG4 colour card, also called cgfour). Replaces the black-and-white screen. SunView runs in colour." +
            "|cgtwo=Same as color. The real cgtwo was a card for bigger Sun-3 models; the 3/60 cannot take it, so this gives the CG4 colour card." +
            "|cgfour=Same as color: the CG4 colour card, 256 colours at a time." +
            "|cgsix=Faster colour card with drawing hardware (Sun's GX, also called CG6). The boot PROM's screen works; SunOS on it is untried, and the card's copy (blit) hardware is not built yet." +
            "|gx=Same as cgsix: the GX colour card." +
            "|serial-a=No screen. The machine's text console runs on serial port A instead." +
            "|ttya=Same as serial-a: no screen, text console on serial port A." +
            "|serial=Same as serial-a: no screen, text console on serial port A." +
            "|none=Same as serial-a: no screen, text console on serial port A.",
        Description = "Framebuffer card and console device: bw/bwtwo = monochrome bwtwo; color/cgtwo/cgfour = CG4 8-bit colour card in the P4 slot instead of the bwtwo; cgsix/gx = CG6 colour card in the P4 slot; serial-a/ttya/serial/none = no framebuffer, console on ttya. Empty keeps the bwtwo and the current EEPROM setting. The machine is reset when it changes.")]
    // Host Ethernet wiring for the OBIO "le" LANCE, surfaced by the generic config window +
    // machine.info, so the same option string works from the SDL2 CLI (--args "net=pcap")
    // and the Avalonia config UI. 'none' = no host networking (frames dropped). 'pcap'
    // bridges a real host adapter via the host-registered PcapEthernetBackend factory
    // (the machine carries no pcap dependency).
    [MachineOption(Tab = MachineOptionTab.Ports, Name = RetroCore.Machines.Base.Network.HostNetworkOptions.Net, Default = "none",
        Values = RetroCore.Machines.Base.Network.HostNetworkOptions.NetValues,
        RequiresReset = false,
        Description = "Host networking for the 'le' Ethernet: none = no wire (transmits dropped); pcap = bridge a real host adapter (needs a pcap driver; pick the adapter with net-device)."
            + RetroCore.Machines.Base.Network.HostNetworkOptions.PcapHelp)]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = RetroCore.Machines.Base.Network.HostNetworkOptions.NetDevice, Default = "",
        RequiresReset = false,
        DynamicValues = "ethernet-adapters",
        Description = "When net=pcap, the host adapter to bind to — pick from the live list the host provides (its real network adapters); empty binds the first available adapter.")]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = RetroCore.Machines.Base.Network.HostNetworkOptions.NetForward, Default = "",
        Repeatable = true, Kind = MachineOptionKind.PortForwards, RequiresReset = false,
        ValueCheck = typeof(RetroCore.Machines.Base.Network.PortForwardRuleCheck),
        Description = RetroCore.Machines.Base.Network.HostNetworkOptions.NetForwardHelp)]
    // Host-cursor visibility, the same option the Macintosh offers (name and parsing shared
    // through AbsolutePointerOptions). SunView draws its own pointer, driven by the relative
    // serial mouse, so the Windows arrow and the Sun arrow drift apart; turning this off hides
    // the Windows one over the screen. On by default so nothing changes until the user asks.
    [MachineOption(Name = AbsolutePointerOptions.HostCursor, Kind = MachineOptionKind.Bool, Default = "true", RequiresReset = false,
        Description = "Keep the Windows mouse cursor visible over the Sun screen. Turn OFF when running SunView, which draws its own arrow: the host hides its cursor over the display, and the first click holds the mouse for the machine (Ctrl+Alt+End gives it back).")]
    // What serial port B (ttyb) is connected to: a terminal tab or a serial printer. Sun-3
    // Architecture Manual Rev 2.0 (May 1985), section 5.10 "Serial Port" (p.29): the serial ports
    // are a Zilog 8530 SCC, channel A to UART A and channel B to UART B, clocked at 4.9152 MHz.
    [MachineOption(Tab = MachineOptionTab.Ports, Name = "ttyb", Default = SerialConnectionSetting.Terminal, RequiresReset = false,
        Values = SerialConnectionSetting.TerminalPrinterSharedOrModemValues, ValueLabels = SerialConnectionSetting.TerminalPrinterSharedOrModemLabels, ValueParameters = SerialConnectionSetting.TerminalPrinterSharedOrModemParameters,
        ValueDescriptions = SerialConnectionSetting.TerminalPrinterSharedOrModemDescriptions,
        Description = Z8530PrinterPorts.TtybModemOptionDescription)]
    // The modems' phone book (Nuget/TODO.md item 18): a dialled number listed here calls the host
    // and TCP port given for it; the same setting as on the PC family, read by the shared modem.
    [MachineOption(Tab = MachineOptionTab.Ports, Name = ModemPhoneBookOptions.Name, Default = "",
        Repeatable = true, Kind = MachineOptionKind.PhoneBook, RequiresReset = false,
        ValueCheck = typeof(ModemPhoneBookEntryCheck),
        Description = ModemPhoneBookOptions.Help)]
    public sealed class Sun3Machine : MachineBase, IGraphicsMachine, IConsoleHost, IConfigurableMachine, IInputMachine, IPointerInputMachine, IHostCursorMachine,
        IPrinterMachine, IPrinterPortMachine, IScreenOptionalMachine, IDisposable
    {
        /// <summary>Backing field for <see cref="ShowHostCursor"/>; set by the <c>host-cursor</c> option.</summary>
        private bool _showHostCursor = true;

        /// <summary>
        /// Whether a keyboard is plugged in. Without one, nothing answers the PROM's keyboard probe on
        /// zs1 channel A, the PROM reports no keyboard and takes its console from ttya, as a real Sun-3
        /// with no keyboard does (see <see cref="RemoveScreenAndKeyboard"/>).
        /// </summary>
        private bool _keyboardConnected = true;

        /// <inheritdoc/>
        /// <remarks>
        /// True by default. The PROM monitor and a text console draw no pointer at all, and that
        /// is where a Sun-3 starts; only SunView draws one, so the user turns this off for it.
        /// </remarks>
        public bool ShowHostCursor => _showHostCursor;

        // ── Memory-space discriminators (match Sun3MemorySpace values from Chips.Sun) ──
        // The Sun3MMU enum at Chips.Sun/Sun3MMU.cs:130-139 already declares:
        //   OBMEM   = 0  (on-board memory; PROM also lives here per legacy MachineSun3Memory)
        //   OBIO    = 1
        //   VME_D16 = 2
        //   VME_D32 = 3
        // The translator adds a fifth bucket:
        //   ControlSpace = 4 (Sun3BootTranslator.ControlSpace) -- FC=3 chip wrappers

        /// <summary>OBMEM = 0 (on-board memory; RAM + PROM).</summary>
        public const int SpaceObmem = (int)Sun3MemorySpace.OBMEM;
        /// <summary>OBIO = 1 (on-board I/O).</summary>
        public const int SpaceObio = (int)Sun3MemorySpace.OBIO;
        /// <summary>VME_D16 = 2 (VMEbus 16-bit data).</summary>
        public const int SpaceVmeD16 = (int)Sun3MemorySpace.VME_D16;
        /// <summary>VME_D32 = 3 (VMEbus 32-bit data).</summary>
        public const int SpaceVmeD32 = (int)Sun3MemorySpace.VME_D32;
        /// <summary>ControlSpace = 4 (FC=3 chip wrappers -- IDPROM / PGMAP / SEGMAP / CONTEXT / ENABLE).</summary>
        public const int SpaceControl = Sun3BootTranslator.ControlSpace;

        // ── Sun-3 OBIO addresses (from sys/stand/mon/sun3/cpu.addrs.h) ──
        // The legacy emulator wires these in MachineSun3Memory.cs lines 222-234.
        // OBIO base addresses for serial / clock / EEPROM / interrupt regs:
        private const uint Sun3_OBIO_ZS1 = 0x00000000;       // Keyboard/mouse SCC (zs1)
        private const uint Sun3_OBIO_ZS0 = 0x00020000;       // Console SCC (zs0)
        private const uint Sun3_OBIO_EEPROM = 0x00040000;    // EEPROM/NVRAM (2 KB)
        private const uint Sun3_OBIO_RTC = 0x00060000;       // Intersil ICM7170 TOD clock
        private const uint Sun3_OBIO_MEMERR = 0x00080000;    // Memory error register
        private const uint Sun3_OBIO_INTREG = 0x000A0000;    // Interrupt register
        private const uint Sun3_OBIO_LANCE = 0x00120000;     // AMD Am7990 Ethernet
        private const uint Sun3_OBIO_SI = 0x00140000;        // NCR5380 SI SCSI host

        // ── Framebuffer base addresses (from MachineSun3Memory.cs) ──
        // bwtwo on Sun-3/60: P4 bus at PA 0xFF000000 (Sun3MemorySpace.OBMEM-equivalent
        // via PTE PageType -- the PROM's MMU setup maps VA 0x0FE2E000 / 0x0FE20000
        // to this range). For the Sun-3 NuGet machine the framebuffer + register
        // window live directly in OBMEM at the legacy base addresses.
        //   VRAM           at 0xFF000000 (128 KB, FB_SIZE)
        //   P4 register    at 0xFF300000
        //   Monitor sense  at 0xFF1C0000
        // (Verified against Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs line 213+648-660.)
        private const uint Sun3_BwTwo_Base = 0xFF000000;     // bwtwo P4 bus base
        private const uint Sun3_BwTwo_P4Reg = 0xFF300000;    // P4 register offset 0x300000
        private const uint Sun3_BwTwo_MonSense = 0xFF1C0000; // monitor sense offset 0x1C0000

        // ── Colour framebuffer base addresses (legacy MachineSun3Memory.cs lines 213-219, 575-626) ──
        // CG4 Type B (Sun-3/60 P4 colour card). The card's base is the Bt458
        // RAMDAC, NOT the bwtwo base, so PA 0xFF000000 stays unmapped and the
        // PROM's bwtwo probe bus-errors (legacy comment: "This ensures 0xFF000000
        // is unmapped -> bus error -> bwtwo probe fails"). Legacy mapped the card
        // as ONE contiguous 0x700000-byte region from the RAMDAC base.
        //   0xFF200000  Bt458 RAMDAC      (base + 0x000000)
        //   0xFF300000  P4 register       (base + 0x100000)
        //   0xFF400000  Overlay plane     (base + 0x200000)
        //   0xFF600000  Enable plane      (base + 0x400000)
        //   0xFF800000  Color planes      (base + 0x600000, ~1 MB)
        private const uint Sun3_Cg4b_Cmap = 0xFF200000;
        private const uint Sun3_Cg4b_Overlay = 0xFF400000;
        private const uint Sun3_Cg4b_Enable = 0xFF600000;
        private const uint Sun3_Cg4b_Color = 0xFF800000;
        private const uint Sun3_Cg4b_WindowSize = 0x700000;
        // CG6 (GX) on the P4 bus at the bwtwo base, one contiguous 0x900000-byte
        // region in legacy: CMAP at +0x200000, FHC at +0x300000, THC at +0x301000,
        // FBC at +0x700000, TEC at +0x701000, VRAM at +0x800000 (cg6reg.h).
        private const uint Sun3_Cg6_Base = 0xFF000000;
        private const uint Sun3_Cg6_WindowSize = 0x900000;

        private readonly Sun3MachineConfig _config;
        private readonly MC68KCpu _cpu;
        private readonly Sun3MMU _mmu;
        private readonly Sun3BootTranslator _translator;
        private readonly Sun3IdpromChip _idprom;
        private readonly Sun3PagemapRegister _pagemap;
        private readonly Sun3SegmapRegister _segmap;
        private readonly Sun3ContextRegister _context;
        private readonly Sun3EnableRegister _enable;
        private readonly Sun3DiagLedRegister _diagLed;
        private readonly Sun3BusErrorRegister _busErr;
        private readonly Sun3UdvmaRegister _udvma;
        private readonly Sun3UartBypassRegister _uartBypass;
        private readonly Sun3VacStubRegister _vacStub;

        // ── OBIO peripherals ──────────────────────────────────────────────
        private readonly Z8530SCC _sccKeyboard;

        /// <summary>
        /// The keys held on the Sun keyboard, and the codes sent for them down zs1 channel A.
        /// </summary>
        private readonly SunKeyboardKeys _keys;

        /// <summary>
        /// Mouse Systems serial mouse on zs1 channel B, the Sun-3 keyboard/mouse SCC's second
        /// channel (the keyboard is channel A). Legacy MachineSun3Memory wired the same chip
        /// there; the port had left it out, so SunView and X had no pointer.
        /// </summary>
        private readonly SunSerialMouse _mouse;
        private readonly Z8530SCC _sccConsole;
        private readonly byte[] _eepromData;

        /// <summary>The OBIO EEPROM device the PROM reads; holds its own copy of <see cref="_eepromData"/>.</summary>
        private RAM? _eepromDevice;
        private readonly Intersil7170 _rtc;
        private readonly Sun3MemoryErrorRegister _memErr;
        private readonly Sun3InterruptRegister _intReg;
        private readonly SunLance _lance;
        private readonly Sun3SIBoard _scsi;
        private readonly Sun3ObioPromMirror _obioPromMirror;

        // ── OBMEM framebuffer ────────────────────────────────────────────
        private readonly SunBwTwo _bwtwo;
        private Sun3BwTwoWindowAbsorb? _bwtwoWindowAbsorb;

        // ── Optional colour framebuffer cards (built the first time a display
        //    mode asks for them; legacy MachineSun3Memory built exactly one set
        //    per machine from the display mode) ──
        private SunCgFour? _cgFour;
        private Sun3BwTwoWindowAbsorb? _cgFourWindowAbsorb;

        // One bit per OBIO device slot (A<20..17>) that has a device installed.
        private int _obioOccupiedSlots;
        private SunCgSix? _cgSix;
        private Sun3BwTwoWindowAbsorb? _cgSixWindowAbsorb;

        /// <summary>The bwtwo's video interrupt line, last state seen.</summary>
        private bool _bwTwoVideoIrq;

        /// <summary>The CG4's P4 retrace interrupt line, last state seen.</summary>
        private bool _cgFourVideoIrq;

        /// <summary>The framebuffer set currently on the OBMEM bus.</summary>
        private Sun3DisplayMode _displayMode;

        /// <summary>
        /// The chip <see cref="Display"/> returns: the card the PROM uses as its console.
        /// </summary>
        private IDisplayChip _activeDisplay;

        // ── Console ports (IConsoleHost) ─────────────────────────────────
        // Sun-3 has two SCC chips: zs0 (console / mouse) and zs1 (keyboard /
        // mouse). The PROM falls back to ttya on zs0 when no keyboard is
        // detected -- that's the port the host's `console.show` should attach
        // to. These are the RAW chip bridges: TX-history retention for
        // late-attach replay is NOT wired here, MachineBase does it centrally
        // for every IConsoleHost machine (see MachineBase.ConsolePorts).
        private readonly Z8530ChannelConsole _ttya;
        private readonly Z8530ChannelConsole _ttyb;

        // The ttyb setting (terminal or serial printer) and the printer on it.
        private readonly Z8530PrinterPorts _serialPrinters;
        private readonly IMachineConsole[] _consoles;

        /// <summary>Strongly-typed handle on the bus (same instance as <see cref="MachineBase.Bus"/>) -- used by the DMA helpers which need the <c>ReadPhysical(uint, int)</c> / <c>WritePhysical(uint, int, byte)</c> space-aware overloads that ISystemBus doesn't expose.</summary>
        private readonly SystemBus.SystemBus _typedBus;

        /// <summary>Backing byte[] for main RAM -- shared between the flat-bus path (cpu.Reset reset-vector reads) and the OBMEM space-aware path (post-translator runtime).</summary>
        private readonly byte[] _ramData;

        /// <summary>Backing byte[] for the PROM image. Same backing array on the flat-bus surface (cpu.Reset vector pair) and the OBMEM space-aware surface (FC=6 boot-mode redirect lands here).</summary>
        private readonly byte[] _promData;

        /// <summary>Strongly-typed accessor for the MC68K CPU -- debugger / trace / tests use this rather than casting the base <c>Cpu</c>.</summary>
        public MC68KCpu M68K => _cpu;

        /// <summary>Strongly-typed accessor for the Sun-3 custom MMU. Permanently wrapped by <see cref="Translator"/> and reachable via <c>cpu.State.Translator</c>.</summary>
        public Sun3MMU MmuChip => _mmu;

        /// <summary>The boot-aware translator installed on the CPU. Forwards normal accesses to <see cref="MmuChip"/> and applies the FC=3 + boot-mode FC=6 dispatch rules.</summary>
        public Sun3BootTranslator Translator => _translator;

        /// <summary>Resolved variant configuration. Test code reads this to verify the machine wired the right RAM / PROM / clock.</summary>
        public Sun3MachineConfig Config => _config;

        /// <summary>FC=3 IDPROM chip wrapper -- 32-byte identity blob.</summary>
        public Sun3IdpromChip Idprom => _idprom;

        /// <summary>FC=3 PGMAP chip wrapper -- byte-addressed access to MMU page-table entries.</summary>
        public Sun3PagemapRegister PagemapRegister => _pagemap;

        /// <summary>FC=3 SEGMAP chip wrapper -- byte access to per-segment PMEG numbers.</summary>
        public Sun3SegmapRegister SegmapRegister => _segmap;

        /// <summary>FC=3 CONTEXT chip wrapper -- 3-bit context register.</summary>
        public Sun3ContextRegister ContextRegister => _context;

        /// <summary>FC=3 ENABLE chip wrapper -- Sun-3 system enable register; owns the NOTBOOT bit consulted by <see cref="Translator"/> on every supervisor instruction fetch.</summary>
        public Sun3EnableRegister EnableRegister => _enable;

        /// <summary>FC=3 DIAG_LED chip wrapper (register type 0x7) -- 8-bit POST progress indicator written by the PROM POST dispatcher.</summary>
        public Sun3DiagLedRegister DiagLed => _diagLed;

        /// <summary>FC=3 BUSERR chip wrapper (register type 0x6) -- 8-bit bus-error CSR; auto-clears on read AND on any write. Cold-boot value 0 selects the PROM POST PMEG-setup branch path.</summary>
        public Sun3BusErrorRegister BusError => _busErr;

        /// <summary>FC=3 UDVMA chip wrapper (register type 0x5) -- 8-bit user-DVMA enable byte. Round-trip read/write with no side-effects.</summary>
        public Sun3UdvmaRegister Udvma => _udvma;

        /// <summary>FC=3 UART Bypass chip wrapper (register type 0xF) -- forwards reads/writes to the console SCC (zs0) at OBIO_ZS0 OR (address AND 0xF). Used by the PROM for early-POST serial output before the MMU maps the SCC at VA 0x0FFFE000.</summary>
        public Sun3UartBypassRegister UartBypass => _uartBypass;

        /// <summary>FC=3 VAC/BlockCopy stub (register types 0x8 / 0x9 / 0xA / 0xB) -- reads return <c>0</c>, writes are dropped. Implements legacy <c>MachineSun3Memory.cs:2506-2510 / 2581-2585</c> "VAC not emulated" semantics so PROM cache-management accesses BTST against zero (taking the correct branch) rather than the default <c>0xFF</c>.</summary>
        public Sun3VacStubRegister VacStub => _vacStub;

        /// <summary>OBIO Z8530 SCC at <c>0x000000</c> -- keyboard (Channel A) + mouse (Channel B). IPL 6.</summary>
        public Z8530SCC SccKeyboard => _sccKeyboard;

        /// <summary>Mouse Systems serial mouse encoder on zs1 channel B.</summary>
        public SunSerialMouse Mouse => _mouse;

        /// <summary>OBIO Z8530 SCC at <c>0x020000</c> -- serial console (zs0). IPL 6.</summary>
        public Z8530SCC SccConsole => _sccConsole;

        /// <summary>OBIO Intersil ICM7170 TOD clock at <c>0x060000</c>. 100 Hz periodic interrupt drives the system clock NMI.</summary>
        public Intersil7170 Rtc => _rtc;

        /// <summary>OBIO Memory Error register at <c>0x080000</c> -- parity / bus-error CSR + fault VA.</summary>
        public Sun3MemoryErrorRegister MemoryError => _memErr;

        /// <summary>OBIO Interrupt register at <c>0x0A0000</c> -- gates soft + hard interrupt sources before they reach the 68020.</summary>
        public Sun3InterruptRegister InterruptRegister => _intReg;

        /// <summary>OBIO SunLance Ethernet at <c>0x120000</c>. IPL 3, "le" boot device.</summary>
        public SunLance Lance => _lance;

        /// <summary>OBIO Sun3SIBoard (NCR5380 SCSI) at <c>0x140000</c>. IPL 2, "sd" boot device.</summary>
        public Sun3SIBoard Scsi => _scsi;

        /// <summary>OBIO PROM alias at <c>0x100000</c>. Read-only mirror of the PROM image; PROM POST checksum reads route through this window.</summary>
        public Sun3ObioPromMirror ObioPromMirror => _obioPromMirror;

        /// <summary>OBMEM SunBwTwo monochrome framebuffer at <c>0xFF000000</c> (P4 variant). 1152x900 @ 66 Hz.</summary>
        public SunBwTwo Framebuffer => _bwtwo;

        /// <summary>
        /// The CG4 Type B colour card, or <c>null</c> until a colour display
        /// mode first selected it. On the bus only while
        /// <see cref="DisplayMode"/> is <see cref="Sun3DisplayMode.CgFour"/>.
        /// </summary>
        public SunCgFour? CgFour => _cgFour;

        /// <summary>
        /// The CG6 (GX) colour card, or <c>null</c> until <c>display=cgsix</c>
        /// first selected it. On the bus only while <see cref="DisplayMode"/>
        /// is <see cref="Sun3DisplayMode.CgSix"/>.
        /// </summary>
        public SunCgSix? CgSix => _cgSix;

        /// <summary>Which framebuffer card(s) are on the OBMEM bus right now.</summary>
        public Sun3DisplayMode DisplayMode => _displayMode;

        /// <inheritdoc />
        public bool HasScreen => _displayMode != Sun3DisplayMode.None;

        /// <summary>
        /// Gets whether a keyboard is plugged in (false after <see cref="RemoveScreenAndKeyboard"/>).
        /// </summary>
        public bool KeyboardConnected => _keyboardConnected;

        /// <summary>
        /// Releases what the machine holds outside the emulation: the TCP port and calls of a modem
        /// on a serial port. Called by the host when the machine is detached; the ports stay as
        /// they are, only the modems' telephone lines close.
        /// </summary>
        public void Dispose()
        {
            _serialPrinters.ClosePhoneLines();
        }

        /// <summary>
        /// <see cref="IGraphicsMachine"/> implementation -- the primary display
        /// chip the host UI (retrocore-cli / GraphicsMachineRunner / Avalonia)
        /// blits to the screen: the console card, which is the CG6 when installed,
        /// else the CG4, else the bwtwo. With no
        /// framebuffer (display=serial / none) it stays the disabled bwtwo so
        /// the host still has a surface.
        /// </summary>
        /// <remarks>
        /// The chip can change when <see cref="TryApplyDisplayMode"/> runs. A
        /// host that caches the display at attach time must read it again after
        /// <see cref="ConfigureFromArgs"/> (the Avalonia host does, through
        /// <c>EmulationEngine.RefreshMachineDisplays</c>).
        /// </remarks>
        public IDisplayChip Display => _activeDisplay;

        /// <summary>Raw chip-side view of <c>ttya</c> (SCC zs0 channel A) -- the primary serial console. Sun-3 PROM banner / memory-test output / monitor "ok>" prompt all land here. For the history-buffered port a host should attach to, use <see cref="MachineBase.PrimaryConsolePort"/>.</summary>
        public IMachineConsole Ttya => _ttya;

        /// <summary>Raw chip-side view of <c>ttyb</c> (SCC zs0 channel B) -- the secondary serial port (mouse on real Sun-3). For the history-buffered port, use <see cref="MachineBase.ConsolePorts"/>.</summary>
        public IMachineConsole Ttyb => _ttyb;

        /// <inheritdoc/>
        /// <remarks>
        /// The printer on ttyb while the <c>ttyb</c> setting is <c>printer</c>; otherwise none.
        /// </remarks>
        public System.Collections.Generic.IReadOnlyList<IPrinterDevice> Printers => _serialPrinters.Printers;

        /// <inheritdoc/>
        /// <remarks>
        /// The printer on ttyb, port id <c>ttyb</c>, while the <c>ttyb</c> setting is
        /// <c>printer</c>; otherwise none.
        /// </remarks>
        public System.Collections.Generic.IReadOnlyList<PortPrinter> PrinterPorts => _serialPrinters.PrinterPorts;

        /// <inheritdoc/>
        public event PrinterListChangedHandler PrintersChanged
        {
            add => _serialPrinters.PrintersChanged += value;
            remove => _serialPrinters.PrintersChanged -= value;
        }

        /// <inheritdoc/>
        IMachineConsole IConsoleHost.PrimaryConsole => _ttya;

        /// <inheritdoc/>
        System.Collections.Generic.IReadOnlyList<IMachineConsole> IConsoleHost.Consoles => _consoles;

        /// <summary>Name of the boot PROM's ROM slot.</summary>
        public const string PromSlot = "prom";

        /// <summary>
        /// Canonical Sun-3/60 v3.0.1 PROM filename -- the file the
        /// ROM lookup looks for, also when <see cref="FromRomDirectory"/>
        /// is called. The file is in the machine's ROMs folder; it is not in the package.
        /// </summary>
        public const string Sun3_60PromFilename = "sun3_60_v3.0.1.bin";

        /// <summary>
        /// Default ctor — builds a Sun-3/60 and auto-loads the PROM from
        /// <c>&lt;RetroCore home&gt;\Machines\Sun3\</c>. This is the path the
        /// retrocore-cli host takes via <c>Activator.CreateInstance</c>
        /// (the <c>MachineCatalogue</c> reflection-discovers machine
        /// classes and instantiates them through their parameterless ctor).
        /// Tests use the explicit
        /// <c>Sun3Machine(string, byte[])</c> overload with bytes they looked up themselves.
        /// </summary>
        /// <remarks>
        /// The PROM is looked up through the <see cref="PromSlot"/> ROM slot. With no good file
        /// the PROM is empty and the slot is reported missing in
        /// <see cref="MachineBase.RomReport"/>, so the host shows which file to put where instead
        /// of a running machine.
        /// </remarks>
        public Sun3Machine() : this(Sun3MachineConfig.ForVariant(Sun3MachineConfig.ParseConfigId("60")), ResolvePromReport(null)) { }

        /// <summary>
        /// Runs the ROM lookup for the machine and gives the report the constructor records.
        /// </summary>
        /// <remarks>
        /// One thing is done on top of the plain lookup: a PROM picked by an override that is not
        /// the slot's size is reported as a size mismatch, because the lookup takes an override as
        /// it is. A file found by name was already checked against the slot's size and MD5.
        /// </remarks>
        /// <param name="machineHome">
        /// The machine's folder (the one that holds the ROMs folder), or <see langword="null"/>
        /// for the folder in the data folder in use.
        /// </param>
        /// <returns>One result: the <see cref="PromSlot"/> slot.</returns>
        private static RomSlotResult[] ResolvePromReport(string? machineHome)
        {
            System.Collections.Generic.IReadOnlyList<RomSlotResult> resolved = RomManager.Resolve(typeof(Sun3Machine), null, machineHome);
            RomSlotResult[] report = new RomSlotResult[resolved.Count];
            for (int i = 0; i < resolved.Count; i++)
            {
                RomSlotResult result = resolved[i];
                MachineRomAttribute? declared = MachineRomAttribute.Find(typeof(Sun3Machine), result.Slot);
                if (result.IsSatisfied && declared != null && declared.Sizes.Length > 0
                    && Array.IndexOf(declared.Sizes, result.Data.Length) < 0)
                {
                    result = new RomSlotResult(result.Slot, RomSlotState.SizeMismatch, result.Required, result.Description,
                        result.ResolvedPath, Array.Empty<byte>(), result.Md5,
                        System.IO.Path.GetFileName(result.ResolvedPath) + " is " + result.Data.Length
                            + " bytes; the boot PROM is " + declared.Sizes[0] + " bytes");
                }
                report[i] = result;
            }
            return report;
        }

        /// <summary>
        /// Gives the ROM report of a machine whose PROM image was handed to the constructor: no
        /// entry when an image was given (nothing was looked up), and the PROM slot reported
        /// missing when the array is null or empty, so a machine with no PROM always says so.
        /// </summary>
        /// <param name="promImage">The image given to the constructor.</param>
        /// <returns>The report.</returns>
        private static RomSlotResult[] ReportForGivenImage(byte[] promImage)
        {
            if (promImage != null && promImage.Length > 0)
            {
                return Array.Empty<RomSlotResult>();
            }
            MachineRomAttribute? declared = MachineRomAttribute.Find(typeof(Sun3Machine), PromSlot);
            return new[]
            {
                new RomSlotResult(PromSlot, RomSlotState.Missing, true, declared != null ? declared.Description : string.Empty,
                    null, Array.Empty<byte>(), null, "No boot PROM image was given to the Sun-3 constructor."),
            };
        }

        /// <summary>
        /// Gives the PROM bytes of a report: the slot's bytes when it has a good file, else an
        /// empty array (the machine then has an empty PROM). There is deliberately NO built-in
        /// image to give in its place.
        /// </summary>
        /// <param name="report">The report from <see cref="ResolvePromReport"/>.</param>
        /// <returns>The bytes.</returns>
        private static byte[] PromBytesOf(RomSlotResult[] report)
        {
            for (int i = 0; i < report.Length; i++)
            {
                if (string.Equals(report[i].Slot, PromSlot, StringComparison.OrdinalIgnoreCase) && report[i].IsSatisfied)
                {
                    return report[i].Data;
                }
            }
            return Array.Empty<byte>();
        }

        /// <summary>
        /// Construct a Sun-3 machine for one of the seven within-family
        /// configIds, with the boot PROM image supplied explicitly by the
        /// caller. Throws <see cref="ArgumentException"/> on unknown or
        /// Sun-3x configIds. A null / empty <paramref name="promImage"/> gives a machine
        /// with an empty PROM (all zero bytes) whose ROM report says the PROM slot is missing
        /// (the machine has no embedded fallback bytes -- callers either pass
        /// a real PROM image or use the <see cref="FromRomDirectory"/> factory).
        /// </summary>
        /// <param name="configId">One of <c>50</c>, <c>60</c>, <c>75</c>, <c>110</c>, <c>140</c>, <c>160</c>, <c>260</c>.</param>
        /// <param name="promImage">PROM byte array to install at <see cref="Sun3MachineConfig.PromBase"/>. Length-clipped to <see cref="Sun3MachineConfig.PromSize"/>; any tail beyond the supplied bytes is padded with <c>0xFF</c> (real-silicon convention for short PROMs in a larger window).</param>
        public Sun3Machine(string configId, byte[] promImage)
            : this(Sun3MachineConfig.ForVariant(Sun3MachineConfig.ParseConfigId(configId)), promImage, ReportForGivenImage(promImage))
        {
        }

        /// <summary>
        /// Construct a Sun-3 machine for <paramref name="configId"/>, looking up
        /// the PROM image in <paramref name="romsRoot"/> through the ROM lookup
        /// (<see cref="RomManager"/>) and the <see cref="PromSlot"/> slot, so the
        /// file's size and MD5 are checked. The lookup walks every
        /// [MediaDirectory(Firmware, SUBDIR)]
        /// attribute on <see cref="Sun3Machine"/>, combining each subdir with
        /// <paramref name="romsRoot"/> to form a candidate directory.
        /// </summary>
        /// <param name="configId">One of the seven Sun-3 within-family configIds (see <see cref="Sun3Machine(string,byte[])"/>).</param>
        /// <param name="romsRoot">Filesystem root the host has populated with PROM files (typically <c>&lt;RetroCore home&gt;\Machines\Sun3</c>, or in unit tests a temporary folder).</param>
        /// <param name="loadedPromPath">Out: absolute path of the PROM file that was loaded. Empty when no good file was found -- which still produces a constructed machine, with an empty PROM (all zero bytes) and the slot reported missing in its ROM report.</param>
        /// <returns>Constructed <see cref="Sun3Machine"/> instance.</returns>
        public static Sun3Machine FromRomDirectory(string configId, string romsRoot, out string loadedPromPath)
        {
            Sun3MachineConfig cfg = Sun3MachineConfig.ForVariant(Sun3MachineConfig.ParseConfigId(configId));
            RomSlotResult[] report = ResolvePromReport(romsRoot);
            loadedPromPath = string.Empty;
            for (int i = 0; i < report.Length; i++)
            {
                if (report[i].IsSatisfied && report[i].ResolvedPath != null)
                {
                    loadedPromPath = report[i].ResolvedPath!;
                }
            }

            // No PROM found -- the PROM is empty and the report says so. The machine
            // still wires bus / CPU / MMU correctly so wiring tests pass; only
            // boot-from-PROM tests will fail to make forward progress.
            return new Sun3Machine(cfg, report);
        }

        // Builds from a ROM report: the PROM is the slot's bytes, and the report is recorded.
        private Sun3Machine(Sun3MachineConfig config, RomSlotResult[] romReport)
            : this(config, PromBytesOf(romReport), romReport)
        {
        }

        private Sun3Machine(Sun3MachineConfig config, byte[] promImage, RomSlotResult[] romReport)
            : this(config, BuildBundle(config, promImage), romReport)
        {
        }

        private Sun3Machine(Sun3MachineConfig config, Sun3BootBundle bundle, RomSlotResult[] romReport)
            : base(bundle.Bus, bundle.Cpu)
        {
            _config = config;
            // The per-slot result of the ROM lookup: the host reads it to tell the user which
            // file is missing or wrong, and shows that instead of a machine with no PROM.
            SetRomReport(romReport);
            _cpu = bundle.Cpu;
            _typedBus = bundle.Bus;
            _ramData = bundle.RamData;
            _promData = bundle.PromData;

            // ── MMU + FC=3 chip wrappers + boot-aware translator ──────────
            _mmu = new Sun3MMU();
            _idprom = Sun3IdpromChip.ForSun3(config.IdpromMachineType);
            _pagemap = new Sun3PagemapRegister(_mmu);
            _segmap = new Sun3SegmapRegister(_mmu);
            _context = new Sun3ContextRegister(_mmu);
            _enable = new Sun3EnableRegister();
            _diagLed = new Sun3DiagLedRegister();
            _busErr = new Sun3BusErrorRegister();
            _udvma = new Sun3UdvmaRegister();
            _vacStub = new Sun3VacStubRegister();

            // FC=3 chip wrappers live exclusively in the ControlSpace bucket
            // (space=4). The translator returns space=ControlSpace for FC=3,
            // so the upper-4-bit IsMappedAddress filters never overlap with
            // RAM or PROM in OBMEM. This is the canonical Option (a) layout
            // from the briefing: no flat-bus installs of FC=3 chips, no risk
            // of RAM fast-path silently swallowing PROM-issued MMU writes.
            InstallControlChipsOnControlSpace(bundle.Bus);

            // Per-space unmapped-access policies (verbatim port of legacy
            // Sun-3 dispatch). The legacy MachineSun3Memory.cs at lines
            // 2292-2310 (read) and 2426-2440 (write) latches a bus-error
            // cause byte into _busErrReg and raises a 68K bus error for
            // OBMEM and VME_D16/D32 spaces, and silently returns 0xFF on
            // unmapped OBIO ("bus float", line 2643). The FC=3 control
            // space and the OBIO space therefore stay on the default
            // ReturnDefault 0xFF policy and are not wired here.
            WireUnmappedAccessPolicies(bundle.Bus);

            // ── OBIO peripherals (space = Sun3MemorySpace.OBIO = 1) ───────
            //
            // Addresses lifted verbatim from
            // Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs lines 229-234.
            // The Sun-3 MMU translates VA 0x0FE0XXXX (OBIO_PageType = 1) into
            // OBIO physical at the per-chip offset; the chips are installed
            // here via their own StartAddress/EndAddress so the OBIO space
            // mapper dispatches to them when the MMU lands an access in
            // space=1 at the matching physical address.

            // Console SCC (zs0) at 0x020000. Sun layout: +0 ChB.Ctrl,
            // +2 ChB.Data, +4 ChA.Ctrl, +6 ChA.Data -- so A2 selects
            // channel (ChB at A2=0, ChA at A2=1) and A1 selects
            // data/control. Matches legacy MachineSun3Memory.cs:666
            // and the Sun-2 / Sun-4c / Sun-4m sibling ports. Verified
            // against PROM POST walking-bit test at PC=0x0FEFAC0A
            // which targets PA 0x0FFFE004 (A2=1,A1=0) = ChA Control.
            _sccConsole = new Z8530SCC("SCC Console", channelPin: 2, dataCommandPin: 1);
            _sccConsole.SetAddressRange(0x0002_0000, 0x0002_000F);

            // Keyboard/mouse SCC (zs1) at 0x000000.
            _sccKeyboard = new Z8530SCC("SCC Keyboard", channelPin: 2, dataCommandPin: 1);
            _sccKeyboard.SetAddressRange(0x0000_0000, 0x0000_000F);
            _keys = new SunKeyboardKeys(SendKeyboardByte);
            _mouse = new SunSerialMouse(_sccKeyboard, "SUNMOUSE");

            // ── IConsoleHost ports (ttya / ttyb) ─────────────────────────
            // Wrap zs0's two channels as IMachineConsole ports so the host
            // can attach `console.show` to the PROM's serial output. ttya
            // is the primary console (PROM banner / memory-test / monitor
            // prompt); ttyb is the secondary (mouse on real Sun-3).
            // MachineBase wraps these in a TX-history ring at InitializeActivity
            // so a `console.show` attached AFTER `machine.start sun3` still
            // replays the boot log instead of starting from a blank screen.
            _ttya = new Z8530ChannelConsole(_sccConsole, channelA: true, "ttya", ConsoleKind.Serial);
            // A printer on ttyb holds CTS only: the Sun-3/60 connects printers with the same null-modem
            // cable 530-1056 as terminals (Sun-3/60 Installation Manual 800-1987-05, page 15), which
            // crosses 4-5 and 6-20 and leaves pin 8 (DCD) unconnected (Appendix B, Figure B-1).
            _ttyb = new Z8530ChannelConsole(_sccConsole, channelA: false, "ttyb", ConsoleKind.Serial,
                printerHandshake: RetroCore.Adapters.Console.Zilog.Z8530PrinterHandshake.Cts);
            // The terminals SunOS expects on ttya and ttyb are 7 bits with even parity: getty computes
            // the parity itself and sends it in bit 7 (the login prompt 'italy login:' arrived as
            // 'itálù loçiî:' on an 8-bit console, 2026-12-10). The ports pass every
            // byte unchanged; the host's terminals use this to drop the bit on the way out and add it
            // on the way in, as a real 7E1 terminal does. console.format changes it.
            _ttya.LineFormat = ConsoleLineFormat.SevenEven;
            _ttyb.LineFormat = ConsoleLineFormat.SevenEven;
            _consoles = new IMachineConsole[] { _ttya, _ttyb };
            // A terminal on shared ttyb is seen on CTS only: Sun's null-modem cable 530-1056 crosses
            // 4-5 and 6-20 and leaves pin 8 (DCD) unconnected (Sun-3/60 Installation Manual
            // 800-1987-05, Appendix B, Figure B-1).
            // A modem on ttyb: its carrier reaches CTS only, the line this machine wires (Nuget/TODO.md
            // item 18); DCD stays with the machine. The SCC runs at 4.9152 MHz (Sun-3 Architecture
            // Manual Rev 2.0, section 5.10, p.29), its PCLK, which the baud-rate generator divides.
            _serialPrinters = new Z8530PrinterPorts(CharacterDevices, RetroCore.Adapters.Console.Zilog.Z8530PrinterHandshake.Cts,
                new RetroCore.Adapters.Console.Zilog.Z8530ModemCable(
                    RetroCore.Adapters.Console.Zilog.Z8530ModemSignal.CarrierDetect, RetroCore.Adapters.Console.Zilog.Z8530ModemSignal.None,
                    4_915_200.0, 0, () => (DeviceScheduler ?? throw new InvalidOperationException("The machine has no scheduler yet, so the modem has no time.")).CurrentTime.Nanoseconds) { Network = base.Ethernet },
                _ttyb);

            // FC=3 UART Bypass (register type 0xF) -- direct path to the
            // console SCC for early-POST output before the MMU maps the SCC
            // at VA 0x0FFFE000. Constructed AFTER the SCC because the bypass
            // wrapper forwards bus cycles to the SCC instance. Installed
            // into the ControlSpace mapper below alongside the other FC=3
            // chips. Verbatim port of legacy MachineSun3Memory.cs lines
            // 2512-2513 (read) and 2587-2591 (write).
            _uartBypass = new Sun3UartBypassRegister(_sccConsole);
            bundle.Bus.GetSpaceMapper(SpaceControl).InstallDevice(_uartBypass, _uartBypass.Name);

            // EEPROM/NVRAM -- 2 KB at 0x040000. Backed by a plain byte[]
            // in OBIO; the PROM probes EE_PATTERN at offset 0xB8 == 0xAA55
            // to recognise the EEPROM and reads eed_memsize / eed_console /
            // eed_bootdev to drive the POST memory test, console-routing
            // decision and default-boot. Seed the canonical Sun-3 EEPROM
            // layout (verbatim port of MachineSun3Memory.InitializeEeprom).
            // Without this seed, the v3.0.1 PROM POST prints
            // "Warning: EEPROM not initialized", reports
            // "Testing 0 Megabytes", and spins on EEPROM checksum
            // validation before ever reaching print_banner.
            _eepromData = new byte[0x800];
            InitializeEeprom(_eepromData, config.RamSizeBytes, SelectConsoleDevice(config));

            // Intersil ICM7170 RTC at 0x060000. The legacy uses size=0x12
            // (18 registers) with no address shift. The chip is scheduled at
            // the CPU clock rate below (one Tick per CPU clock), so one
            // hundredth of a second is CpuClockHz / 100 ticks.
            //
            // This was the constant 166_700, which is right only for the
            // 16.67 MHz variants: the 25 MHz Sun-3/160 and 3/260 got a 150 Hz
            // clock, so their kernel time (and its keyboard repeat timer)
            // ran 1.5 times fast. The Sun-2 had the same kind of fault in its
            // AM9513 timer, where it made one press of Enter arrive six times.
            // One Tick() per hundredth of a second: the chip is registered at 100 Hz below.
            _rtc = new Intersil7170(0x0006_0000, 0x12, clocksPerHsec: 1);

            _memErr = new Sun3MemoryErrorRegister();
            _intReg = new Sun3InterruptRegister();

            // SunLance Ethernet at 0x120000 -- 4 bytes (RDP + RAP, IPL 3).
            _lance = new SunLance(0x0012_0000, 4, "Sun3 LANCE");

            // Sun3 SI board (NCR5380) at 0x140000 -- 0x22-byte register
            // window (decoded as 0x40-byte power-of-two on real silicon).
            _scsi = new Sun3SIBoard(0x0014_0000, 0x40, "Sun3 SI SCSI",
                Sun3SIBoard.SIBoardType.Onboard);
            DebugBuses.Register("SCSI", BusKind.Scsi, _scsi.Bus);   // discoverable by the bus-debug UI / tests

            // Register the SI board as a block-device controller. AddController
            // wires the board's IStorageCallbackReceiver to MachineStorageManager
            // (the single backing store) and distributes the callbacks to every
            // SCSI target the board creates — keyed by (ControllerId, unit).
            AddController(_scsi.ControllerId, _scsi);
            RegisterScsiStorageSlot();

            // OBIO PROM alias at PA 0x100000 -- read-only mirror of the
            // PROM image. Used by PROM POST checksum verification and any
            // PROM software that re-reads its own bytes through the OBIO
            // alias rather than directly via OBMEM. Verbatim port of legacy
            // MachineSun3Memory.ReadObioRegister lines 2630-2641.
            _obioPromMirror = new Sun3ObioPromMirror(_promData, config.PromSize, _mmu);

            InstallObioChips(bundle.Bus);

            // ── OBMEM framebuffer (SunBwTwo P4 at 0xFF000000) ─────────────
            //
            // Sun-3/60 uses the P4 bwtwo: 128 KB VRAM at 0xFF000000, P4
            // register at +0x300000, monitor sense at +0x1C0000. Path C
            // composes the chip's three IMemoryDevice windows into the
            // OBMEM space mapper. Per MachineSun3Memory.cs lines 213+
            // 648-660.
            _bwtwo = new SunBwTwo(SunBwTwo.BwTwoType.P4, SunBwTwo.P4_ID_BWTWO, "BWTWO");
            _bwtwo.SetVramBaseAddress(Sun3_BwTwo_Base);
            _bwtwo.SetRegisterBaseAddress(Sun3_BwTwo_P4Reg);
            _bwtwo.SetMonitorSenseBaseAddress(Sun3_BwTwo_MonSense);
            InstallFramebufferOnObmem(bundle.Bus);
            _displayMode = Sun3DisplayMode.BwTwo;
            _activeDisplay = _bwtwo;

            // ── VIDEO bit propagation (C1.4) ─────────────────────────────
            //
            // Subscribe the bwtwo's video-enable hook to the Enable
            // register's VIDEO transition event. Verbatim port of legacy
            // Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs:2540-2544
            // where any write to Enable that toggles bits forwards the new
            // VIDEO state to the display adapter. The PROM writes Enable=
            // 0xA8 (NOTBOOT|SDVMA|VIDEO) once display init completes; this
            // wire-up ensures the bwtwo's _videoEnabled (and the P4 register
            // VIDEO_ENABLE bit for P4 boards) tracks the system Enable bit.
            _enable.OnVideoEnabledChanged += _bwtwo.SetVideoEnabled;

            // ── C2h.1: DMA callback wiring (SCSI + LANCE) ─────────────────
            //
            // Verbatim port of legacy
            // Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs lines 712-722:
            //   _scsiBoard.DmaRead  = ScsiDmaRead;
            //   _scsiBoard.DmaWrite = ScsiDmaWrite;
            //   _lance.Chip.DmaIn   = LanceDmaRead;
            //   _lance.Chip.DmaOut  = LanceDmaWrite;
            //
            // The DMA callbacks translate the chip-supplied DVMA address
            // through the Sun-3 MMU (FC=5 SupervisorData with the SDVMA
            // overlay 0x0F000000) when System DVMA is enabled, falling back
            // to direct physical access when SDVMA is clear or the
            // translation faults. Matches legacy ScsiDmaRead/Write at lines
            // 734-800 and LanceDmaRead/Write at lines 808-857. Without
            // these the PROM's SCSI bus reset + LANCE init phases issue DMA
            // bus cycles that silently no-op, blocking autoboot / disk
            // access.
            _scsi.DmaRead = ScsiDmaRead;
            _scsi.DmaWrite = ScsiDmaWrite;
            _lance.Chip.DmaIn = LanceDmaRead;
            _lance.Chip.DmaOut = LanceDmaWrite;

            // ── Translator plug-in: always set (Option a) ─────────────────
            //
            // The translator wraps Sun3MMU + Sun3EnableRegister and applies
            // the architectural FC=3 / boot-mode FC=6 dispatch rules. It is
            // installed on the CPU here and NEVER toggled -- NOTBOOT changes
            // only the dispatch behaviour inside the translator (consults
            // _enable.NotBoot on every supervisor instruction fetch).
            _translator = new Sun3BootTranslator(_mmu, _enable, _busErr, _memErr, config.PromBase, config.PromSize);
            _cpu.State.PhysicalBus = bundle.Bus;
            _cpu.State.Translator = _translator;

            // ── Scheduler + IRQ aggregator wiring ─────────────────────────
            //
            // Stand up the DeviceScheduler at the variant's CPU clock and
            // register every time-driven chip. The Sun3InterruptRegister
            // (promoted to a real aggregator) subscribes to each chip's
            // OnInterrupt / OnInterruptChanged event and drives
            // MC68KCpu.PendingInterruptLevel via its OnIplChanged event.
            //
            // Tick rate selection follows the Mac canonical pattern:
            // chips that decrement an internal divider in Tick() (Intersil
            // 7170 -- clocksPerHsec; Z8530 SCC; SunLance; Sun3SIBoard;
            // SunBwTwo VSYNC counter) are registered at the CPU clock so
            // every Tick() lines up with the legacy "one Tick per CPU
            // instruction" cadence. The chips' internal dividers turn that
            // into the documented 100 Hz / 66 Hz / baud-clock output
            // events. See Mac MacClassicMachine.cs:381-388 for the same
            // shape, and retrocore-machine-integration §"Layer 7" for the
            // [Chip(0)] technical-debt note.
            WireSchedulerAndInterrupts(config);
        }

        /// <summary>
        /// Promote every time-driven chip into the <see cref="MachineBase.DeviceScheduler"/>
        /// and subscribe each interrupt source to <see cref="_intReg"/>. The
        /// aggregator's <see cref="Sun3InterruptRegister.OnIplChanged"/> event
        /// drives <see cref="MC68KCpu.PendingInterruptLevel"/>, which is the
        /// gate <c>MC68KCpu.ExecuteOne</c> consults before processing
        /// interrupts. Centralised in one method so the construction-order
        /// rules (scheduler first, then subscriptions, then CPU translator)
        /// stay reviewable in one place.
        /// </summary>
        private void WireSchedulerAndInterrupts(Sun3MachineConfig config)
        {
            // Construct the scheduler at the variant's CPU clock.
            EnableDeviceScheduler(config.CpuClockHz);

            // Every chip ticks at CPU clock rate -- the chip's own internal
            // divider (Intersil7170._hsecPeriod, Z8530SCC baud counter,
            // SunBwTwo VSYNC counter, etc.) decides when the chip's
            // observable event (interrupt, VSYNC, transmit) fires.
            //
            // Chip tick frequencies -- legacy MachineSun3Memory.Clock dispatch
            // at MachineSun3Memory.cs:1246-1264 explicitly chose:
            //   SCSI     -- every 2 CPU cycles (cpuHz/2): "DMA transfers require
            //               2 ticks per byte. Tick every 2 CPU cycles to keep DMA
            //               throughput within SunOS timeout limits."
            //   SCC,
            //   LANCE    -- every 64 CPU cycles (cpuHz/64): "Slow devices tick
            //               every 64 cycles -- display, SCC, LANCE don't need
            //               per-cycle resolution. This reduces Clock() overhead
            //               by ~16x, critical for POST performance."
            //   RTC      -- ticked every cycle (legacy: separate _clockTicksFor100Hz
            //               counter advanced per Clock() invocation). Now scheduled at
            //               100 Hz instead, one Tick() per hundredth (see below).
            //
            // Earlier port wired every chip at full cpuHz, making SCSI tick 2x
            // legacy rate and SCC/LANCE 64x legacy rate. That 64x SCC over-tick
            // changes baud/IRQ timing the kernel relies on; the 2x SCSI over-
            // tick races the kernel's DELAY()-calibrated poll loops and
            // corrupts disk writes during SunOS multi-user boot. Aligning to
            // legacy bit-for-bit (feedback_port_verbatim_no_improvements).
            double cpuHz = config.CpuClockHz;
            // The ICM7170's divider chain only shows itself every 1/100 s (the CSEC count and the
            // HSEC interrupt; ICM7170 datasheet), so the chip is scheduled at 100 Hz with one Tick()
            // per hundredth. It used to be scheduled at the CPU clock and count cpuHz/100 Ticks to
            // each hundredth: the same scheduler tick for every event, but a scheduler firing on
            // every instruction, which cost as much host time as the CPU (profile 2026-12-10).
            RegisterDeviceByFrequency(_rtc, 100.0, "Intersil7170 (RTC, 100 Hz)");
            RegisterDeviceByFrequency(_sccConsole, cpuHz / 64.0, "Z8530SCC (zs0 console)");
            RegisterDeviceByFrequency(_sccKeyboard, cpuHz / 64.0, "Z8530SCC (zs1 keyboard)");
            RegisterDeviceByFrequency(_lance, cpuHz / 64.0, "SunLance");
            RegisterDeviceByFrequency(_scsi, cpuHz / 2.0, "Sun3SIBoard (SCSI)");
            // SunBwTwo ticks at its 66 Hz VSYNC rate -- one Tick() = one
            // emulated VSYNC. Registering at cpuHz (16.67 MHz) would fire
            // the VSYNC handler ~252 000x too often, exploding FrameCount
            // by ~14 M/sec (visible in display.status). The chip self-
            // declares its rate via `[Chip(66, ...)]` at SunBwTwo.cs:108.
            RegisterDeviceByFrequency(_bwtwo, 66.0, "SunBwTwo (framebuffer, 66 Hz VSYNC)");
            // One Tick per 5-byte packet: 1200 baud 8N1 is 120 bytes/s = 24 packets/s,
            // the chip's declared [Chip(24)] rate.
            RegisterDeviceByFrequency(_mouse, 24.0, "SunSerialMouse (zs1 channel B, 1200 baud)");

            // Subscribe each chip's interrupt event to the aggregator. Per-source
            // hooks land in Sun3InterruptRegister.SetXxxPending which OR-folds
            // them into _intSignals and re-runs RecomputeIpl.

            // Intersil 7170 RTC -- the only source where the chip emits a
            // raw "interrupt asserted" pulse and the aggregator decides
            // which IPL (5 or 7) the IREG bits route it to.
            _rtc.OnInterrupt += SetRtcInterrupt;

            // SCC (zs0 console + zs1 keyboard) -- both feed the OR-ed IPL 6
            // SCC line in the aggregator; either chip's IRQ keeps the line
            // high.
            _sccConsole.OnInterruptChanged += SetSccConsoleInterrupt;
            _sccKeyboard.OnInterruptChanged += SetSccKeyboardInterrupt;

            // Sun keyboard protocol responder. The Sun-3 PROM probes the
            // keyboard by transmitting a single byte 0x01 (KBD_RESET) down
            // the SCC zs1 channel A TX line. A real Sun Type-3/4/5
            // keyboard replies with three bytes on the RX line:
            //   0xFF  -- RESET_RESPONSE (ack)
            //   0xNN  -- layout/type byte (0x02 = Type-3, 0x03 = Type-4,
            //            0x04 = Type-5)
            //   0x7F  -- IDLE marker
            // Without this response the PROM prints "no keyboard found"
            // and falls back to ttya as the console. We emit Type-4 to
            // match the legacy emulator's byte (see
            // Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs:1775
            // SccKeyboard_OnTxData). The legacy code also writes the
            // keyboard-type byte directly into PROM BSS at VA 0x0FFFE013
            // as a "PROM never polls the SCC" workaround; that is a
            // boot-patch hack forbidden by feedback_no_rom_bypass_hacks
            // and is deliberately NOT ported.
            _sccKeyboard.OnChannelATransmit += OnSccKeyboardChannelATransmit;

            // LANCE Ethernet -- IPL 3 per legacy Lance_OnInterrupt.
            _lance.OnInterrupt += SetLanceInterrupt;

            // Register the "le" LANCE with the machine's EthernetManager so its frames
            // route over whatever host backend is attached (default: none = dropped, the
            // behaviour-neutral status quo). The Am7990EthernetController adapter
            // normalises the chip's transmit/receive seam to the standard IEthernetController
            // contract; the host attaches a loopback / pcap backend centrally via
            // Ethernet.SetBackend without any machine or chip change.
            Ethernet.Register(new Am7990EthernetController("le", _lance.Chip));

            // Sun3SIBoard NCR5380 SCSI -- IPL 2 per legacy SiBoard_OnInterrupt.
            _scsi.OnInterrupt += SetScsiInterrupt;

            // SunBwTwo VSYNC IRQ -- IPL 3 gated by IREG_VIDEO_ENAB per
            // legacy MachineSun3Memory wiring; aggregator does the masking.
            _bwtwo.OnIRQ += SetVideoInterrupt;

            // C2e.1: Memory parity-error interrupt -- IPL 7, gated by
            // IREG_INTS_ENAB like every other hardware source per legacy
            // MachineSun3Memory.IplCheck. Subscribed here so the
            // MEMERR CSR write (clears INT_ACTIVE) and the Fault-VA write
            // (clears INT_ACTIVE + zeroes _vaddr) both deassert the line
            // through the aggregator on the next chip edge.
            _memErr.OnInterruptChanged += SetMemoryErrorInterrupt;

            // Aggregator pushes the highest pending IPL into the CPU.
            // The MC68K consults PendingInterruptLevel inside ExecuteOne
            // (gated by SR.InterruptMask + the level==7 NMI exception),
            // so writing it here is the canonical "ask the CPU to take an
            // interrupt at the next instruction boundary" idiom. Matches
            // MacClassic.UpdateCpuInterrupt and Sun4c's _intReg.OnIplChanged
            // hookup.
            _intReg.OnIplChanged += level =>
            {
                _cpu.PendingInterruptLevel = level;
                _cpu.PendingInterruptVector = 0; // auto-vectored on Sun-3
            };

            // ── CPU interrupt-acknowledge wiring (legacy MachineSun3.cs:285 ──
            //    -> MachineSun3Memory.InterruptAck lines 2011-2061) ──
            //
            // The MC68KCpu fires OnInterruptAcknowledged AFTER it has accepted
            // an interrupt and auto-cleared PendingInterruptLevel. We use it
            // to perform the chip-side IRQ deassertion that legacy
            // MachineSun3Memory.InterruptAck does and to re-arm the aggregator
            // so a still-asserted source can drive another OnIplChanged on
            // the next chip Tick.
            _cpu.OnInterruptAcknowledged += OnCpuInterruptAcknowledged;

            // Bring the machine up in a runnable state. The Cli host
            // (MachineSession.Attach) does not call Reset() after
            // Activator.CreateInstance -- the constructor must leave the
            // CPU with the reset vector loaded so the very first
            // machine.Run() can start fetching from PROM. Mirrors the
            // pattern in Sun4mMachine.cs:688 + AppleIIMachine.cs:314.
            // Without this call, PC stays at 0x0002 (the prefetch
            // increment from the default-initialised CpuState) and
            // machine.Run() makes no forward progress.
            Reset();

            // ── Symbol provider (DAP source-level debugging) ──────────────
            // Load the SunOS 4.1.1 vmunix symbol table (extracted
            // from the test-fixture disk image, converted to BSD nm(1)
            // format) from the machine's data folder
            // (Machines/Sun3/Symbols) so DAP stack frames, symbolList, and module
            // enumeration return real SunOS kernel symbols (_start,
            // _main, _trap, _swapper, ...) instead of raw hex PCs. The
            // .nm file already holds absolute kernel addresses
            // (text starts at 0x0E004000), so no baseAddress offset.
            // When the file is not installed the machine runs without
            // names and says so in the log.
            _cpu.SymbolProvider = LoadKernelSymbolProvider();
        }

        /// <summary>
        /// The folder under the machine's data folder that holds its symbol lists
        /// (<c>&lt;data folder&gt;/Machines/Sun3/Symbols</c>).
        /// </summary>
        public const string SymbolsSubfolder = "Symbols";

        /// <summary>The file name of the SunOS 4.1.1 kernel symbol list in <see cref="SymbolsSubfolder"/>.</summary>
        public const string KernelSymbolFileName = "sun3-sunos4.1.1.nm";

        /// <summary>
        /// Gets the full path the machine reads its SunOS kernel symbol list from:
        /// <c>&lt;data folder&gt;/Machines/Sun3/Symbols/sun3-sunos4.1.1.nm</c>, in the data folder in
        /// use. The file need not be there.
        /// </summary>
        public static string KernelSymbolFilePath =>
            System.IO.Path.Combine(
                RetroCore.Abstractions.Paths.RetroCorePaths.GetMachineHome(typeof(Sun3Machine)),
                SymbolsSubfolder,
                KernelSymbolFileName);

        /// <summary>
        /// Load the SunOS 4.1.1 vmunix symbol table from <see cref="KernelSymbolFilePath"/> as an
        /// <c>ISymbolProvider</c>.
        /// </summary>
        /// <remarks>
        /// The list is Sun's, so it is not kept in the source code and is not built into this
        /// package (it was an embedded resource before). When the file is not there the machine
        /// works as before, only without symbol names (the debugger shows plain addresses): it
        /// gets <see cref="RetroCore.Debugger.Symbols.Readers.Nm.NmSymbolProvider.Empty"/> and says
        /// so in one log line that names the file.
        /// </remarks>
        /// <returns>The loaded symbol list, or the empty one when the file is not installed.</returns>
        private static RetroCore.Debugger.Abstractions.Symbols.ISymbolProvider LoadKernelSymbolProvider()
        {
            string path = KernelSymbolFilePath;
            if (!System.IO.File.Exists(path))
            {
                Logger.Log("[Sun3] Kernel symbol list not installed: " + KernelSymbolFileName
                           + " is not in " + System.IO.Path.GetDirectoryName(path)
                           + ". The machine runs without symbol names; the debugger shows plain addresses.",
                           Logger.LogLevel.Warning);
                return RetroCore.Debugger.Symbols.Readers.Nm.NmSymbolProvider.Empty;
            }
            string content = System.IO.File.ReadAllText(path);
            return RetroCore.Debugger.Symbols.Readers.Nm.NmSymbolReader
                .LoadFromString(content, moduleName: "SunOS 4.1.1 vmunix (Sun-3)", sourcePath: KernelSymbolFileName);
        }

        /// <summary>
        /// CPU interrupt-acknowledge handler. Fires once per IACK after the
        /// CPU has accepted the interrupt and auto-cleared
        /// <see cref="MC68KCpu.PendingInterruptLevel"/>.
        /// </summary>
        /// <remarks>
        /// <para>Verbatim port of legacy
        /// <c>Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs</c> lines
        /// 2011-2061 (<c>InterruptAck</c>). The legacy method dispatches per
        /// IPL: IPL 6 calls <c>_sccConsole.InterruptAck(0)</c>; IPL 2 (SCSI),
        /// 5 (clock), 7 (NMI / memory error) are pure autovector acks where
        /// the device's status-register read clears the IRQ, not IACK -- the
        /// aggregator just needs to re-evaluate after the IACK so a
        /// still-pending source can re-fire <c>OnIplChanged</c>.</para>
        /// <para>After per-IPL dispatch, the aggregator's
        /// <see cref="Sun3InterruptRegister.NotifyCpuAcknowledged"/> resets
        /// the latched <c>_lastIplDriven</c> and re-runs the priority resolver
        /// so the next chip <c>Tick</c> can push the next pending IPL.</para>
        /// </remarks>
        /// <param name="level">IPL level the CPU just acknowledged (1-7).</param>
        /// <param name="vector">Vector number the CPU used for the IACK (24+level for autovector).</param>
        private void OnCpuInterruptAcknowledged(int level, int vector)
        {
            // Per-IPL chip-side acknowledgement -- mirror of legacy
            // MachineSun3Memory.InterruptAck switch (lines 2041-2060).
            switch (level)
            {
                case 6: // SCC (zs0 console + zs1 keyboard share IPL 6)
                    // NO chip-side acknowledge. Sun-3 IPL 6 is AUTOVECTORED:
                    // the CPU never runs a Z80-daisy-chain interrupt-acknowledge
                    // bus cycle that the SCC can see, so the SCC's
                    // Interrupt-Under-Service latch is never set and there is
                    // nothing to "ack". The ONLY event that retires a Z8530 Rx
                    // interrupt is the guest ISR reading the receive data
                    // register until the RX FIFO empties (Channel.cs data-read
                    // path clears RxCharAvail + the RR3 Rx-IP bit together) --
                    // identical to how the keyboard SCC already self-clears.
                    //
                    // History / why this is empty: earlier code called
                    // _sccConsole.InterruptAck(0) here, ported "verbatim" from
                    // legacy MachineSun3Memory.InterruptAck:2087. InterruptAck
                    // de-asserts /INT and then immediately re-runs CheckIrq,
                    // which RE-ASSERTS while the FIFO still holds unread bytes --
                    // a de-assert/re-assert churn that never drains the FIFO.
                    // The legacy never exercised this (no path injected ttya RX),
                    // so the bug was latent. The CLI `console.show ttya` + typed
                    // input feature pushes host bytes into ttya's RX FIFO with
                    // Rx-IE enabled and nobody draining them, which turned the
                    // churn into a ~1.5M-deep IPL-6 interrupt storm that pinned
                    // the 68020 and starved the keyboard (it shares IPL 6 via the
                    // OR-combine in Sun3InterruptRegister). Confirmed by a
                    // Z8530/MAME maintainer against z80scc.cpp: on a non-daisy-
                    // chain (autovector) host the data_read FIFO-empty transition
                    // is the sole Rx-interrupt retirement path, and
                    // Reset-Highest-IUS is a no-op without a prior INTACK. See
                    // src/docs/z8530-iack-question-for-mame.md.
                    break;

                // IPL 2 (SCSI), IPL 5 (clock at IPL 5), IPL 7 (NMI from clock
                // or memory error) -- legacy lines 2043-2052 treat these as
                // pure autovector acks. The device's status-register read in
                // the ISR clears its IRQ state (Intersil INT register at
                // OBIO 0x060010 for the clock, NCR5380 ICR for SCSI). No
                // chip-side InterruptAck needed here.
                case 2:
                case 5:
                case 7:
                    break;

                default:
                    // IPL 1/3/4 -- no Sun-3 hardware drives these as primary
                    // device IRQs (3 is LANCE but LANCE clears IRQ via its
                    // own status-register read, like SCSI). Re-arm only.
                    break;
            }

            // Aggregator re-arm: clear _lastIplDriven for the level we just
            // serviced and re-evaluate. If the source is still asserted (e.g.
            // 100 Hz clock NMI that fires faster than the ISR can read the
            // Intersil INT register), this re-fires OnIplChanged and pushes
            // a new PendingInterruptLevel into the CPU on the next instruction.
            // Implements decision C2d.1 from the 2026-05-17 diff report.
            //
            // EXCEPTION -- LEVEL 7 NMI: do NOT re-arm. Legacy MachineSun3Memory
            // does not call IplCheck on IACK; IPL 7 lines are level-triggered and
            // the parity / clock NMI source must deassert itself (Sun3MemoryError
            // VAddr-write clear, Intersil INT-register read) before another NMI
            // can fire. Re-arming on IACK for level 7 causes a tight re-entry
            // loop on Sun-3/60 POST 0xF0 (parity test) because the PROM handler
            // never gets to execute its first instruction (CPU samples IPL again
            // on every exception entry, sees still-pending IPL 7, re-takes NMI,
            // stack overflows into the vector table).
            if (level != 7)
                _intReg.NotifyCpuAcknowledged(level);
        }

        // ── Aggregator bridge handlers ────────────────────────────────────
        //
        // Named methods (not lambdas) so the event subscriptions can be
        // matched on identity at unsubscribe time if a future Reset/Dispose
        // path needs it, and so stack traces in a crashed aggregator hook
        // point at a sensible source line.

        private void SetRtcInterrupt(bool asserted) => _intReg.SetClockPending(asserted);
        private void SetSccConsoleInterrupt(bool asserted) => _intReg.SetSccConsolePending(asserted);
        private void SetSccKeyboardInterrupt(bool asserted) => _intReg.SetSccKeyboardPending(asserted);
        private void SetLanceInterrupt(bool asserted) => _intReg.SetLancePending(asserted);
        private void SetScsiInterrupt(bool asserted) => _intReg.SetScsiPending(asserted);
        private void SetVideoInterrupt(bool asserted)
        {
            _bwTwoVideoIrq = asserted;
            _intReg.SetVideoPending(_bwTwoVideoIrq || _cgFourVideoIrq);
        }

        /// <summary>
        /// The CG4's P4 retrace interrupt. It shares the level-4 video interrupt with the bwtwo
        /// (SunOS conf.common/master: both at <c>priority 4</c> on the 3/60), so the line the
        /// interrupt register sees is the OR of the two cards' lines.
        /// </summary>
        /// <param name="asserted">The CG4's interrupt line.</param>
        private void SetCgFourVideoInterrupt(bool asserted)
        {
            _cgFourVideoIrq = asserted;
            _intReg.SetVideoPending(_bwTwoVideoIrq || _cgFourVideoIrq);
        }
        private void SetMemoryErrorInterrupt(bool asserted) => _intReg.SetMemoryErrorPending(asserted);

        // ── Sun keyboard protocol responder ───────────────────────────────
        //
        // Subscribed to _sccKeyboard.OnChannelATransmit. Fires every time
        // the PROM (or guest OS) transmits a byte to the Sun keyboard on
        // zs1 channel A. We synthesise the keyboard's RX-line reply
        // directly back into the SCC's receive FIFO.

        /// <summary>Sun keyboard command: reset / identify.</summary>
        private const byte SUN_KBD_CMD_RESET = 0x01;
        /// <summary>Sun keyboard reply: RESET_RESPONSE (ack).</summary>
        private const byte SUN_KBD_REPLY_RESET_ACK = 0xFF;
        /// <summary>Sun keyboard reply: Type-4 layout/identity byte.</summary>
        private const byte SUN_KBD_REPLY_TYPE_4 = 0x04;
        /// <summary>Sun keyboard reply: IDLE marker (no keys pressed).</summary>
        private const byte SUN_KBD_REPLY_IDLE = 0x7F;

        /// <summary>
        /// Sun-keyboard TX handler. Responds to <see cref="SUN_KBD_CMD_RESET"/>
        /// with the three-byte Type-4 identification sequence
        /// (<see cref="SUN_KBD_REPLY_RESET_ACK"/>, <see cref="SUN_KBD_REPLY_TYPE_4"/>,
        /// <see cref="SUN_KBD_REPLY_IDLE"/>). Other commands (LED set, bell,
        /// click) in the range 0x02..0x0B are deliberately silent -- they
        /// do not solicit a reply from a real keyboard. See the legacy
        /// reference at <c>MachineSun3Memory.SccKeyboard_OnTxData</c>.
        /// </summary>
        /// <param name="cmd">The byte the PROM transmitted to zs1 channel A.</param>
        private void OnSccKeyboardChannelATransmit(byte cmd)
        {
            // No keyboard plugged in: the line is silent, so the PROM's reset probe gets no answer.
            if (!_keyboardConnected) return;

            // 0x02..0x0B: silent commands (bell/click/LED) -- no reply.
            if (cmd >= 0x02 && cmd <= 0x0B) return;

            if (cmd == SUN_KBD_CMD_RESET)
            {
                // A reset keyboard holds no keys; it reports IDLE below.
                _keys.Clear();
                _sccKeyboard.TryQueueReceiveData(channelA: true, data: SUN_KBD_REPLY_RESET_ACK);
                _sccKeyboard.TryQueueReceiveData(channelA: true, data: SUN_KBD_REPLY_TYPE_4);
                _sccKeyboard.TryQueueReceiveData(channelA: true, data: SUN_KBD_REPLY_IDLE);
            }
        }

        // ── SCSI storage: one bus, targets 0-6, any device type on any target ──
        //
        // The Sun-3/60 has one onboard NCR5380 SCSI bus (the "si" board at OBIO
        // 0x140000). A slot unit is a SCSI target ID, 0-6 (7 is the host adapter,
        // the NCR5380's initiator ID). Every target can hold any kind of device,
        // chosen per target when media is mounted: a hard disk, a QIC tape drive
        // or a CD-ROM. The v3.0.1 PROM boots sd(0,0,0) from target 0 and
        // st(0,4,0) from target 4 (the conventional tape ID).
        //
        // History: the port first had a single "hdd" slot that always created a
        // disk, so no tape or CD-ROM could be attached and the SunOS install
        // tapes could not boot at all. The legacy machine created a disk at 0,
        // an Emulex MT-02 tape at 4 and a CD-ROM at 6
        // (Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs, the
        // CreateSCSIDevice calls in the constructor). This slot has the same
        // shape as the Sun-2's "scsi" slot (Sun2Machine.RegisterScsiStorageSlots).

        /// <summary>Slot id of the SCSI bus in the host-facing storage registry.</summary>
        public const string ScsiSlotId = "scsi";

        /// <summary>Device type id: a hard disk (the Sun3Disk preset by default).</summary>
        public const string ScsiDeviceDisk = ScsiStorageSlot.DiskType;

        /// <summary>Device type id: a QIC tape drive (the Emulex MT-02 preset by default).</summary>
        public const string ScsiDeviceTape = ScsiStorageSlot.TapeType;

        /// <summary>Device type id: a CD-ROM drive (the generic CD-ROM preset by default).</summary>
        public const string ScsiDeviceCdrom = ScsiStorageSlot.CdromType;

        /// <summary>SCSI ID reserved for the host adapter (initiator).</summary>
        private const int Sun3HostScsiId = 7;

        /// <summary>Number of selectable SCSI target IDs (0..6, 7 = host).</summary>
        private const int Sun3MaxScsiTargets = 7;

        /// <summary>
        /// The SCSI storage slot shared with the other Sun machines: one unit per target, each a
        /// disk, tape or CD-ROM of a chosen drive model, with media through the storage manager.
        /// </summary>
        private ScsiStorageSlot _scsiSlot = null!;

        /// <summary>
        /// Registers the "scsi" slot (targets 0-6, a device type and drive model per target) with the
        /// storage registry.
        /// </summary>
        private void RegisterScsiStorageSlot()
        {
            _scsiSlot = new ScsiStorageSlot(
                _scsi,
                _scsi.ControllerId,
                Sun3MaxScsiTargets,
                Sun3HostScsiId,
                "Sun3",
                StorageManager.Mount,
                StorageManager.MountFromData,
                StorageManager.Unmount,
                defaultDiskModel: "Sun3Disk",
                defaultTapeModel: "EmulexMT02",
                defaultCdromModel: "GenericCDROM");
            Storage.RegisterSlot(
                _scsiSlot.Descriptor(
                    ScsiSlotId,
                    "Sun-3 onboard NCR5380 SCSI bus; unit = target ID 0-6 (7 is the host adapter). "
                    + "The PROM boots sd(0,0,0) from target 0 and st(0,4,0) from target 4."),
                mountHandler: _scsiSlot.MountStream,
                unmountHandler: _scsiSlot.Unmount,
                isMountedHandler: _scsiSlot.IsMounted,
                mountTypedFileHandler: _scsiSlot.MountFile,
                suggestDeviceTypeHandler: _scsiSlot.SuggestDeviceType,
                describeUnitHandler: _scsiSlot.Describe);
        }

        /// <summary>
        /// The device type attached at a target ID.
        /// </summary>
        /// <param name="unit">
        /// SCSI target ID.
        /// </param>
        /// <returns>
        /// The device type id, or <c>null</c> for none.
        /// </returns>
        public string? GetScsiTargetDeviceType(int unit) => _scsiSlot.TargetDeviceType(unit);

        // ── C2h.1: DMA bridge (SCSI + LANCE) -- verbatim port of legacy
        //   MachineSun3Memory.ScsiDmaRead/Write (lines 734-800)
        //   MachineSun3Memory.LanceDmaRead/Write + LanceDvmaTranslate (lines 808-857) ──

        /// <summary>
        /// SCSI DMA byte read. The Sun3SIBoard supplies a 24-bit DVMA
        /// address; if System DVMA is enabled in the Sun-3 Enable register
        /// the address is mapped through the MMU at VA
        /// 0x0F000000 OR (dvmaAddr AND 0xFFFFFF) with FC=5
        /// (SupervisorData). On translation fault or out-of-range PA the
        /// chip's <c>NotifyDmaBusError</c> is signalled and the read returns
        /// <c>0xFF</c>. Without SDVMA the address is treated as a direct
        /// physical OBMEM address. Verbatim port of legacy
        /// <c>MachineSun3Memory.ScsiDmaRead</c> at
        /// <c>Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs:734-753</c>.
        /// </summary>
        /// <param name="dvmaAddr">24-bit DVMA address supplied by the NCR5380 SCSI engine.</param>
        /// <returns>Byte read from RAM (OBMEM) at the resolved PA, or <c>0xFF</c> on bus error.</returns>
        private byte ScsiDmaRead(uint dvmaAddr)
        {
            uint ramSize = _config.RamSizeBytes;
            if (_enable.SystemDvma)
            {
                uint va = 0x0F000000u | (dvmaAddr & 0x00FFFFFFu);
                if (!_mmu.Translate(va, AccessKind.Read, 5, out uint pa, out _, out _)
                    || pa >= ramSize)
                {
                    _scsi.NotifyDmaBusError();
                    return 0xFF;
                }
                return _typedBus.ReadPhysical(pa, SpaceObmem);
            }
            if (dvmaAddr >= ramSize)
            {
                _scsi.NotifyDmaBusError();
                return 0xFF;
            }
            return _typedBus.ReadPhysical(dvmaAddr, SpaceObmem);
        }

        /// <summary>
        /// SCSI DMA byte write. Symmetric to <see cref="ScsiDmaRead"/> --
        /// translates DVMA via the MMU when SDVMA is enabled, writes RAM
        /// (OBMEM) on success, signals <c>NotifyDmaBusError</c> on
        /// translation fault or out-of-range PA. Verbatim port of legacy
        /// <c>MachineSun3Memory.ScsiDmaWrite</c> at
        /// <c>MachineSun3Memory.cs:755-800</c> (without the diagnostic
        /// logging, which would noisy the perf gate; the behavioural path
        /// is identical).
        /// </summary>
        /// <param name="dvmaAddr">24-bit DVMA address supplied by the NCR5380 SCSI engine.</param>
        /// <param name="value">Byte to deposit into RAM.</param>
        private void ScsiDmaWrite(uint dvmaAddr, byte value)
        {
            uint ramSize = _config.RamSizeBytes;
            if (_enable.SystemDvma)
            {
                uint va = 0x0F000000u | (dvmaAddr & 0x00FFFFFFu);
                if (!_mmu.Translate(va, AccessKind.Write, 5, out uint pa, out _, out _)
                    || pa >= ramSize)
                {
                    _scsi.NotifyDmaBusError();
                    return;
                }
                _typedBus.WritePhysical(pa, SpaceObmem, value);
                return;
            }
            if (dvmaAddr >= ramSize)
            {
                _scsi.NotifyDmaBusError();
                return;
            }
            _typedBus.WritePhysical(dvmaAddr, SpaceObmem, value);
        }

        /// <summary>
        /// LANCE DMA word read. The Am7990 supplies a 24-bit LANCE address;
        /// it is mapped through the MMU at VA <c>0x0F000000 | addr</c> with
        /// FC=5; on fault the legacy code falls back to direct PA equal to
        /// the 24-bit chip address. Returns a 16-bit big-endian word
        /// (MSB at the lower physical address) per the SunOS / TME LANCE
        /// memory model. Verbatim port of legacy
        /// <c>MachineSun3Memory.LanceDmaRead</c> at
        /// <c>MachineSun3Memory.cs:808-814</c>.
        /// </summary>
        /// <param name="lanceAddr">24-bit address supplied by the Am7990 ring-descriptor walker.</param>
        /// <returns>Big-endian 16-bit word read from RAM (OBMEM) at the resolved PA, or <c>0</c> when PA is out of range.</returns>
        private ushort LanceDmaRead(uint lanceAddr)
        {
            uint pa = LanceDvmaTranslate(lanceAddr, isRead: true);
            uint ramSize = _config.RamSizeBytes;
            if (pa + 1 >= ramSize) return 0;
            byte hi = _typedBus.ReadPhysical(pa, SpaceObmem);
            byte lo = _typedBus.ReadPhysical(pa + 1, SpaceObmem);
            return (ushort)((hi << 8) | lo);
        }

        /// <summary>
        /// LANCE DMA word write. Symmetric to <see cref="LanceDmaRead"/>;
        /// stores the 16-bit value in big-endian order (MSB at lower PA).
        /// Verbatim port of legacy
        /// <c>MachineSun3Memory.LanceDmaWrite</c> at
        /// <c>MachineSun3Memory.cs:821-828</c>.
        /// </summary>
        /// <param name="lanceAddr">24-bit address supplied by the Am7990 ring-descriptor walker.</param>
        /// <param name="value">16-bit word to deposit (big-endian on the bus).</param>
        private void LanceDmaWrite(uint lanceAddr, ushort value)
        {
            uint pa = LanceDvmaTranslate(lanceAddr, isRead: false);
            uint ramSize = _config.RamSizeBytes;
            if (pa + 1 >= ramSize) return;
            _typedBus.WritePhysical(pa, SpaceObmem, (byte)(value >> 8));
            _typedBus.WritePhysical(pa + 1, SpaceObmem, (byte)(value & 0xFF));
        }

        /// <summary>
        /// Translate a 24-bit LANCE DMA address to a physical RAM address.
        /// Builds VA 0x0F000000 OR (lanceAddr AND 0xFFFFFF), runs the
        /// MMU walk with FC=5; on success returns the resolved PA, on
        /// fault falls back to the 24-bit chip address as the direct PA --
        /// matches legacy <c>LanceDvmaTranslate</c> at
        /// <c>MachineSun3Memory.cs:837-857</c>. Diagnostic logging from
        /// legacy is omitted to keep the hot path silent for the perf gate.
        /// </summary>
        /// <param name="lanceAddr">24-bit address supplied by the LANCE.</param>
        /// <param name="isRead">True for a read translation; false for a write.</param>
        /// <returns>Physical address inside OBMEM RAM (caller bounds-checks against <see cref="Sun3MachineConfig.RamSizeBytes"/>).</returns>
        private uint LanceDvmaTranslate(uint lanceAddr, bool isRead)
        {
            uint va = 0x0F000000u | (lanceAddr & 0x00FFFFFFu);
            uint ramSize = _config.RamSizeBytes;
            AccessKind kind = isRead ? AccessKind.Read : AccessKind.Write;
            if (_mmu.Translate(va, kind, 5, out uint pa, out _, out _)
                && pa < ramSize)
            {
                return pa;
            }
            // Fallback: direct physical address (24-bit) -- matches legacy
            // MachineSun3Memory.cs:852.
            return lanceAddr & 0x00FFFFFFu;
        }

        // ── FC=3 chip installation helpers ─────────────────────────────────

        /// <summary>
        /// Install the five FC=3 chip wrappers in the dedicated ControlSpace
        /// memory bucket. The translator returns
        /// <see cref="Sun3BootTranslator.ControlSpace"/> for every FC=3
        /// access, so the chips never need to live on the flat bus or on
        /// OBMEM (which would risk RAM fast-path swallowing writes to the
        /// upper-nibble register windows).
        /// </summary>
        private void InstallControlChipsOnControlSpace(SystemBus.SystemBus bus)
        {
            MemoryMapper mapper = bus.GetSpaceMapper(SpaceControl);
            mapper.InstallDevice(_idprom, _idprom.Name);
            mapper.InstallDevice(_pagemap, _pagemap.Name);
            mapper.InstallDevice(_segmap, _segmap.Name);
            mapper.InstallDevice(_context, _context.Name);
            mapper.InstallDevice(_enable, _enable.Name);
            mapper.InstallDevice(_diagLed, _diagLed.Name);
            mapper.InstallDevice(_busErr, _busErr.Name);
            mapper.InstallDevice(_udvma, _udvma.Name);
            // C2b.2: VAC + Block Copy stub at regtypes 0x8/0x9/0xA/0xB.
            // Returns 0 on read, drops writes -- matches legacy
            // MachineSun3Memory.cs:2506-2510 / 2581-2585.
            mapper.InstallDevice(_vacStub, _vacStub.Name);

            // Register FC=3 chip wrappers for `chip.list` discovery
            // (same rationale as InstallObioChips). Skipping the framework-
            // infra-feeling chips (_vacStub) would be defensible, but the
            // PROM debugger surface benefits from being able to inspect
            // every FC=3 register, so all eight are registered.
            bus.RegisterDevice(_idprom);
            bus.RegisterDevice(_pagemap);
            bus.RegisterDevice(_segmap);
            bus.RegisterDevice(_context);
            bus.RegisterDevice(_enable);
            bus.RegisterDevice(_diagLed);
            bus.RegisterDevice(_busErr);
            bus.RegisterDevice(_udvma);
            bus.RegisterDevice(_vacStub);
        }

        /// <summary>
        /// Install per-space unmapped-access policies on the bus. Verbatim
        /// port of the legacy Sun-3 dispatch at
        /// <c>Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs</c>
        /// lines 2292-2310 (read) and 2426-2440 (write):
        /// <list type="bullet">
        ///   <item><description><b>OBMEM</b> -- latch
        ///   <c>BUSERR_TIMEOUT (0x20)</c> in the Sun-3 BUSERR register
        ///   and raise a 68K bus error. The PROM POST installs bus-error
        ///   handlers before probing memory and relies on this to detect
        ///   address-decoder limits.</description></item>
        ///   <item><description><b>VME_D16 / VME_D32</b> -- latch
        ///   <c>BUSERR_VMEBUSERR (0x10)</c> and raise a 68K bus error.
        ///   SunOS probes low VME addresses to detect DVMA collisions; if
        ///   no bus error occurs the kernel panics with
        ///   "dvma collision".</description></item>
        ///   <item><description><b>OBIO</b> -- a device slot (A&lt;20..17&gt;)
        ///   with no device installed latches <c>BUSERR_TIMEOUT (0x20)</c>
        ///   and raises a 68K bus error (Sun-3 Architecture Manual Rev 2.0,
        ///   section 4.10). Legacy line 2643 returned <c>0xFF</c> ("Unmapped
        ///   OBIO -- bus float") for every slot; that is kept only for the
        ///   unused part of an occupied slot.</description></item>
        ///   <item><description><b>ControlSpace (FC=3)</b> -- silent
        ///   <c>0xFF</c> for unmapped register types. Legacy lines
        ///   2526/2581-2584 document several "silently ignore / accept"
        ///   cases (IDPROM writes, VAC tags, VAC data, VAC flush, block
        ///   copy). No handler installed; the default-byte policy keeps
        ///   the current behaviour.</description></item>
        /// </list>
        ///
        /// The handlers throw <see cref="BusErrorException"/> after latching
        /// the cause byte; the throw propagates out of
        /// <c>SystemBus.ReadPhysical*</c> / <c>WritePhysical*</c> to
        /// <see cref="MC68KCpu.ExecuteOneSafe"/>, which rolls back the
        /// instruction's register snapshot and pushes the bus-error
        /// exception stack frame per the M68K Programmer's Reference Manual.
        /// </summary>
        private void WireUnmappedAccessPolicies(SystemBus.SystemBus bus)
        {
            // OBMEM: unmapped read or write -> BUSERR_TIMEOUT (0x20) +
            // BusErrorException. Matches legacy MachineSun3Memory.cs
            // lines 2295-2299 (read) / 2428-2432 (write).
            const byte BUSERR_TIMEOUT = 0x20;
            bus.SetSpaceUnmappedAccessHandler(SpaceObmem, (uint pa, int _, bool isRead) =>
            {
                _busErr.RaiseBusError(BUSERR_TIMEOUT);
                throw new BusErrorException(pa, isRead);
            }, defaultByte: 0xFF);

            // VME_D16: unmapped read or write -> BUSERR_VMEBUSERR (0x10) +
            // BusErrorException. Matches legacy MachineSun3Memory.cs
            // lines 2304-2308 (read) / 2436-2440 (write).
            const byte BUSERR_VMEBUSERR = 0x10;
            bus.SetSpaceUnmappedAccessHandler(SpaceVmeD16, (uint pa, int _, bool isRead) =>
            {
                _busErr.RaiseBusError(BUSERR_VMEBUSERR);
                throw new BusErrorException(pa, isRead);
            }, defaultByte: 0xFF);

            // VME_D32: same VME bus error semantics as VME_D16.
            bus.SetSpaceUnmappedAccessHandler(SpaceVmeD32, (uint pa, int _, bool isRead) =>
            {
                _busErr.RaiseBusError(BUSERR_VMEBUSERR);
                throw new BusErrorException(pa, isRead);
            }, defaultByte: 0xFF);

            // OBIO: an access to a device slot with nothing installed is a
            // TIMEOUT bus error. Sun-3 Architecture Manual Rev 2.0 (16 May
            // 1985), section 4.10 "Bus Error Register", page 15: "Sun-3 I/O
            // devices are Type 1 devices identified by fields of address bits;
            // most devices are uniquely identified by A<20..17>. Accesses to
            // devices which are optional but not installed, or to invalid
            // device codes within defined fields, result in a TIMEOUT bus
            // error." SunOS and NetBSD rely on this: cgfourprobe peeks the
            // 3/110 colour map at OBIO 0x0E0000 first, and only a bus error
            // there tells it the card is not a Type A. The legacy machine
            // returned 0xFF for every unmapped OBIO read, so SunOS took the
            // 3/60's CG4 for a Type A and then failed on its overlay plane.
            //
            // Inside a slot that HAS a device, the manual says address bits
            // outside the device's field are ignored (the registers repeat
            // through the slot). The chips here answer only their own
            // register range, so the rest of an occupied slot still reads
            // 0xFF and ignores writes, as before; see Nuget/BUGS.md.
            bus.SetSpaceUnmappedAccessHandler(SpaceObio, (uint pa, int _, bool isRead) =>
            {
                if ((_obioOccupiedSlots & (1 << ObioSlot(pa))) != 0) return;
                _busErr.RaiseBusError(BUSERR_TIMEOUT);
                throw new BusErrorException(pa, isRead);
            }, defaultByte: 0xFF);

            // ControlSpace: no handler -> ReturnDefault 0xFF (legacy
            // "silently accept" semantics).
        }

        /// <summary>
        /// The OBIO device slot of a physical address: bits A&lt;20..17&gt;
        /// (Sun-3 Architecture Manual Rev 2.0, sections 4.10 and 5.1).
        /// Higher address bits are not decoded.
        /// </summary>
        /// <param name="pa">OBIO physical address.</param>
        /// <returns>Slot number, 0 to 15.</returns>
        internal static int ObioSlot(uint pa) => (int)((pa >> 17) & 0xF);

        /// <summary>
        /// Mark every OBIO slot that <paramref name="device"/> covers as
        /// occupied, so an unmapped access inside it is not a TIMEOUT bus error.
        /// </summary>
        /// <param name="device">An installed OBIO device.</param>
        private void MarkObioSlots(IMemoryDevice device)
        {
            int first = ObioSlot(device.StartAddress);
            int last = ObioSlot(device.EndAddress);
            for (int s = first; s <= last; s++)
            {
                _obioOccupiedSlots |= 1 << s;
            }
        }

        /// <summary>
        /// Install the OBIO peripherals into the OBIO space mapper. Each chip
        /// reports its own physical address window (the Sun-3 MMU drops
        /// translated accesses with PageType=OBIO into this space at the
        /// per-chip physical offset).
        /// </summary>
        private void InstallObioChips(SystemBus.SystemBus bus)
        {
            MemoryMapper obio = bus.GetSpaceMapper(SpaceObio);
            obio.InstallDevice(_sccKeyboard, _sccKeyboard.Name);
            obio.InstallDevice(_sccConsole, _sccConsole.Name);
            // EEPROM/NVRAM -- 2 KB at OBIO 0x040000.
            // The RAM constructor COPIES the seed array, so the bytes the PROM
            // reads live in eeprom.RawData, not in _eepromData. Keep the device
            // so a later eed_console patch (TryApplyDisplayMode) lands where
            // the PROM looks.
            RAM eeprom = new RAM(0x0004_0000, 0x800, _eepromData, "EEPROM");
            _eepromDevice = eeprom;
            obio.InstallDevice(eeprom, eeprom.Name);
            obio.InstallDevice(_rtc, _rtc.Name);
            obio.InstallDevice(_memErr, _memErr.Name);
            obio.InstallDevice(_intReg, _intReg.Name);
            obio.InstallDevice(_lance, _lance.Name);
            obio.InstallDevice(_scsi, _scsi.Name);
            // OBIO PROM alias at 0x100000. Lifted from legacy
            // MachineSun3Memory.ReadObioRegister lines 2630-2641.
            obio.InstallDevice(_obioPromMirror, _obioPromMirror.Name);

            // Slots with a device answer; every other slot bus-errors
            // (see WireUnmappedAccessPolicies).
            MarkObioSlots(_sccKeyboard);
            MarkObioSlots(_sccConsole);
            MarkObioSlots(eeprom);
            MarkObioSlots(_rtc);
            MarkObioSlots(_memErr);
            MarkObioSlots(_intReg);
            MarkObioSlots(_lance);
            MarkObioSlots(_scsi);
            MarkObioSlots(_obioPromMirror);

            // Register chips for the Cli `chip.list` / `chip.info` browser.
            // Per-space MemoryMapper.InstallDevice gives the bus the chip's
            // dispatch but NOT its lifecycle handle -- `bus.GetRegisteredDevices`
            // (the source the host's MachineAttachmentInfo.Refresh walks) only
            // contains chips that went through `bus.RegisterDevice` or
            // MachineBuilder's `.Chip<T>()` verb. Without this loop the host
            // reports "No chips on the attached machine" even though every
            // chip is installed and ticking.
            bus.RegisterDevice(_sccKeyboard);
            bus.RegisterDevice(_sccConsole);
            bus.RegisterDevice(eeprom);
            bus.RegisterDevice(_rtc);
            bus.RegisterDevice(_memErr);
            bus.RegisterDevice(_intReg);
            bus.RegisterDevice(_lance);
            bus.RegisterDevice(_scsi);
            bus.RegisterDevice(_obioPromMirror);
        }

        /// <summary>
        /// Install the SunBwTwo framebuffer's Path C windows (VRAM + monitor-sense)
        /// into the OBMEM space mapper at the Sun-3/60 physical addresses
        /// (PA 0xFF000000 + 0x1C0000) plus the 2 MiB board-window absorb stub
        /// that catches the holes between them. See <see cref="Sun3BwTwoWindowAbsorb"/>
        /// for why the absorb is mandatory -- the PROM's <c>init_bwtwo_mono</c>
        /// screen-clear loop sweeps 256 KiB at PA <c>0xFF000000</c>+ and bus-errors
        /// on the second 128 KiB without it.
        ///
        /// <para><b>P4 register is intentionally NOT installed on the bus.</b>
        /// On a real Sun-3/60 the on-board bwtwo does NOT decode the P4
        /// register window at PA 0xFF300000 -- that address is reserved for
        /// the optional P4 expansion slot (where SunOS 4.x configures
        /// <c>bwtwo1 at obmem 7 csr 0xff300000</c> per conf.common/master).
        /// If we install the chip's P4 register surface there, SunOS's
        /// <c>bwtwoprobe</c> succeeds (the ID bits read back read-only) and
        /// the kernel reports a phantom <c>bwtwo1: resolution 1600 x 1280</c>.
        /// Verbatim alignment with legacy
        /// <c>Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs</c> lines
        /// 648-660, whose 0x200000-byte SunBwTwo region also excludes
        /// 0xFF300000, causing the SunOS p4probe to bus-error and return
        /// "no card" exactly as it does on real hardware. The chip's P4
        /// register state is still maintained internally for VSYNC / IRQ
        /// bookkeeping; only its IMemoryDevice surface is omitted from
        /// the bus.</para>
        /// </summary>
        private void InstallFramebufferOnObmem(SystemBus.SystemBus bus)
        {
            MemoryMapper obmem = bus.GetSpaceMapper(SpaceObmem);
            // Install real sub-devices first so MemoryMapper first-wins
            // dispatch hands them their offsets before the absorb stub.
            // NOTE: _bwtwo itself (P4 register window at 0xFF300000) is
            // deliberately omitted -- see the method XML doc for why.
            obmem.InstallDevice(_bwtwo.Vram, _bwtwo.Name + "_VRAM");
            if (_bwtwo.MonitorSense != null)
            {
                obmem.InstallDevice(_bwtwo.MonitorSense, _bwtwo.Name + "_MONSENSE");
            }
            // Absorb stub covering the full 2 MiB P4 board window.
            _bwtwoWindowAbsorb = new Sun3BwTwoWindowAbsorb(Sun3_BwTwo_Base, 0x0020_0000u);
            obmem.InstallDevice(_bwtwoWindowAbsorb, _bwtwoWindowAbsorb.Name);

            // Register the framebuffer chip for `chip.list` discovery
            // (see InstallObioChips for the rationale). The VRAM device
            // and the absorb stub are framework-infra rather than user-
            // facing chips, so they're omitted -- only the SunBwTwo chip
            // itself surfaces in `chip.list`.
            bus.RegisterDevice(_bwtwo);
        }

        // ── EEPROM seeding (verbatim port of MachineSun3Memory.InitializeEeprom) ──
        //
        // Port of Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs lines
        // 859-1173 (constant block, EepromSet / EepromSetStr2 /
        // EepromUpdateChecksum helpers, and InitializeEeprom seeding).
        //
        // The 2KB EEPROM lives at OBIO 0x040000 (Sun3_OBIO_EEPROM). Layout
        // is from SunOS 4.1.3 sys/stand/mon/h/eeprom.h. The structure is
        // divided into 4 sections, each carrying its own 3-copy XOR
        // checksum:
        //   ee_diag  0x000-0x4FF  diagnostic/configuration (PROM settings)
        //   ee_resv  0x500-0x5FF  reserved
        //   ee_rom   0x600-0x6FF  ROM area
        //   ee_soft  0x700-0x7FF  software/OS area
        //
        // The PROM's POST validates EE_PATTERN (offset 0xB8) == 0xAA55 to
        // recognise the EEPROM as initialised, and reads eed_memsize /
        // eed_memtest / eed_bootdev / eed_console to drive the memory
        // probe, default-boot, and console-routing logic. Without the
        // seed below, the PROM prints "Warning: EEPROM not initialized",
        // reports "Testing 0 Megabytes", and spins on checksum
        // validation before ever reaching print_banner -- which is what
        // motivated this port. See src/docs/worklogs/2026-05-17_Sun3_Boot_Investigation.md.

        // ── ee_diag field offsets (0x000-0x4FF) ──

        /// <summary>Diagnostic test write area (4 bytes). PROM writes here to verify EEPROM is writable.</summary>
        private const uint EE_TEST = 0x000;
        /// <summary>Diagnostic area write count, 3 redundant copies (3x u_short = 6 bytes).</summary>
        private const uint EE_WRCNT = 0x004;
        /// <summary>Diagnostic area XOR checksum, 3 redundant copies (3 bytes). Covers bytes 0x000-0x00B.</summary>
        private const uint EE_CHKSUM = 0x00C;
        /// <summary>Date of last hardware update (time_t, 4 bytes). Set by diagnostics.</summary>
        private const uint EE_HWUPDATE = 0x010;
        /// <summary>Megabytes of physical memory installed in the system.</summary>
        private const uint EE_MEMSIZE = 0x014;
        /// <summary>Megabytes of memory to test on powerup (can be less than EE_MEMSIZE for faster boot).</summary>
        private const uint EE_MEMTEST = 0x015;
        /// <summary>Screen resolution. See EED_SCR_* constants.</summary>
        private const uint EE_SCRSIZE = 0x016;
        /// <summary>Action on watchdog reset. See EED_DOG_* constants.</summary>
        private const uint EE_DOGACTION = 0x017;
        /// <summary>Whether to perform default boot or drop to monitor prompt. See EED_DEFBOOT/EED_NODEFBOOT.</summary>
        private const uint EE_DEFBOOT = 0x018;
        /// <summary>Boot device name, 2 ASCII chars (e.g. "sd"=SCSI disk, "st"=SCSI tape, "le"=Ethernet).</summary>
        private const uint EE_BOOTDEV = 0x019;
        /// <summary>Boot controller number (0-based). Maps to PROM device path ctlr field.</summary>
        private const uint EE_BOOTCTRL = 0x01B;
        /// <summary>Boot unit number (SCSI target ID for SCSI devices).</summary>
        private const uint EE_BOOTUNIT = 0x01C;
        /// <summary>Boot partition number (0=a, 1=b, etc. in Sun disk label).</summary>
        private const uint EE_BOOTPART = 0x01D;
        /// <summary>Keyboard type. See EED_KBD_* constants.</summary>
        private const uint EE_KBDTYPE = 0x01E;
        /// <summary>Console output device. See EED_CONS_* constants.</summary>
        private const uint EE_CONSOLE = 0x01F;
        /// <summary>Whether to show the Sun logo bitmap during POST. See EED_LOGO/EED_NOLOGO.</summary>
        private const uint EE_SHOWLOGO = 0x020;
        /// <summary>Whether keyboard generates audible click on each keypress. See EED_KEYCLICK/EED_NOKEYCLICK.</summary>
        private const uint EE_KEYCLICK = 0x021;
        /// <summary>Terminal column count (default 80).</summary>
        private const uint EE_COLSIZE = 0x050;
        /// <summary>Terminal row count (default 34 for 1152x900, 48 for 1600x1280).</summary>
        private const uint EE_ROWSIZE = 0x051;
        /// <summary>Validation pattern. MUST be 0xAA55 for PROM to accept EEPROM as initialized.</summary>
        private const uint EE_PATTERN = 0x0B8;

        // ── Section start offsets and checksum positions ──

        /// <summary>ee_diag section: diagnostic/configuration area (0x000-0x4FF).</summary>
        private const uint EE_SECT_DIAG = 0x000;
        /// <summary>ee_resv section: reserved area (0x500-0x5FF).</summary>
        private const uint EE_SECT_RESV = 0x500;
        /// <summary>ee_rom section: ROM configuration area (0x600-0x6FF).</summary>
        private const uint EE_SECT_ROM = 0x600;
        /// <summary>ee_soft section: software/OS area (0x700-0x7FF).</summary>
        private const uint EE_SECT_SOFT = 0x700;
        /// <summary>ee_diag checksum position (XOR of bytes 0x000-0x00B, 3 copies).</summary>
        private const uint EE_CHK_DIAG = 0x00C;
        /// <summary>ee_resv checksum position (XOR of bytes 0x500-0x507, 3 copies).</summary>
        private const uint EE_CHK_RESV = 0x508;
        /// <summary>ee_rom checksum position (XOR of bytes 0x600-0x607, 3 copies).</summary>
        private const uint EE_CHK_ROM = 0x608;
        /// <summary>ee_soft checksum position (XOR of bytes 0x700-0x707, 3 copies).</summary>
        private const uint EE_CHK_SOFT = 0x708;

        // ── Screen size values (eed_scrsize) ──
        /// <summary>1152x900 pixels -- standard Sun monochrome/color monitor.</summary>
        private const byte EED_SCR_1152X900 = 0x00;

        // ── Watchdog reset action values (eed_dogaction) ──
        /// <summary>On watchdog reset: return to PROM monitor prompt.</summary>
        private const byte EED_DOG_MONITOR = 0x00;

        // ── Default boot behavior values (eed_defboot) ──
        /// <summary>Perform default boot from configured device on power-on.</summary>
        private const byte EED_DEFBOOT = 0x00;

        // ── Keyboard type values (eed_kbdtype) ──
        /// <summary>Standard Sun keyboard (Type-3 or Type-4).</summary>
        private const byte EED_KBD_SUN = 0x00;

        // ── Console device values (eed_console) ──
        /// <summary>Use built-in black and white framebuffer (bwtwo) for console.</summary>
        private const byte EED_CONS_BW = 0x00;
        /// <summary>Use serial port A (RS-232 TTY A) for console.</summary>
        private const byte EED_CONS_TTYA = 0x10;
        /// <summary>Use color framebuffer (cgtwo/cgthree) for console.</summary>
        private const byte EED_CONS_COLOR = 0x12;
        /// <summary>Use the P4 video connector for console (Sun-3/60, Sun-3/80). Legacy SetCpuConfigValue("display", "cgsix") writes it.</summary>
        private const byte EED_CONS_P4 = 0x20;

        // ── Logo and keyclick values ──
        /// <summary>Display Sun logo during POST.</summary>
        private const byte EED_LOGO = 0x00;
        /// <summary>No audible keyclick on keypress.</summary>
        private const byte EED_NOKEYCLICK = 0x00;

        /// <summary>Validation pattern 0xAA55 (split across EE_PATTERN and EE_PATTERN+1).</summary>
        private const ushort EED_PATTERN_VALID = 0xAA55;

        /// <summary>
        /// Pick the EEPROM console device byte (eed_console) from the
        /// variant's display configuration. Mono-equipped Sun-3 boots
        /// through the on-board bwtwo (EED_CONS_BW), a color-only Sun-3
        /// (Sun-3/110 with cgfour, future cgsix) boots through
        /// EED_CONS_COLOR, and a headless config falls back to TTY A. The
        /// Sun-3/60 in this package always carries a bwtwo framebuffer,
        /// so this returns EED_CONS_BW for the default boot test.
        /// Mirrors the conditional at
        /// Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs lines 1143-1158.
        /// </summary>
        private static byte SelectConsoleDevice(Sun3MachineConfig config)
        {
            if (config.HasMonoDisplay) return EED_CONS_BW;
            if (config.HasColorDisplay || config.HasCgSixDisplay) return EED_CONS_COLOR;
            return EED_CONS_TTYA;
        }

        /// <summary>
        /// Write <paramref name="value"/> to byte offset <paramref name="offset"/>
        /// inside the EEPROM. Bounds-checked against the 2 KB chip size so
        /// a future layout change above can't silently corrupt RAM.
        /// </summary>
        private static void EepromSet(byte[] eeprom, uint offset, byte value)
        {
            if (offset < (uint)eeprom.Length) eeprom[offset] = value;
        }

        /// <summary>
        /// Write a 2-char ASCII string (e.g. boot device "sd") to
        /// <paramref name="offset"/> and <paramref name="offset"/>+1.
        /// </summary>
        private static void EepromSetStr2(byte[] eeprom, uint offset, char c0, char c1)
        {
            EepromSet(eeprom, offset, (byte)c0);
            EepromSet(eeprom, offset + 1, (byte)c1);
        }

        /// <summary>
        /// Compute the XOR checksum for one EEPROM section and write it,
        /// three times, starting at <paramref name="checksumOffset"/>.
        /// The PROM stores three redundant copies of every section
        /// checksum; if two-out-of-three match the section is treated as
        /// valid (real-silicon NVRAM voting). Covers bytes
        /// <paramref name="sectionBase"/>..<paramref name="checksumOffset"/>-1.
        /// </summary>
        private static void EepromUpdateChecksum(byte[] eeprom, uint sectionBase, uint checksumOffset)
        {
            byte chk = 0;
            for (uint i = sectionBase; i < checksumOffset; i++)
                chk ^= eeprom[i];
            EepromSet(eeprom, checksumOffset, chk);
            EepromSet(eeprom, checksumOffset + 1, chk);
            EepromSet(eeprom, checksumOffset + 2, chk);
        }

        /// <summary>
        /// Seed the 2 KB EEPROM byte[] with the canonical Sun-3 layout
        /// from SunOS 4.1.3 sys/stand/mon/h/eeprom.h. Verbatim port of
        /// <c>MachineSun3Memory.InitializeEeprom</c> -- byte-for-byte
        /// equivalent so the v3.0.1 PROM POST sees the same memsize,
        /// boot device, console device, validation pattern, and per-
        /// section XOR checksums it expects.
        /// </summary>
        /// <param name="eeprom">2 KB NVRAM buffer (offset 0 == EE_TEST).</param>
        /// <param name="ramSizeBytes">RAM size in bytes; converted to MB for eed_memsize / eed_memtest.</param>
        /// <param name="consoleDevice">eed_console byte -- see EED_CONS_* constants.</param>
        private static void InitializeEeprom(byte[] eeprom, uint ramSizeBytes, byte consoleDevice)
        {
            byte mb = (byte)(ramSizeBytes / (1024 * 1024));

            // ── Diagnostic area (ee_diag, 0x000-0x4FF) ──
            EepromSet(eeprom, EE_MEMSIZE, mb);
            // eed_memtest: MB to test on powerup (POST selftest tests all detected RAM regardless).
            EepromSet(eeprom, EE_MEMTEST, mb);
            EepromSet(eeprom, EE_SCRSIZE, EED_SCR_1152X900);
            EepromSet(eeprom, EE_DOGACTION, EED_DOG_MONITOR);
            EepromSet(eeprom, EE_DEFBOOT, EED_DEFBOOT);
            EepromSetStr2(eeprom, EE_BOOTDEV, 's', 'd');
            EepromSet(eeprom, EE_BOOTCTRL, 0);
            EepromSet(eeprom, EE_BOOTUNIT, 0);
            EepromSet(eeprom, EE_BOOTPART, 0);
            EepromSet(eeprom, EE_KBDTYPE, EED_KBD_SUN);
            // Console device depends on display config (see SelectConsoleDevice).
            EepromSet(eeprom, EE_CONSOLE, consoleDevice);
            EepromSet(eeprom, EE_SHOWLOGO, EED_LOGO);
            EepromSet(eeprom, EE_KEYCLICK, EED_NOKEYCLICK);
            EepromSet(eeprom, EE_COLSIZE, 80);
            EepromSet(eeprom, EE_ROWSIZE, 34);
            // eed_pattern -- MUST be 0xAA55 for PROM to recognize EEPROM as valid
            EepromSet(eeprom, EE_PATTERN, (byte)(EED_PATTERN_VALID >> 8));
            EepromSet(eeprom, EE_PATTERN + 1, (byte)(EED_PATTERN_VALID & 0xFF));

            // ── Section checksums (XOR of bytes from section start to checksum offset, 3 copies) ──
            EepromUpdateChecksum(eeprom, EE_SECT_DIAG, EE_CHK_DIAG);
            EepromUpdateChecksum(eeprom, EE_SECT_RESV, EE_CHK_RESV);
            EepromUpdateChecksum(eeprom, EE_SECT_ROM, EE_CHK_ROM);
            EepromUpdateChecksum(eeprom, EE_SECT_SOFT, EE_CHK_SOFT);
        }

        // ── IInputMachine ────────────────────────────────────────────────
        //
        // No mode-gate logic on this machine. The host runner suppresses
        // KeyDown for char-producing keys when SDL_TEXTINPUT pass-through
        // is enabled, so KeyDown can emit the positional scancode
        // unconditionally; when pass-through is disabled, KeyDown is the
        // sole printable-key delivery. TextInput always emits the
        // typewriter scancode burst — kb.queue / kb.paste / SDL_TEXTINPUT
        // all flow through it. See retrocore-keyboard-input skill.

        /// <summary>
        /// Forward a host key press to the Sun keyboard as a make code.
        /// </summary>
        /// <param name="key">
        /// Host key from the SDL / Avalonia event pump.
        /// </param>
        /// <remarks>
        /// A key already down sends nothing: host auto-repeat would otherwise send Shift again
        /// and again, and SunOS flips shift on each press (see <see cref="SunKeyboardKeys"/>).
        /// </remarks>
        public void KeyDown(HostKey key)
        {
            _keys.Press(SunKeyboardMapper.MapHostKeyToSun(key));
        }

        /// <summary>
        /// Forward a host key release: the break code, then IDLE when no key is left down.
        /// </summary>
        /// <param name="key">
        /// Host key from the SDL / Avalonia event pump.
        /// </param>
        public void KeyUp(HostKey key)
        {
            _keys.Release(SunKeyboardMapper.MapHostKeyToSun(key));
        }

        /// <summary>
        /// Type one host character as the Sun keys that give it, with Shift held only when the Sun
        /// keyboard needs it.
        /// </summary>
        /// <param name="c">
        /// Printable character, already resolved by the host keyboard layout.
        /// </param>
        /// <remarks>
        /// Receives live text from the window and <c>kb.queue</c> / <c>kb.paste</c>. A Shift the
        /// user is holding is used, never pressed a second time: a second press turns SunOS's
        /// shift off, which is what made Shift+W type "w" (<see cref="SunKeyboardKeys"/>).
        /// </remarks>
        public void TextInput(char c)
        {
            byte code = SunKeyboardMapper.MapCharToSun(c, out bool needsShift);
            _keys.Type(code, needsShift);
        }

        /// <summary>
        /// Puts one keyboard byte on zs1 channel A's receive queue.
        /// </summary>
        /// <param name="value">
        /// The byte the keyboard sends.
        /// </param>
        private void SendKeyboardByte(byte value)
        {
            _sccKeyboard.TryQueueReceiveData(channelA: true, data: value);
        }

        // ── IPointerInputMachine ────────────────────────────────────────

        /// <summary>
        /// Host mouse movement and buttons into the Sun mouse on zs1 channel B. The host
        /// interface carries two buttons; they are the Sun mouse's left and right, and the
        /// middle button stays released.
        /// </summary>
        /// <param name="deltaX">Horizontal movement in host pixels; positive = right.</param>
        /// <param name="deltaY">Vertical movement in host pixels; positive = down (the encoder flips it for the Sun protocol).</param>
        /// <param name="button1">Left button held.</param>
        /// <param name="button2">Right button held.</param>
        public void MovePointer(int deltaX, int deltaY, bool button1, bool button2)
        {
            _mouse.AccumulateDeltas(deltaX, deltaY);
            _mouse.UpdateButtons(button1, false, button2);
        }

        // ── IConfigurableMachine ────────────────────────────────────────

        /// <summary>
        /// Apply Cli-supplied runtime arguments. Used by
        /// <c>machine.start sun3 --args "k=v k=v"</c> and friends.
        /// Supported display flags (see <see cref="TryApplyDisplayMode"/>):
        /// <para><c>--display=bw</c> or <c>bwtwo</c> -- bwtwo framebuffer for console output (default for Sun-3/60).</para>
        /// <para><c>--display=color</c>, <c>cgtwo</c>, <c>cgfour</c> or <c>cg4</c> -- the CG4 Type B colour card replaces the bwtwo in the P4 slot; console on the colour screen.</para>
        /// <para><c>--display=cgsix</c> or <c>gx</c> -- the CG6 colour card replaces the bwtwo in the P4 slot.</para>
        /// <para><c>--display=serial-a</c>, <c>ttya</c>, <c>serial</c> or <c>none</c> -- no framebuffer; SCC zs0 channel A (ttya) is the console -- banner / memory test / monitor prompt all land on the serial port. Use this when running headless or attaching a terminal via <c>console.show ttya</c> in retrocore-cli.</para>
        /// <para>Changing the display swaps the framebuffer card(s) on the
        /// OBMEM bus, patches the <c>eed_console</c> byte at
        /// EEPROM offset <c>0x01F</c>, recomputes the diagnostic-section
        /// XOR checksum the PROM POST validates, then calls
        /// <see cref="Reset"/> so the next instruction fetch re-reads
        /// EEPROM through the rebooted MMU. Safe to call at any time
        /// (the Cli typically invokes it inside <c>machine.start</c>
        /// before auto-tick begins).</para>
        /// </summary>
        /// <param name="args">Whitespace-split key=value flags. Unknown flags are silently ignored so the same arg list can target multiple machines.</param>
        public void ConfigureFromArgs(string[] args)
        {
            if (args == null) return;
            ModemPhoneBookOptions.Apply(CharacterDevices.ModemPhoneBook, args);

            // Storage flags (--mount, --mount-ro, --hdd=N=file, --media, --dir)
            // are handled by the shared StorageArgParser. It walks args, calls
            // Storage.MountFile / Storage.Mount as needed, and silently ignores
            // anything that isn't a storage flag -- our display/keyboard loop
            // below picks those up.
            StorageArgParser.ApplyAll(this, args);

            // Host-cursor choice. The CURRENT value is the fallback, not the default, so an
            // argument list that does not mention it (a storage-only call) leaves it alone.
            _showHostCursor = AbsolutePointerOptions.ParseHostCursor(args, _showHostCursor);

            // net / net-device arrive as two separate flags; collect them across the loop
            // and apply the host-Ethernet wiring once at the end.
            string netMode = "";
            string netDevice = "";
            bool netSeen = false;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a.StartsWith("--display=", StringComparison.OrdinalIgnoreCase))
                {
                    string value = a.Substring("--display=".Length).Trim().ToLowerInvariant();
                    if (!TryApplyDisplayMode(value))
                    {
                        throw new ArgumentException(
                            "Sun3Machine: unsupported --display value '" + value
                                + "'. Use bw|bwtwo|color|cgtwo|cgfour|cgsix|gx|serial-a|ttya|serial|none.");
                    }
                }
                else if (a.StartsWith("--keyboard=", StringComparison.OrdinalIgnoreCase))
                {
                    // Accepted for back-compat with prior scripts; the per-machine
                    // keyboard-mode field was removed in 2026-05-29. The host-level
                    // `input.mode` toggle is now the only mode knob and lives in
                    // InputModeState. We swallow the arg silently rather than
                    // throwing — old runner scripts shouldn't break, but the value
                    // has no effect anymore. See retrocore-keyboard-input skill.
                }
                else if (RetroCore.Machines.Base.Network.HostNetworkOptions.TryRead(a, ref netMode, ref netDevice))
                {
                    netSeen = true;
                }
                else if (_serialPrinters.TryConfigure(a))
                {
                    // --ttyb=terminal or --ttyb=printer.
                }
            }

            if (netSeen)
            {
                ApplyNetworking(netMode, netDevice);
            }

            // The port forwards saved with the setup (net-forward), on the backend just chosen.
            RetroCore.Machines.Base.Network.PortForwardOptions.Apply(Ethernet, args);
        }

        /// <summary>
        /// Attaches (or detaches) the host Ethernet backend for the "le" LANCE from the
        /// generic <c>net</c> / <c>net-device</c> options.
        /// </summary>
        /// <remarks>
        /// <c>none</c> / empty detaches networking (transmits dropped). <c>pcap</c> (with an
        /// optional <c>net-device</c>) resolves a backend through the host-registered
        /// <see cref="RetroIO.Network.Ethernet.EthernetBackends"/> factory
        /// — so the machine pulls no pcap dependency. If no host registered a pcap factory the
        /// result is simply no backend (the option is harmless rather than an error).
        /// The work is done by the shared
        /// <see cref="RetroCore.Machines.Base.Network.EthernetManager.ApplyHostNetworking"/>,
        /// so a value no machine knows is refused here exactly as on every other machine (this
        /// machine used to ignore it quietly).
        /// </remarks>
        /// <param name="mode">The <c>net</c> value (<c>none</c> / <c>pcap</c>).</param>
        /// <param name="device">The <c>net-device</c> value (pcap adapter; empty = first).</param>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="mode"/> is not a known value.
        /// </exception>
        private void ApplyNetworking(string mode, string device)
        {
            Ethernet.ApplyHostNetworking(mode, device);
        }

        /// <inheritdoc />
        /// <remarks>
        /// No framebuffer card on the bus and no keyboard on zs1: at the reset that follows, the PROM
        /// finds no display and gets no answer to its keyboard probe, so it takes ttya (serial port A)
        /// as its console, as a real Sun-3/60 does with nothing plugged in. The EEPROM console byte is
        /// set to ttya too (<see cref="TryApplyDisplayMode"/> with none), so the EEPROM agrees.
        /// </remarks>
        public void RemoveScreenAndKeyboard()
        {
            _keyboardConnected = false;
            _keys.Clear();
            TryApplyDisplayMode("none");   // takes the cards off and resets
        }

        /// <summary>
        /// Choose the framebuffer card(s) and the EEPROM <c>eed_console</c>
        /// byte for <paramref name="mode"/>, recompute the diag-section
        /// checksum, and <see cref="Reset"/> so the PROM re-reads it on the
        /// next boot pass. Returns false on an unknown mode string (caller
        /// decides whether to throw).
        /// </summary>
        /// <remarks>
        /// <para>Port of the legacy display selection. The card set per value
        /// comes from the <c>MachineSun3</c> constructor's display switch and
        /// <c>MachineSun3Memory</c>'s adapter construction (lines 575-662); the
        /// <c>eed_console</c> byte per value comes from legacy
        /// <c>MachineSun3.SetCpuConfigValue("display", ...)</c>, which is the
        /// legacy runtime option path this method stands for:</para>
        /// <para><c>bw</c>, <c>bwtwo</c> -- bwtwo only; <c>eed_console</c> = 0x00 (EED_CONS_BW).</para>
        /// <para><c>color</c>, <c>cgtwo</c>, <c>cgfour</c>, <c>cg4</c> -- CG4 Type B replaces the bwtwo; 0x12 (EED_CONS_COLOR).</para>
        /// <para><c>cgsix</c>, <c>gx</c> -- CG6 replaces the bwtwo; 0x20 (EED_CONS_P4).</para>
        /// <para><c>serial-a</c>, <c>ttya</c>, <c>serial</c>, <c>none</c> -- no framebuffer; 0x10 (EED_CONS_TTYA).</para>
        /// </remarks>
        /// <param name="mode">Lower-case mode string, one of the values listed above.</param>
        /// <returns>True when the mode was known and applied.</returns>
        public bool TryApplyDisplayMode(string mode)
        {
            Sun3DisplayMode cards;
            byte consoleDevice;
            switch (mode)
            {
                case "bw":
                case "bwtwo":
                    cards = Sun3DisplayMode.BwTwo;
                    consoleDevice = EED_CONS_BW;
                    break;
                case "color":
                case "cgtwo":
                case "cgfour":
                case "cg4":
                    // Legacy "color"/"cgtwo": HasMonoDisplay=false, HasColorDisplay=true,
                    // which MachineSun3Memory turns into the CG4 Type B on the P4 bus.
                    cards = Sun3DisplayMode.CgFour;
                    consoleDevice = EED_CONS_COLOR;
                    break;
                case "cgsix":
                case "gx":
                    cards = Sun3DisplayMode.CgSix;
                    consoleDevice = EED_CONS_P4;
                    break;
                case "serial-a":
                case "ttya":
                case "serial":
                case "none":
                    cards = Sun3DisplayMode.None;
                    consoleDevice = EED_CONS_TTYA;
                    break;
                default:
                    return false;
            }

            // Mutate the live EEPROM byte and re-checksum the diag section
            // (eed_console lives inside ee_diag at offset 0x01F; PROM POST
            // validates the diag XOR checksum at EE_CHK_DIAG before trusting
            // any of the diag-section values).
            //
            // Patch the LIVE EEPROM (the RAM device's own array). Until
            // 2026-10-24 this patched _eepromData, the seed array the RAM
            // constructor had already copied, so the PROM never saw the new
            // eed_console byte; display=serial only worked because the bwtwo
            // was also taken off the bus and the PROM fell back to ttya.
            byte[] liveEeprom = _eepromDevice!.RawData;
            EepromSet(liveEeprom, EE_CONSOLE, consoleDevice);
            EepromUpdateChecksum(liveEeprom, EE_SECT_DIAG, EE_CHK_DIAG);

            // Legacy MachineSun3.SetCpuConfigValue("display", "serial") does
            // THREE things: HasMonoDisplay=false, HasColorDisplay=false, and
            // eed_console=TTYA. The display-disable flags are construction-
            // time in legacy, but the equivalent post-construction lever
            // for us is to disable the bwtwo's IMemoryDevice surfaces so
            // the PROM's framebuffer probe (monitor sense at 0xFF1C0000
            // + VRAM at 0xFF000000) returns "no display present" and the
            // PROM honours eed_console=TTYA instead of overriding it.
            // The P4 register at 0xFF300000 is not on the bus in the
            // first place (see InstallFramebufferOnObmem) -- on a real
            // Sun-3/60 that address is the optional P4 expansion slot,
            // not the on-board bwtwo. The colour cards go on and off the
            // bus the same way (see SelectDisplayCards).
            SelectDisplayCards(cards);

            // A screen put back brings its keyboard back (RemoveScreenAndKeyboard took both out).
            if (cards != Sun3DisplayMode.None) _keyboardConnected = true;

            // Reset so the PROM POST re-reads the EEPROM. The machine's own
            // Reset() cascades to every chip and reloads the reset vector
            // from PROM offset 0 / 4, so the next machine.Run() starts a
            // clean boot with the new console mode honoured.
            Reset();
            return true;
        }

        /// <summary>
        /// Put exactly the framebuffer card(s) of <paramref name="cards"/> on
        /// the OBMEM bus and take every other card off it. A card that is off
        /// has every one of its memory windows disabled, so the
        /// <see cref="MemoryMapper"/> skips it and the access falls through to
        /// the OBMEM bus-error policy -- the same as the card not being in the
        /// slot, which is what legacy got by never constructing it. Its chip
        /// is disabled too, so its scheduled <c>Tick</c> does nothing.
        /// </summary>
        /// <param name="cards">The card set to install.</param>
        private void SelectDisplayCards(Sun3DisplayMode cards)
        {
            bool wantBwTwo = cards == Sun3DisplayMode.BwTwo;
            bool wantCgFour = cards == Sun3DisplayMode.CgFour;
            bool wantCgSix = cards == Sun3DisplayMode.CgSix;

            _bwtwo.IsEnabled = wantBwTwo;
            _bwtwo.Vram.IsEnabled = wantBwTwo;
            if (_bwtwo.MonitorSense != null) _bwtwo.MonitorSense.IsEnabled = wantBwTwo;
            if (_bwtwoWindowAbsorb != null) _bwtwoWindowAbsorb.IsEnabled = wantBwTwo;

            if (wantCgFour && _cgFour == null) InstallCgFourOnObmem();
            if (_cgFour != null)
            {
                _cgFour.IsEnabled = wantCgFour;
                _cgFour.Overlay.IsEnabled = wantCgFour;
                _cgFour.Enable.IsEnabled = wantCgFour;
                _cgFour.Color.IsEnabled = wantCgFour;
                _cgFourWindowAbsorb!.IsEnabled = wantCgFour;
            }

            if (wantCgSix && _cgSix == null) InstallCgSixOnObmem();
            if (_cgSix != null)
            {
                _cgSix.IsEnabled = wantCgSix;
                _cgSix.Vram.IsEnabled = wantCgSix;
                _cgSixWindowAbsorb!.IsEnabled = wantCgSix;
            }

            _displayMode = cards;

            // The screen the host shows is the card the PROM uses as its
            // console. A 3/60 has one card in use at a time here; see
            // DOCS/TODO-TWO-SCREENS.md for what two screens would take.
            if (wantCgSix) _activeDisplay = _cgSix!;
            else if (wantCgFour) _activeDisplay = _cgFour!;
            else _activeDisplay = _bwtwo;
        }

        /// <summary>
        /// Build the CG4 Type B card and put its windows on OBMEM at the legacy
        /// Sun-3 addresses (<see cref="Sun3_Cg4b_Cmap"/> and up), followed by a
        /// window absorb over the whole legacy 0x700000-byte region so the holes
        /// between the planes read 0x00 and drop writes as the legacy single
        /// region did. Registered with the bus (chip.list, lifecycle) and the
        /// scheduler at its 66 Hz frame rate, like the bwtwo.
        /// </summary>
        /// <remarks>
        /// The card's retrace interrupt (<c>OnIRQ</c>) goes to the level-4 video
        /// interrupt. SunOS loads the CG4 colour map from that interrupt, so
        /// without it sunview's colours never reach the Bt458 (measured in
        /// Sun3_60_SunosCgFourColormapTraceTests).
        /// </remarks>
        private void InstallCgFourOnObmem()
        {
            SunCgFour cg4 = new SunCgFour("CGFOUR");
            cg4.SetRegisterBaseAddress(Sun3_Cg4b_Cmap);
            cg4.SetOverlayBaseAddress(Sun3_Cg4b_Overlay);
            cg4.SetEnableBaseAddress(Sun3_Cg4b_Enable);
            cg4.SetColorBaseAddress(Sun3_Cg4b_Color);

            // Real sub-devices first so MemoryMapper first-wins dispatch hands
            // them their offsets before the absorb stub catches the holes.
            MemoryMapper obmem = _typedBus.GetSpaceMapper(SpaceObmem);
            obmem.InstallDevice(cg4, cg4.Name);
            obmem.InstallDevice(cg4.Overlay, cg4.Name + "_OVERLAY");
            obmem.InstallDevice(cg4.Enable, cg4.Name + "_ENABLE");
            obmem.InstallDevice(cg4.Color, cg4.Name + "_COLOR");
            _cgFourWindowAbsorb = new Sun3BwTwoWindowAbsorb(Sun3_Cg4b_Cmap, Sun3_Cg4b_WindowSize,
                0x00, "Sun-3 CG4 7MB Window Absorb");
            obmem.InstallDevice(_cgFourWindowAbsorb, _cgFourWindowAbsorb.Name);

            _typedBus.RegisterDevice(cg4);
            RegisterDeviceByFrequency(cg4, 66.0, "SunCgFour (colour framebuffer, 66 Hz VSYNC)");
            cg4.OnIRQ += SetCgFourVideoInterrupt;
            _cgFour = cg4;
        }

        /// <summary>
        /// Build the CG6 (GX) card and put it on OBMEM at the bwtwo base, the
        /// way legacy did for Sun-3 (<c>cg6Base = Sun3_Bwtwo_Base</c>, size
        /// 0x900000): register cluster from +0x200000, VRAM at +0x800000, and
        /// a window absorb over the whole region whose holes read 0xFF, which
        /// is what the legacy chip's <c>Read</c> returned outside its
        /// sub-regions. Registered with the bus and the scheduler like the
        /// bwtwo; <c>OnIRQ</c> is not wired (see <see cref="InstallCgFourOnObmem"/>).
        /// </summary>
        private void InstallCgSixOnObmem()
        {
            // cpuType 1 = MC68020, as legacy passed for both Sun-3 and Sun-3x.
            SunCgSix cg6 = new SunCgSix(1, "CGSIX");
            cg6.SetRegisterBaseAddress(Sun3_Cg6_Base + 0x200000);
            cg6.SetVramBaseAddress(Sun3_Cg6_Base + 0x800000);
            // The THC raster counters run from the machine's emulated clock, so VSYNC_ in
            // HCMISC moves; the PROM waits on it before it turns the video on.
            cg6.TimeSource = ReadEmulatedNanoseconds;

            MemoryMapper obmem = _typedBus.GetSpaceMapper(SpaceObmem);
            obmem.InstallDevice(cg6, cg6.Name);
            obmem.InstallDevice(cg6.Vram, cg6.Name + "_VRAM");
            _cgSixWindowAbsorb = new Sun3BwTwoWindowAbsorb(Sun3_Cg6_Base, Sun3_Cg6_WindowSize,
                0xFF, "Sun-3 CG6 9MB Window Absorb");
            obmem.InstallDevice(_cgSixWindowAbsorb, _cgSixWindowAbsorb.Name);

            _typedBus.RegisterDevice(cg6);
            RegisterDeviceByFrequency(cg6, 66.0, "SunCgSix (colour framebuffer, 66 Hz VSYNC)");
            _cgSix = cg6;
        }

        /// <summary>
        /// The scheduler's emulated time, for chips that read the clock on a register access.
        /// </summary>
        /// <returns>
        /// Emulated nanoseconds since reset, or 0 before the scheduler exists.
        /// </returns>
        private long ReadEmulatedNanoseconds()
        {
            DeviceScheduler? scheduler = DeviceScheduler;
            return scheduler == null ? 0 : scheduler.CurrentTime.Nanoseconds;
        }

        // ── Bus construction ──────────────────────────────────────────────

        /// <summary>
        /// Bundle of artefacts the ctor needs to construct in one pass -- the
        /// system bus, the MC68020 CPU bound to it, and the two backing
        /// byte[] arrays for RAM and PROM. Constructing them together keeps
        /// the CPU's <c>Bus</c> reference identical to the machine's
        /// <c>Bus</c> property and ensures the flat-bus and space-aware bus
        /// surfaces share the same backing memory (Sun-4c precedent -- see
        /// commit <c>a5c857aaa</c>).
        /// </summary>
        private readonly struct Sun3BootBundle
        {
            public readonly SystemBus.SystemBus Bus;
            public readonly MC68KCpu Cpu;
            public readonly byte[] RamData;
            public readonly byte[] PromData;

            public Sun3BootBundle(SystemBus.SystemBus bus, MC68KCpu cpu, byte[] ramData, byte[] promData)
            {
                Bus = bus;
                Cpu = cpu;
                RamData = ramData;
                PromData = promData;
            }
        }

        /// <summary>
        /// Allocate RAM + PROM byte[]s once, register them in OBMEM (RAM at
        /// 0..ramEnd, PROM at PromBase..PromEnd) and on the flat-bus surface
        /// so <see cref="MC68KCpu.Reset"/> can still read the reset vector
        /// pair via <c>cpu.State.Bus</c> (Reset bypasses the translator by
        /// design -- see <c>MC68KCpu.cs:131-168</c>). Then construct the
        /// MC68020 CPU on top of the finished bus.
        /// </summary>
        private static Sun3BootBundle BuildBundle(Sun3MachineConfig config, byte[] promImage)
        {
            // PROM image is supplied by the caller -- the machine no longer
            // ships an embedded byte[]. The reference Sun-3/60 v3.0.1 image
            // (sun3_60_v3.0.1.bin, MD5 = 28597F8A7F59B44395A398E152203505)
            // is a file in the machine's ROMs folder, found through the ROM
            // lookup (the PromSlot slot); it is not in the repository.
            // Defensive copy so external mutation of
            // the supplied array can't poison the bus surface.
            byte[] promData = new byte[config.PromSize];
            int copyLen = (promImage != null && promImage.Length > 0)
                ? (promImage.Length < promData.Length ? promImage.Length : promData.Length)
                : 0;
            if (copyLen > 0)
            {
                Buffer.BlockCopy(promImage!, 0, promData, 0, copyLen);
            }
            // If the variant declared a larger PROM than the supplied image,
            // fill the tail with 0xFF (real silicon
            // convention for unused / unmapped ROM cells). With no image at
            // all the PROM is left empty (all zero bytes): there is no
            // stand-in content, and the caller's ROM report says the slot is
            // missing, which is what the host shows the user.
            if (copyLen > 0)
            {
                for (int i = copyLen; i < promData.Length; i++) promData[i] = 0xFF;
            }

            // RAM byte[] starts zeroed.
            byte[] ramData = new byte[config.RamSizeBytes];

            uint promEnd = config.PromBase + config.PromSize - 1;
            uint ramEnd = config.RamSizeBytes - 1;

            // ── Bus construction ────────────────────────────────────────
            //
            // Flat-bus surface -- used ONLY by cpu.Reset() to read the
            // reset-vector pair at PA 0 and PA 4. Every other access goes
            // through the Sun3BootTranslator (always installed on the CPU)
            // and lands in one of the space-aware buckets below.
            //
            // Space layout:
            //   OBMEM        (0) -- RAM at 0..ramEnd, PROM at PromBase..PromEnd
            //   OBIO         (1) -- empty for now; OBIO chips land in a follow-up
            //   VME_D16      (2) -- empty
            //   VME_D32      (3) -- empty
            //   ControlSpace (4) -- the FC=3 chip wrappers (added in ctor via
            //                       bus.GetSpaceMapper(SpaceControl).InstallDevice)
            //
            // FC=3 chips live ONLY in ControlSpace -- the upper-4-bit
            // IsMappedAddress decode never overlaps with RAM or PROM, so
            // PROM-issued MMU writes can't be silently swallowed by the
            // OBMEM RAM fast-path.

            // Vector-table ROM overlay -- 64 KB window at PA 0..0xFFFF backed
            // by the first PROM bytes (PROM image already 64 KB on Sun-3).
            // Verbatim port of legacy MachineSun3Memory.LoadRom at line 1305:
            //   _romVector = new ROM(0, 0x0000FFFF, ..., bytes, "ROM-Vector")
            // The legacy FindMemoryBank at line 2737 picks this overlay
            // before RAM so vector-table reads (FC=5 SupervisorData) at
            // PA 0x008..0x3FF return PROM-resident handler addresses
            // instead of zero-initialised RAM. Without this overlay, any
            // exception before the PROM writes the vector table reads
            // PC=0 -> double-fault halt.
            //
            // Implementation: install the vector ROM in the fast-range
            // list BEFORE the main RAM. SystemBus.ReadPhysical scans
            // fast ranges in registration order and returns the first
            // matching range, so the vector window wins over the RAM
            // range that ALSO covers PA 0..0xFFFF (RAM is kept
            // starting at 0 so the rest of the byte[] retains its
            // canonical PA = byte-index mapping for the EEPROM-seed
            // path and every other access above 0xFFFF).
            const uint VectorRomEnd = 0xFFFFu;
            uint vectorBytesAvailable = (uint)promData.Length;
            // Allocate a 64 KB backing buffer mirrored from PROM (PROM is 64 KB,
            // so the entire image fits exactly; if PROM is smaller, pad with 0xFF).
            byte[] vectorRomData = new byte[VectorRomEnd + 1];
            uint vecCopy = vectorBytesAvailable < (uint)vectorRomData.Length
                ? vectorBytesAvailable : (uint)vectorRomData.Length;
            for (int i = 0; i < vecCopy; i++) vectorRomData[i] = promData[i];
            for (uint i = vecCopy; i < (uint)vectorRomData.Length; i++) vectorRomData[i] = 0xFF;

            SystemBus.SystemBus bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.MC68000)
                .Memory()
                    // Vector-table ROM overlay registered FIRST so it wins
                    // over the bulk RAM at PA 0..0xFFFF (flat-bus surface
                    // used by cpu.Reset to read SSP + PC vector pair).
                    .ROM(0x0000_0000, VectorRomEnd, "ROM-Vector (flat reset-vector path)").LoadArray(vectorRomData)
                    .Ram(0x0000_0000, ramEnd, ramData, "Main RAM (flat reset-vector path)")
                    // The PROM windows are ROM, not RAM. A RAM range is "volatile
                    // memory": a power cycle (MachineBase.ColdReset ->
                    // SystemBus.ClearVolatileMemory) zeroes it, and these ranges
                    // share promData with the OBMEM PROM the CPU runs, so the
                    // app's Power cycle button erased the boot PROM. A ROM range
                    // also drops CPU writes, as the EPROM does and as the legacy
                    // MachineSun3Memory.WriteMemory did ("if (mem is ROM) return").
                    .ROM(config.PromBase, promEnd, "PROM (flat reset-vector path)").LoadArray(promData)
                .Space(SpaceObmem, "OBMEM")
                    // PA 0..0xFFFF is plain RAM in the OBMEM space, matching
                    // legacy MachineSun3Memory.ReadMemory at line 2254 (the
                    // post-MMU fast path: `if (memSpace == 0 && pa < _ramSize)
                    // return _ram.ReadFast(pa);`). Legacy's `_romVector` ROM
                    // overlay is only consulted by the FindMemoryBank helper
                    // used for GetMemoryName/IsROM metadata (line 2737) and
                    // the ReadPhysicalByte test helper (line 284) -- NEVER
                    // by the actual CPU read/write path. Installing a ROM
                    // overlay here would shadow RAM and silently drop writes
                    // (SystemBus.WritePhysical hits the read-only range first
                    // and returns), breaking PROM POST 0xF8 ("RAM basic
                    // write/read") which writes a pattern to low RAM and
                    // reads it back. Cold-reset SSP/PC vector pair is
                    // covered by the flat-bus ROM-Vector range above (used
                    // by MC68KCpu.Reset) plus the PROM-bytes mirror copied
                    // into ramData[0..7] below.
                    .Ram(0x0000_0000, ramEnd, ramData, "Main RAM (OBMEM)")
                    // Read-only for the same reason as the flat PROM window above.
                    .Rom(config.PromBase, promEnd, promData, "PROM (OBMEM)")
                .Space(SpaceObio, "OBIO")
                .Space(SpaceVmeD16, "VME_D16")
                .Space(SpaceVmeD32, "VME_D32")
                .Space(SpaceControl, "FC3-Control")
                .Build();
            // Per-space unmapped-access policies installed AFTER Build()
            // because the handlers reference _busErr (the Sun-3 BUSERR
            // chip) which is constructed below in the ctor body.
            // BuildBundle returns the bus; the ctor wires the handlers
            // via WireUnmappedAccessPolicies once _busErr exists.

            // Sun-3 is MC68020 -> big-endian per Motorola spec. The
            // SystemBus defaults to little-endian; flip it before any
            // multi-byte access happens (reset vector reads, PROM fetch).
            // Belt-and-suspenders alongside CpuBase's own Endian property --
            // see retrocore-machine-integration §"68K: Sun-2 Memory" for
            // the rationale.
            bus.SetEndian(global::RetroCore.Abstractions.Memory.Endian.BigEndian);

            // ── Reset vector ─────────────────────────────────────────────
            // MC68KCpu.Reset reads SSP from PA 0 and PC from PA 4 via
            // cpu.State.Bus (NOT through the translator -- see MC68KCpu.cs
            // lines 131-168). On real silicon, boot-mode FC=6 maps the
            // first 8 bytes of physical address space onto the start of the
            // PROM. We don't replicate the bus gating here for Reset; instead
            // we mirror the PROM's first 8 bytes into RAM[0..7] so cold
            // Reset() reads the canonical Sun-3/60 v3.0.1 vectors:
            //   SSP at PROM+0x0000 = 0x0FE60C00
            //   PC  at PROM+0x0004 = 0x0FEF00EE
            // (see MachineSun3.cs line 87 and the trace in MachineSun3Memory.cs).
            // Once execution starts, the always-set translator's FC=6 +
            // NOTBOOT=0 redirect takes over and every supervisor instruction
            // fetch lands in PROM through the OBMEM dispatch above.
            int vecLen = promData.Length >= 8 ? 8 : promData.Length;
            Buffer.BlockCopy(promData, 0, ramData, 0, vecLen);

            MC68KCpu cpu = new MC68KCpu(bus, CpuLevel.M68020);

            // Sun-3/60 ships with a 68881 FPU coprocessor. The MC68020 alone
            // doesn't auto-enable FPU instructions; the host must AttachTo a
            // 68881/68882. Without this, kernel exception save/restore code
            // (fsave / fmovem.l / fmovem.x in vmunix trap entry) triggers a
            // Line F (vector 0x2C / 44) trap and the SunOS kernel panics
            // with "1111 emulator trap" -- observed at PC 0xE004DF2 during
            // SunOS 4.1.1 boot. See Sun3 hardware manual §4.6 for the
            // 68881 / 68882 part number per variant; Sun-3/60 = MC68881.
            new MC68881(FpuType.MC68881).AttachTo(cpu);

            return new Sun3BootBundle(bus, cpu, ramData, promData);
        }

        /// <summary>
        /// Hardware-reset the machine: reset the MMU + Enable register, reset
        /// the CPU back to power-on state (which re-reads the reset vector
        /// from the flat-bus surface), and transition
        /// <see cref="MachineBase.RunState"/> to <see cref="MachineRunState.Stopped"/>.
        /// The translator stays installed across reset -- only the live
        /// NOTBOOT bit reverts to 0, which restores the boot-mode FC=6
        /// dispatch behaviour inside the translator.
        /// </summary>
        public override void Reset()
        {
            _mmu.Reset();
            _enable.Reset();   // restores NOTBOOT=0 -> boot-mode FC=6 redirect active again
            _diagLed.Reset();
            _busErr.Reset();
            _udvma.Reset();
            _sccConsole.Reset();
            _sccKeyboard.Reset();
            _keys.Clear();
            _mouse.Reset();
            _rtc.Reset();
            _memErr.Reset();
            _intReg.Reset();
            _lance.Reset();
            _scsi.Reset();
            _bwtwo.Reset();
            _cgFour?.Reset();
            _cgSix?.Reset();
            // Drop any latched pending IPL on the CPU before resetting it --
            // a Reset() during a wait-for-interrupt loop would otherwise
            // leave the CPU about to take a stale autovector exception on
            // the very next instruction.
            _cpu.PendingInterruptLevel = 0;
            _cpu.PendingInterruptVector = 0;
            _cpu.Reset();
            // Re-zero the scheduler's tick counters so the next Run() starts
            // every chip on a fresh divider phase (matches the legacy
            // RegisterDeviceByInterval expectation that NextTick = TickInterval
            // immediately after construction or reset).
            ResetDeviceScheduler();
            EnterStopped();
        }

        /// <summary>
        /// Retire up to <paramref name="maxInstructions"/> MC68020 instructions,
        /// checking <see cref="MachineBase.StopRequested"/> between batches so
        /// external stops interrupt execution promptly. Calls
        /// <c>MC68KCpu.ExecuteOne</c> non-virtually inside the inner loop per
        /// the canonical machine pattern, and ticks the
        /// <see cref="MachineBase.DeviceScheduler"/> once per instruction so
        /// every registered peripheral (Intersil 7170 RTC, SCC pair, LANCE,
        /// SI board, SunBwTwo) advances at CPU clock rate. The Mac classic
        /// machine uses the same interleave pattern (see
        /// <c>MacClassicMachine.cs:850-857</c>).
        /// </summary>
        public override long Run(int maxInstructions)
        {
            EnterRunning();
            long executed = 0;
            try
            {
                // Local copy of the scheduler reference so the inner loop
                // doesn't reload the volatile/property field per iteration.
                // Zero-overhead when DeviceScheduler is null (no devices
                // registered) -- ProcessTick has its own early-out path.
                DeviceScheduler? scheduler = DeviceScheduler;

                while (executed < maxInstructions && !StopRequested)
                {
                    int batch = Math.Min(1024, maxInstructions - (int)executed);
                    for (int i = 0; i < batch; i++)
                    {
                        // ExecuteOneSafe wraps ExecuteOne with try/catch for
                        // BusErrorException so the per-space unmapped-access
                        // handlers installed via WireUnmappedAccessPolicies
                        // produce a real 68K bus-error exception frame
                        // (rollback + vector 2) instead of propagating
                        // the throw out of the machine's Run loop.
                        _cpu.ExecuteOneSafe();
                        // One ProcessTick per CPU instruction. The scheduler
                        // checks each registered device's NextTick counter
                        // and only fires Clock() on the ones that are due,
                        // so this is a constant ~6 integer comparisons per
                        // instruction with the current Sun-3 chip set.
                        scheduler?.ProcessTick();
                    }
                    executed += batch;
                }
            }
            finally
            {
                EnterStopped();
            }
            return executed;
        }

        // ── Legacy preservation notes / known limitations ────────────────
        //
        //  * DeviceScheduler is enabled at the variant's CPU clock and
        //    drives every time-based chip (Intersil 7170 RTC, Z8530 x 2,
        //    SunLance, Sun3SIBoard, SunBwTwo) once per CPU instruction.
        //    Each chip's internal divider produces the documented
        //    100 Hz / 66 Hz / baud-clock-driven events. Matches the
        //    legacy MachineSun3.Clock() walk plus the slow-tick divider
        //    at MachineSun3Memory._deviceTickCounter -- but here the per-
        //    chip TickInterval (always 1 right now) is what implements
        //    the divider, with the chips' internal counters doing the
        //    real frequency division. See Mac MacClassicMachine for the
        //    same shape.
        //
        //  * Sun3InterruptRegister is wired as a real aggregator (see
        //    src/Devices/Sun3InterruptRegister.cs). Every chip's
        //    OnInterrupt / OnInterruptChanged event feeds the per-source
        //    SetXxxPending entry points; the aggregator OR-folds them,
        //    applies IREG gating + priority resolution, and pushes the
        //    highest IPL through OnIplChanged into
        //    MC68KCpu.PendingInterruptLevel. PROM POST's clock NMI at
        //    IPL 7 (the only source not gated by INTS_ENAB), software
        //    waiting on an IPL-3 LANCE / IPL-2 SCSI interrupt, and the
        //    VSYNC-driven IPL 3 video source all reach the CPU
        //    correctly.
        //
        //  * EEPROM is seeded at construction time with the canonical
        //    Sun-3 layout (EE_PATTERN=0xAA55, eed_memsize / eed_memtest =
        //    config.RamSizeBytes/MB, eed_bootdev="sd", section
        //    checksums for ee_diag / ee_resv / ee_rom / ee_soft). Port of
        //    Emulated.Machines/Sun/Sun3/MachineSun3Memory.InitializeEeprom.
        //    See InitializeEeprom + SelectConsoleDevice in this file.
        //
        //  * SCSI bus has no drives attached. The legacy
        //    MachineSun3Memory.cs (line ~720) creates devices via
        //    CreateSCSIDevice(0)/CreateSCSIDevice(4)/CreateSCSIDevice(6)
        //    and patches around a 30-second PROM stall at VA 0xFFFFE0BA
        //    when the SCSI bus is empty (line ~397). Both land in the
        //    storage-wiring commit.
        //
        //  * DMA callbacks for LANCE (Chip.DmaIn / Chip.DmaOut) and SCSI
        //    (DmaRead / DmaWrite) are not wired; their PROM probes return
        //    register-level data only, not DMA-backed transfers.
    }

    /// <summary>
    /// Which framebuffer card(s) a <see cref="Sun3Machine"/> has on its OBMEM
    /// bus. Port of the legacy <c>Sun3MachineConfig</c> flags
    /// <c>HasMonoDisplay</c> / <c>HasColorDisplay</c> / <c>HasCgSixDisplay</c>
    /// as the legacy display switch set them.
    /// </summary>
    public enum Sun3DisplayMode
    {
        /// <summary>bwtwo monochrome only (legacy mono=true, color=false). The default.</summary>
        BwTwo = 0,

        /// <summary>CG4 Type B colour card in the P4 slot instead of the bwtwo (legacy mono=false, color=true).</summary>
        CgFour = 1,

        /// <summary>CG6 (GX) colour card in the P4 slot instead of the bwtwo (legacy cgsix=true).</summary>
        CgSix = 2,

        /// <summary>No framebuffer (legacy mono=false, color=false): serial console.</summary>
        None = 4,
    }
}
