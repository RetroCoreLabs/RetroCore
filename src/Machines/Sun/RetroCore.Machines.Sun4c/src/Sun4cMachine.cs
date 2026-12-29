//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Numerics;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Cpu;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Printing;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Abstractions.Storage;
using RetroCore.Adapters.Console.Zilog;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Amd;
using RetroCore.Chips.Intel.Floppy;
using RetroCore.Chips.Mostek;
using RetroCore.Chips.Sun;
using RetroCore.Chips.Sun.Ethernet;
using RetroCore.Chips.Sun.SCSI;
using RetroCore.Chips.Zilog.SCC.Z8530;
using RetroCore.Common;
using RetroCore.CPU.Base;
using RetroCore.CPU.SPARC;
using RetroCore.Devices.SCSI;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Console;
using RetroCore.Machines.Base.Scheduler;
using RetroCore.SystemBus;

namespace RetroCore.Machines.Sun4c
{
    /// <summary>
    /// Sun-4c family workstation emulator. Single <see cref="MachineAttribute"/>
    /// class covers all seven SPARCstation variants (SS1, SS1+, SS2, IPC, IPX,
    /// ELC, SLC) via a constructor <c>configId</c>. Per the enum-variant
    /// pattern documented in
    /// <c>src/docs/architecture/sun4c-machine-port-briefing.md</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Written against <c>src/docs/architecture/sun4c-hardware-spec.md</c>
    /// (cited "spec §N"); the plan and what is still missing are in the package
    /// <c>TODO.md</c>.
    /// </para>
    /// <para>
    /// How the machine is put together:
    ///  - The <see cref="Sun4cMMU"/> is the CPU's translator at all times. In boot state
    ///    it sends supervisor instruction fetches to the EPROM; every other access goes
    ///    through the maps (spec §4).
    ///  - Physical memory is four spaces, one per PTE type: OBMEM (type 0) holds RAM,
    ///    OBIO (type 1) holds every on-board device at its real physical address
    ///    (spec §5), and types 2 / 3 (VMEbus) are empty, as on every Sun-4c.
    ///  - A cycle nobody answers times out (spec §5): a CPU read, or a write to type
    ///    2 / 3, gives a precise access trap with SER / SEVAR set; a buffered write
    ///    (type 0 / 1) sets ASER / ASEVAR and level 15 and does not trap; an empty RAM
    ///    set inside the 64 MB RAM range is a hole (reads all ones, writes lost, no
    ///    error, spec §9).
    ///  - DVMA (the ESP DMA) goes through the MMU in context 0 (spec §10).
    /// </para>
    /// </remarks>
    // The base class is the SPARCstation 2 catalogue entry (its parameterless constructor
    // builds "ss2"). The other models are thin sealed subclasses in Sun4cVariants.cs, each
    // with its own [Machine] and [MachineRom], because both attributes are not inherited.
    [Machine(
        // The Sun abort key, shown in a host's window title (text kept beside the key mapping).
        KeyHints = new[] { RetroCore.Chips.Sun.SunKeyboardMapper.AbortKeyHint },
        // F11 is the Sun L1 (Stop) key: a host window gives it to the machine and keeps it off full screen.
        ClaimedHostKeys = new[] { RetroCore.Abstractions.Input.HostKey.F11 },
        CpuClockHz = 40_000_000,
        FolderName = "Sun4c",
        WindowTitle = "SPARCstation 2 Emulator",
        Description = "Sun SPARCstation 2 (4/75), Sun-4c: 40 MHz SPARC, Sun-4c MMU, 32 MB RAM, CG3 colour frame buffer, ESP SCSI, Z8530 serial with Sun keyboard and mouse. SunOS 4.1.4 installs from its CD and starts from its disk to a login. The first start with empty settings tries the network: press Stop-A, type n, then setenv diag-switch? false once.",
        Id = "sun4c",
        DisplayName = "Sun SPARCstation 2",
        Family = "SPARC",
        Vendor = "Sun Microsystems",
        ScreenWidth = 1152,
        ScreenHeight = 900,
        XFactor = 1,
        YFactor = 1,
        Tags = new[] { "sun", "sun-4c", "sparc", "v7", "v8", "workstation", "sparcstation" },
        // Mouse Systems 5-byte serial mouse on SCC0 channel B (see _mouse).
        Mouse = MouseType.SunMouseSystems)]
    [MediaDirectory(MachineMediaType.HardDisks, "HardDisks", "Sun-4c SCSI disk images")]
    [MediaDirectory(MachineMediaType.OpticalDisks, "CD", "Sun-4c SCSI CD-ROM images (.iso)")]
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "Sun-4c PROM images")]
    [MachineRom("prom", Required = true,
        Description = "SPARCstation 2 boot PROM (256 KB).",
        Files = new[] { "ss2-29.rom" })]
    // Host-cursor visibility, the same option the Sun-3 and the Macintosh offer (name and parsing
    // shared through AbsolutePointerOptions). The PROM and a text console draw no pointer; SunView
    // and OpenWindows draw their own, driven by the relative serial mouse, so the user turns the
    // Windows arrow off for them. [MachineOption] is inherited, so every model offers it.
    [MachineOption(Name = AbsolutePointerOptions.HostCursor, Kind = MachineOptionKind.Bool, Default = "true", RequiresReset = false,
        Description = "Keep the Windows mouse cursor visible over the Sun screen. Turn OFF when running SunView or OpenWindows, which draw their own arrow: the host hides its cursor over the display, and the first click holds the mouse for the machine (Ctrl+Alt+G gives it back).")]
    // The framebuffer card in SBus slot 1. Empty keeps the model's own card (Sun4cMachineConfig
    // DefaultDisplay). A card's FCode PROM is what lets the boot PROM recognise it and draw on
    // it; docs/PROM-IMAGES.md lists them (the cgthree and the TurboGX+).
    [MachineOption(Name = "display", Default = "",
        Values = "cgthree|cgsix|bwtwo",
        ValueDescriptions =
            "cgthree=8-bit colour card, 1152x900. Draws the boot screen when sunw,501-1415.bin is in Machines\\Sun4c\\ROMs." +
            "|cgsix=TurboGX+ accelerated 8-bit colour card, 1152x900. Draws the boot screen when sunw,501-2253.bin is in Machines\\Sun4c\\ROMs." +
            "|bwtwo=Black-and-white card, 1152x900. No card PROM is known, so the boot PROM does not draw on it; the IPC has one on its board and draws on that.",
        Description = "Framebuffer card in SBus slot 1. Empty keeps the model's own card. The boot PROM draws only on a card whose FCode PROM is present; otherwise it reports \"Unknown device in Sbus slot#1\" and uses ttya.")]
    // Host networking for the "le" LANCE, the same two options the Sun-3 and the RISC-V machine
    // offer, read and applied by the shared HostNetworkOptions / EthernetManager code so a value
    // means the same on every machine. In an .ini startup script the net.* commands do the same
    // at run time (net.devices, net.pcap NUMBER, net.off, net.status).
    [MachineOption(Tab = MachineOptionTab.Ports, Name = RetroCore.Machines.Base.Network.HostNetworkOptions.Net, Default = "none",
        Values = RetroCore.Machines.Base.Network.HostNetworkOptions.NetValues,
        RequiresReset = false,
        Description = "Host networking for the 'le' Ethernet (AMD Am7990 LANCE): none = no wire (transmits dropped); pcap = bridge a real host adapter (needs a pcap driver; pick the adapter with net-device)."
            + RetroCore.Machines.Base.Network.HostNetworkOptions.PcapHelp)]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = RetroCore.Machines.Base.Network.HostNetworkOptions.NetDevice, Default = "",
        RequiresReset = false,
        DynamicValues = "ethernet-adapters",
        Description = "When net=pcap, the host adapter to bind to — pick from the live list the host provides (its real network adapters); empty binds the first available adapter.")]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = RetroCore.Machines.Base.Network.HostNetworkOptions.NetForward, Default = "",
        Repeatable = true, Kind = MachineOptionKind.PortForwards, RequiresReset = false,
        ValueCheck = typeof(RetroCore.Machines.Base.Network.PortForwardRuleCheck),
        Description = RetroCore.Machines.Base.Network.HostNetworkOptions.NetForwardHelp)]
    // What serial port B (ttyb) is connected to: a terminal tab or a serial printer. SPARCstation 1
    // Programmer's Model (June 1989), section 4.2.1.2 "Serial Ports": the serial ports UART is a
    // Z8530, identical to the keyboard/mouse one, with Serial Port B control and data at
    // 0xF1000000 and 0xF1000002.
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
    public class Sun4cMachine : MachineBase, IGraphicsMachine, IConsoleHost, IConfigurableMachine, IInputMachine, IPointerInputMachine, IHostCursorMachine, IDeferredRomMachine, ISparcMemoryPath,
        IPrinterMachine, IPrinterPortMachine, IDisposable
    {
        // ── OBIO (type 1) physical addresses, spec §5 (S4 Chip Set PDF p17-23) ──
        // Type 1 addresses are written with PA31:28 as ones, as the documents do and
        // as Sun4cMMU returns them.
        private const uint Sun4cScc0Base = 0xF000_0000;    // Keyboard / mouse SCC
        private const uint Sun4cScc1Base = 0xF100_0000;    // Serial SCC (ttya / ttyb)
        private const uint Sun4cClockBase = 0xF200_0000;   // MK48T02 NVRAM + TOD
        private const uint Sun4cCounterBase = 0xF300_0000; // Counter / timers
        private const uint Sun4cParityBase = 0xF400_0000;  // Memory error (parity) register (PDF p20)
        private const uint Sun4cIntRegBase = 0xF500_0000;  // Interrupt register
        private const uint Sun4cPromBase = 0xF600_0000;    // EPROM; PA23:12 ignored, address from VA (PDF p21)
        private const uint Sun4cAudioBase = 0xF720_1000;   // AMD 79C30A, +0..+7, byte access (Programmer's Model 4.2.1.9)
        private const uint Sun4cFdcBase = 0xF720_0000;     // Intel 82072 floppy controller, +0 MSR / DSR, +1 FIFO (PDF p21)

        // The floppy select covers a page: the S4-MMU chip, which selects and acknowledges the
        // on-board devices, has only PA[27:12] and io_a[3:0] to do it with (S4 Chip Set, S4-MMU
        // 7/19/88, page 17, Class-1 signals). SunOS 4.1.4 reads 0xF7200002 while it looks for the
        // controller's model, and a time-out there is a panic. That io_a[3:0] plays no part is
        // inferred from that.
        private const uint Sun4cFdcWindowBytes = 0x1000;
        private const uint Sun4cAuxioBase = 0xF740_0003;   // Auxiliary I/O register

        // The IDPROM is NVRAM bytes 0x7D8-0x7F7, below the clock registers at 0x7F8 (spec §8, CS p19-20).
        private const int Sun4cIdpromOffset = 0x7D8;
        private const int Sun4cIdpromLength = 32;

        // Both SCCs run from the S4-Clock chip's SCLK4 output (S4 Chip Set, S4-Clock page 8).
        private const double SccClockHz = 4_915_200.0;

        // Sun keyboard protocol, SPARC Keyboard Specification Version 1 (SPARC International,
        // 1999), section 3.2.2 and 3.2.3: the commands from the system and the keyboard's answers.
        private const byte SunKbdCmdReset = 0x01;
        private const byte SunKbdCmdBellOn = 0x02;
        private const byte SunKbdCmdBellOff = 0x03;
        private const byte SunKbdCmdClickOn = 0x0A;
        private const byte SunKbdCmdClickOff = 0x0B;
        private const byte SunKbdCmdLed = 0x0E;
        private const byte SunKbdCmdLayout = 0x0F;
        private const byte SunKbdReplyResetAck = 0xFF;
        private const byte SunKbdReplyType4 = 0x04;
        private const byte SunKbdReplyIdle = 0x7F;
        private const byte SunKbdReplyLayout = 0xFE;

        // The layout switch setting the keyboard reports: all switches off is UNITED STATES
        // (SPARC Keyboard Specification, Table 3).
        private const byte SunKbdLayoutUnitedStates = 0x00;

        // The mouse sends a 5-byte packet at 1200 baud, about 24 packets a second.
        private const double SunMousePacketsPerSecond = 24.0;

        // The host storage slot for the ESP's SCSI targets, the name every Sun machine uses for
        // its first SCSI controller.
        private const string ScsiControllerId = "scsi0";

        // SBus slot 0 is on-board (PDF p22-23): ID word, DMA, ESP SCSI, LANCE.
        private const uint Sun4cSbusSlot0Base = 0xF800_0000;
        private const uint Sun4cSlot0IdWord = 0xFE81_0101;  // "+0x000000 ID (0xFE810101)"
        private const uint Sun4cEspDmaBase = 0xF840_0000;   // DMA registers
        private const uint Sun4cEspRegBase = 0xF880_0000;   // NCR 53C90 ESP, registers every 4 bytes
        private const uint Sun4cEspRegLen = 0x40;           // 16 regs × 4-byte stride
        private const uint Sun4cLanceBase = 0xF8C0_0000;    // Am7990 LANCE, +0 RDP, +2 RAP, halfword access (Programmer's Model 4.2.2.1.3)
        private const uint Sun4cLanceRegLen = 4;

        // The LANCE puts out 24 address bits; the top 8 VA bits of its DVMA cycles are all ones (spec §10).
        private const uint Sun4cLanceDvmaHigh = 0xFF00_0000;

        // The framebuffer is an SBus card. It sits in slot 1 here; a card's slot is
        // the owner's choice, the PROM probes every slot. SunSbusFramebuffer has the layout of each
        // card with its source.
        private const uint Sun4cSbusSlot1Base = 0xFA00_0000;

        // SBus slot 3, where the IPX has its GX and the IPC its bwtwo on the board
        // (Sun4cMachineConfig.DisplayOnBoard).
        // The IPX boot PROM drives the THC at slot 3 + 0x301000, the same offset as the TurboGX+
        // card, so the on-board GX uses the same cgsix layout at this slot.
        private const uint Sun4cSbusSlot3Base = 0xFE00_0000;
        private const string OnboardDisplayDeviceName = "On-board display";
        private const string OnboardDisplayVramDeviceName = "On-board display VRAM";

        // Names the bus knows the slot 1 card by, so a card swap can take the old one off again.
        private const string DisplayDeviceName = "Display";
        private const string DisplayVramDeviceName = "Display VRAM";
        private const string CardPromDeviceName = "SBus slot 1 card PROM";

        // The display option as it arrives in ConfigureFromArgs (the Sun-3 option's form).
        private const string DisplayOptionPrefix = "--display=";

        // Card PROM files, looked for in the machine's media folder (docs/PROM-IMAGES.md says where
        // they come from): 501-1415 is the cgthree, 501-2253 the TurboGX+. No bwtwo card PROM is on
        // disk, so that card stays without one.
        private static readonly string[] s_cgThreeCardPromFiles = { "sunw,501-1415.bin" };
        private static readonly string[] s_cgSixCardPromFiles = { "sunw,501-2253.bin" };

        // What a host says when the card has no PROM.
        private const string NoCgThreeProm = "The cgthree card has no ROM: sunw,501-1415.bin is not in the ROMs folder.";
        private const string NoCgSixProm = "The TurboGX+ card has no ROM: sunw,501-2253.bin is not in the ROMs folder.";

        // RAM decode (spec §9, PDF p17-18): PA26:25 = 0 or 1 selects a controller, so
        // 0x00000000-0x03FFFFFF is the RAM range; a set with no SIMMs there is a hole.
        private const uint Sun4cRamRangeEnd = 0x03FF_FFFF;

        // ASIs (spec §1, PDF p10).
        private const int AsiControl = 0x02;
        private const int AsiSegmentMap = 0x03;
        private const int AsiPageMap = 0x04;
        private const int AsiUserInstruction = 0x08;
        private const int AsiSupervisorInstruction = 0x09;
        private const int AsiSupervisorData = 0x0B;
        private const int AsiFlushSegment = 0x0C;
        private const int AsiFlushPage = 0x0D;
        private const int AsiFlushContext = 0x0E;
        // The SPARCstation 2 and IPX cache chip's flushes of 4 KB at once; no function on the
        // others (Programmer's Model, ASI table).
        private const int AsiHardwareFlushSegment = 0x05;
        private const int AsiHardwareFlushPage = 0x06;
        private const int AsiHardwareFlushContext = 0x07;
        private const int AsiHardwareFlushAny = 0x0F;

        private readonly Sun4cMachineConfig _config;
        private readonly SPARCCpu _cpu;
        private readonly SystemBus.SystemBus _bus;
        private readonly Sun4cMMU _mmu;

        /// <summary>
        /// Control-space address bits that pick a bus error register: 0xF on the S4 (four
        /// registers), 0x1F where the async error data registers are present.
        /// </summary>
        private readonly uint _errorRegisterOffsetMask;
        private readonly Mostek48T02 _nvram;
        private readonly Sun4cInterruptRegister _intReg;
        private readonly Sun4cSystemEnable _systemEnable;

        // Software wrote ENA_RESET; the reset is done once that store has finished (Step).
        private bool _softwareResetPending;
        private readonly Sun4cCacheArrays _cache;
        private readonly Sun4cAuxIO _auxio;
        private readonly Sun4cCounterTimer _counterTimer;
        private readonly Sun4cParityRegister _parity;

        /// <summary>
        /// Main RAM through its parity bits; the bus reaches it only while <see cref="_parityRouted"/>.
        /// </summary>
        private readonly Sun4cParityMemory _parityMemory;

        /// <summary>
        /// <c>true</c> while main RAM's fast range is removed, so every access goes through
        /// <see cref="_parityMemory"/>.
        /// </summary>
        private bool _parityRouted;
        private readonly Intel82072 _fdc;
        private readonly Am79C30A? _audio;
        private readonly SunLance? _lance;

        /// <summary>
        /// Backing byte[] for main RAM (OBMEM space).
        /// </summary>
        private readonly byte[] _ramData;

        /// <summary>
        /// Backing byte[] for the EPROM image (OBIO space at 0xF6000000), 0xFF where no image byte was given.
        /// </summary>
        private readonly byte[] _promData;

        /// <summary>
        /// The EPROM on the 8-bit I/O data bus; counts the byte cycles the CPU runs on it.
        /// </summary>
        private readonly Sun4cEprom _eprom;

        /// <summary>
        /// CPU clocks one EPROM byte cycle holds the CPU for (MHOLD), or 0 where the model's bus
        /// clock is not documented (<see cref="Sun4cMachineConfig.SbusClockHz"/>).
        /// </summary>
        private readonly int _epromByteCycleCpuClocks;

        /// <summary>
        /// NCR 53C90 ESP board + DMA gate array. Null on diskless variants (SLC, ELC).
        /// </summary>
        private readonly SunESPBoard? _espBoard;

        /// <summary>
        /// The framebuffer on the board at SBus slot 3 (<see cref="Sun4cMachineConfig.DisplayOnBoard"/>),
        /// or null on a model without one.
        /// </summary>
        private readonly SunSbusFramebuffer? _onboardDisplay;

        /// <summary>
        /// The framebuffer card in SBus slot 1 — the model's <see cref="Sun4cMachineConfig.DefaultDisplay"/> until the
        /// <c>display</c> option fits another card. Null when <c>Sun4cDisplayType.None</c>.
        /// </summary>
        private SunSbusFramebuffer? _displayCard;

        /// <summary>
        /// Which card <see cref="_displayCard"/> is.
        /// </summary>
        private Sun4cDisplayType _displayType;

        /// <summary>
        /// The machine's media folder, kept from <see cref="TryLoadRomFromDirectory"/> so a card fitted
        /// later can find its card PROM. Null until the host hands one over.
        /// </summary>
        private string? _romsRoot;

        /// <summary>
        /// Console SCC at OBIO <c>0xF1000000</c> — sun4c convention: SCC1 carries the serial-console pair (ttya / ttyb).
        /// </summary>
        private readonly Z8530SCC _sccConsole;

        /// <summary>
        /// Keyboard / mouse SCC at OBIO <c>0xF0000000</c> — sun4c convention: SCC0 carries Sun-Type-4 keyboard on channel A and the Sun shape-mouse on channel B.
        /// </summary>
        private readonly Z8530SCC _sccKeyboard;

        /// <summary>
        /// Latched IRQ state of <see cref="_sccConsole"/> — combined with the keyboard SCC into one SCC-pending bit on the interrupt aggregator.
        /// </summary>
        private bool _sccConsoleIrq;

        /// <summary>
        /// Latched IRQ state of <see cref="_sccKeyboard"/>.
        /// </summary>
        private bool _sccKeyboardIrq;

        /// <summary>
        /// <c>true</c> while a DVMA cycle is on the bus, so a timeout is reported as a DVMA error and never as a CPU trap.
        /// </summary>
        private bool _dvmaActive;

        /// <summary>
        /// Set by <see cref="OnUnmappedAccess"/> when nobody answered the DVMA cycle in progress, so
        /// the DMA callback reports a memory error to the DMA chip (S4-DMA spec section 5.3: a memory
        /// exception sets ERR_PEND and stops DMA activity).
        /// </summary>
        private bool _dvmaTimedOut;

        /// <summary>
        /// <c>true</c> while the cache reads a line from memory, so the parity path sizes each read
        /// as a word and a bus timeout in the middle of a fill fails loudly.
        /// </summary>
        private bool _fillInProgress;

        /// <summary>
        /// The words of the line being filled, in line order; one line is at most 32 bytes.
        /// </summary>
        private readonly uint[] _fillWords = new uint[8];

        /// <summary>
        /// <c>false</c> on a model whose cache line size is not known (<see cref="Sun4cMachineConfig.CacheLineBytes"/> 0).
        /// </summary>
        private readonly bool _cacheGeometryKnown;

        /// <summary>
        /// The Sun keyboard on SCC0 channel A: which keys are down, and the bytes it sends.
        /// </summary>
        private readonly SunKeyboardKeys _keys;

        /// <summary>
        /// The Mouse Systems serial mouse on SCC0 channel B.
        /// </summary>
        private readonly SunSerialMouse _mouse;

        /// <summary>
        /// SCC1 channel A as a console port: the PROM's console when no keyboard and screen are in use.
        /// </summary>
        private readonly Z8530ChannelConsole _ttya;

        /// <summary>
        /// SCC1 channel B as a console port.
        /// </summary>
        private readonly Z8530ChannelConsole _ttyb;

        // The ttyb setting (terminal or serial printer) and the printer on it.
        private readonly Z8530PrinterPorts _serialPrinters;

        private readonly IMachineConsole[] _consoles;

        /// <summary>
        /// <c>true</c> once a real PROM image is in the EPROM, from the constructor or from
        /// <see cref="TryLoadRomFromDirectory"/>.
        /// </summary>
        private bool _promLoaded;

        /// <summary>
        /// Backing field for <see cref="ShowHostCursor"/>; set by the <c>host-cursor</c> option.
        /// </summary>
        private bool _showHostCursor = true;

        /// <summary>
        /// <c>true</c> after the LED command (0x0E): the next byte the machine sends is the LED
        /// status byte, not a command.
        /// </summary>
        private bool _kbdAwaitingLedStatus;

        /// <summary>
        /// Default ctor builds an SS2 — the variant the legacy emulator reaches <c>post_main_init</c> on.
        /// </summary>
        public Sun4cMachine() : this("ss2") { }

        /// <summary>
        /// Construct a Sun-4c machine for one of the seven within-family configIds. Throws <see cref="ArgumentException"/> on unknown or Sun-4m ids.
        /// </summary>
        /// <param name="configId">
        /// One of <c>ss1</c>, <c>ss1+</c>, <c>ss2</c>, <c>ipc</c>, <c>ipx</c>, <c>elc</c>, <c>slc</c> (or the legacy <c>4/NN</c> aliases).
        /// </param>
        public Sun4cMachine(string configId)
            : this(Sun4cMachineConfig.ForVariant(Sun4cMachineConfig.ParseConfigId(configId)), promImage: null)
        {
        }

        /// <summary>
        /// Construct a Sun-4c machine with a pre-loaded PROM image. Bytes
        /// from <paramref name="promImage"/> are copied into the machine's
        /// PROM region at <c>0xF6000000</c>; any tail beyond the supplied
        /// bytes stays at <c>0xFF</c>. The image is length-clipped to
        /// <see cref="Sun4cMachineConfig.PromSize"/>.
        /// </summary>
        /// <param name="configId">
        /// Sun-4c variant id.
        /// </param>
        /// <param name="promImage">
        /// PROM byte array. Pass an empty array to keep the placeholder.
        /// </param>
        public Sun4cMachine(string configId, byte[] promImage)
            : this(Sun4cMachineConfig.ForVariant(Sun4cMachineConfig.ParseConfigId(configId)), promImage)
        {
        }

        private Sun4cMachine(Sun4cMachineConfig config, byte[]? promImage)
            : this(config, BuildBundle(config, promImage))
        {
        }

        private Sun4cMachine(Sun4cMachineConfig config, Sun4cBootBundle bundle)
            : base(bundle.Bus, bundle.Cpu)
        {
            _config = config;
            _cpu = bundle.Cpu;
            _bus = bundle.Bus;
            _ramData = bundle.RamData;
            _promData = bundle.PromData;
            _eprom = bundle.Eprom;
            _epromByteCycleCpuClocks = EpromByteCycleCpuClocks(config);
            _espBoard = bundle.Esp;
            _displayCard = bundle.DisplayCard;
            _displayType = bundle.DisplayCard != null ? config.DefaultDisplay : Sun4cDisplayType.None;
            _onboardDisplay = bundle.OnboardDisplay;
            _sccConsole = bundle.SccConsole;
            _sccKeyboard = bundle.SccKeyboard;
            _nvram = bundle.Nvram;
            _intReg = bundle.IntReg;
            _auxio = bundle.AuxIo;
            _counterTimer = bundle.CounterTimer;
            _parity = bundle.Parity;
            _fdc = bundle.Fdc;
            _audio = bundle.Audio;
            _lance = bundle.Lance;
            _promLoaded = bundle.PromLoaded;

            // ── Keyboard, mouse and serial consoles ──────────────────────
            // SCC0 channel A is the keyboard and channel B the mouse; SCC1 channels A and B are
            // ttya and ttyb (PDF p17-18). MachineBase keeps a history of each console port, so a
            // console window opened after the boot still shows the PROM's output.
            _keys = new SunKeyboardKeys(_sccKeyboard);
            _mouse = new SunSerialMouse(_sccKeyboard, "SUNMOUSE");
            _ttya = new Z8530ChannelConsole(_sccConsole, channelA: true, "ttya", ConsoleKind.Serial);
            _ttyb = new Z8530ChannelConsole(_sccConsole, channelA: false, "ttyb", ConsoleKind.Serial);
            _consoles = new IMachineConsole[] { _ttya, _ttyb };
            // A terminal on shared ttyb drives CTS only here. NOT VERIFIED for the Sun-4c models: no
            // SPARCstation 1/1+/2/IPC/IPX document with the terminal cable was found (2026-11-22;
            // the IPX field service manual lists DCD and CTS on its 8-pin port but no cable). CTS
            // is the one input both documented Sun cables drive (Sun-3/60: CTS; SPARCstation 10:
            // CTS and DCD).
            // SCC clock 4.9152 MHz from the S4-Clock chip's SCLK4 (S4 Chip Set, 960-1043-03, January
            // 1990: the crystal is 19.6608 MHz and SCLK4 drives the SCC at 4.9152 MHz). A modem on
            // ttyb: its clear to send reaches the SCC's CTS and its carrier the SCC's DCD. The
            // SPARCstation IPX Field Service Manual (800-5774-10), Appendix E, Table E-11 "serial
            // port (ttya/ttyb) pins": pin 2 CTS/TRxC, pin 7 DCD, two separate lines. NOT VERIFIED
            // for the SPARCstation 1, 1+ and 2 (DB-25 ports): the Field Engineer Handbook Vol II
            // (800-4247-02, December 1990), page COMM-2, gives a 25-pin "CPU RS-232/RS-423" port
            // with CTS on pin 5 and DCD on pin 8 as separate lines, the same wiring, but the table
            // names no model (BUGS.md).
            _serialPrinters = new Z8530PrinterPorts(CharacterDevices, RetroCore.Adapters.Console.Zilog.Z8530PrinterHandshake.Cts,
                new RetroCore.Adapters.Console.Zilog.Z8530ModemCable(
                    RetroCore.Adapters.Console.Zilog.Z8530ModemSignal.ClearToSend, RetroCore.Adapters.Console.Zilog.Z8530ModemSignal.CarrierDetect,
                    4_915_200.0, 0, () => (DeviceScheduler ?? throw new InvalidOperationException("The machine has no scheduler yet, so the modem has no time.")).CurrentTime.Nanoseconds) { Network = base.Ethernet },
                _ttyb);
            _sccKeyboard.OnChannelATransmit += OnKeyboardCommand;

            _systemEnable = new Sun4cSystemEnable();
            _mmu = new Sun4cMMU(contexts: config.ContextCount, pmegs: config.PmegCount, promSize: config.PromSize);
            _bus.RegisterChip(_mmu, _mmu.Name);
            _mmu.ErrorRegisters.AsyncDataRegistersPresent = config.HasAsyncErrorDataRegisters;
            // A model whose line size is not known gets the SPARCstation 1 shape, which is never
            // used: turning its cache on or touching its tags or data throws (ThrowIfCacheUnknown).
            _cacheGeometryKnown = config.CacheLineBytes != 0;
            _cache = new Sun4cCacheArrays(
                config.CacheTagContexts, _cacheGeometryKnown ? config.CacheLineBytes : 16, config.CacheRules);
            // The S4's four error registers decode A3:2; the SS2 and IPX cache chip adds two more
            // above them, so A4 decodes too (Sun4cMachineConfig.HasAsyncErrorDataRegisters).
            _errorRegisterOffsetMask = config.HasAsyncErrorDataRegisters ? 0x1Fu : 0xFu;

            // ── Main RAM parity ──────────────────────────────────────────
            // Main RAM is fast memory. While a parity test runs (T set) or a byte holds inverse
            // parity, the fast range is taken out and every access goes through the parity path,
            // which sits behind it in the same space (Sun4cParityMemory).
            _parityMemory = new Sun4cParityMemory(_ramData, _parity, CpuAccessBytes, OnParityError);
            _bus.GetSpace((int)Sun4cMemorySpace.OBMEM)!.SlowMapper.InstallDevice(_parityMemory, _parityMemory.Name);
            _parity.OnParityControlChanged += OnParityControlChanged;

            // ── SCSI interrupt aggregation ───────────────────────────────
            // ESP IRQ pin (level-triggered, asserted while the controller
            // has pending work) drives the sun4c IPL 3 SCSI slot via the
            // interrupt register.
            if (_espBoard != null)
            {
                _espBoard.OnInterrupt += asserted => _intReg.SetScsiPending(asserted);
                // DVMA through the MMU (spec §10). Bound once, here, because it needs the MMU.
                _espBoard.DmaRead = DvmaReadByte;
                _espBoard.DmaWrite = DvmaWriteByte;

                // The ESP is the block-device controller for the SCSI disks: the host's storage
                // slot "scsi0" mounts an image on a target, the same as on the other Sun machines.
                _espBoard.ControllerId = ScsiControllerId;
                AddController(ScsiControllerId, _espBoard);
                RegisterScsiStorageSlot(_espBoard);
                DebugBuses.Register("SCSI", BusKind.Scsi, _espBoard.Bus);   // discoverable by the bus-debug UI / tests
            }

            // ── SCC interrupt aggregation ────────────────────────────────
            // Both Z8530s share the single IPL 12 "SCC pending" slot in the
            // sun4c interrupt register. Latch each chip's IRQ state locally
            // and re-derive the OR each time either chip transitions.
            _sccConsole.OnInterruptChanged += asserted =>
            {
                _sccConsoleIrq = asserted;
                _intReg.SetSccPending(_sccConsoleIrq || _sccKeyboardIrq);
            };
            _sccKeyboard.OnInterruptChanged += asserted =>
            {
                _sccKeyboardIrq = asserted;
                _intReg.SetSccPending(_sccConsoleIrq || _sccKeyboardIrq);
            };

            // ── Floppy controller ────────────────────────────────────────
            // The 82072's INT pin is interrupt level 11 (CS p27). No floppy drive is modelled,
            // so DriveResolver stays unset and the controller sees every drive line inactive,
            // as on a machine with the drive cable unplugged (TODO.md step 4). AUXIO's
            // drive-select and terminal-count lines therefore reach nothing: drive select only
            // matters to a drive, and TC only to data transfers, which the chip does not run yet.
            _fdc.OnInterruptChanged += asserted => _intReg.SetFloppyPending(asserted);

            // The 79C30A's INT is IRQ 13 of the MMU, interrupt level 13 (Programmer's Model 4.2.1.9).
            if (_audio != null)
            {
                _audio.OnInterruptChanged += asserted => _intReg.SetAudioPending(asserted);
            }

            ConnectFramebuffer(_displayCard);
            ConnectFramebuffer(_onboardDisplay);

            // The LANCE is Ethernet, interrupt level 5 (spec §6). Its DVMA goes through the MMU
            // in context 0 like the ESP's, with the top 8 VA bits all ones (spec §10).
            if (_lance != null)
            {
                _lance.OnInterrupt += asserted => _intReg.SetEthernetPending(asserted);
                _lance.Chip.DmaIn = LanceDvmaRead;
                _lance.Chip.DmaOut = LanceDvmaWrite;

                // Register the "le" LANCE with the machine's EthernetManager so its frames go over
                // whatever host network is attached (default: none, transmits dropped), the same as
                // the Sun-3. The adapter turns the chip's transmit event and receive queue into the
                // standard controller shape; the chip itself is untouched.
                Ethernet.Register(new Am7990EthernetController("le", _lance.Chip));
            }

            // ── Device scheduler ─────────────────────────────────────────
            // One scheduler tick per CPU clock. Run and Step advance it by the cycles each
            // instruction returns, which follow the variant's integer unit (CpuTiming), plus the
            // EPROM's byte cycles while the cache is off (TakeEpromWaitClocks). Other memory
            // wait states are not added yet (Nuget/BUGS.md). The 82072's polling interrupt and
            // step pulses, and the counter/timers, run on that time.
            // The host paces the machine by this clock; the [Machine] line gives one model's only.
            CpuClockHz = config.CpuClockHz;
            EnableDeviceScheduler(config.CpuClockHz);
            RegisterDeviceByFrequency(_fdc, config.CpuClockHz, "Intel 82072 floppy controller");
            if (_lance != null)
            {
                // A tick takes received frames and serves a transmit demand; the chip's own bus
                // timing is not modelled. It ticks at the clock the Am7990 declares (the Sun
                // wrapper declares none; it clocks the chip inside it).
                RegisterDeviceByFrequency(_lance, ((IChip)_lance.Chip).GetChipMetadata()!.Frequency, "AMD Am7990 LANCE");
            }

            // Counter/timers: counter 0 on level 10, counter 1 on level 14 (spec §6-§7, CS p27).
            // Ticked every CPU clock: the chip counts emulated microseconds, and a tick also
            // ends an instruction's word access (ticks run after the instruction; a word reaches the chip as four bytes).
            _counterTimer.OnLevel10Changed += asserted => _intReg.SetCounter10Pending(asserted);
            _counterTimer.OnLevel14Changed += asserted => _intReg.SetCounter14Pending(asserted);
            RegisterDeviceByFrequency(_counterTimer, config.CpuClockHz, "Counter/timers");
            // The MK48T02's counter chain moves once a second of emulated time.
            RegisterDeviceByFrequency(_nvram, Mostek48T02.UpdateRateHz, "MK48T02 time-of-day clock");

            // Both Z8530s are clocked by the S4-Clock chip's SCLK4 output, 4.9152 MHz from a
            // 19.6608 MHz crystal (S4 Chip Set, S4-Clock page 8). One tick is one SCC clock.
            RegisterDeviceByFrequency(_sccConsole, SccClockHz, "Z8530 SCC1 serial ports");
            RegisterDeviceByFrequency(_sccKeyboard, SccClockHz, "Z8530 SCC0 keyboard/mouse");
            RegisterDeviceByFrequency(_mouse, SunMousePacketsPerSecond, "Sun serial mouse (SCC0 channel B, 1200 baud)");

            // The ESP SCSI board, ticked at the CPU clock, the clock BuildBundle also gives the chip.
            // Its clock is not in the S4 Chip Set
            // document. The SS1+ PROM programs the ESP's clock conversion factor (register 9) to 5
            // and its select timeout (register 5) to 0x93 (measured 2026-10-29, the SS1+ reset boot
            // dump). Factor 5 matches the 25 MHz SS1+ system clock if the factor is the input clock
            // in 5 MHz steps; that reading of the factor is from memory of the NCR 53C90 data sheet,
            // which is not on disk, so it is NOT verified. Without a tick the PROM's bus reset
            // never completes and it reports "The SCSI bus is hung".
            if (_espBoard != null)
            {
                RegisterDeviceByFrequency(_espBoard, _espBoard.ClockHz, "ESP SCSI board");
            }

            // The framebuffer ticks once per vertical sync, at its 66 Hz refresh (the nominal rate
            // the bwtwo, cgthree and cgsix chips declare). Each tick sets the chip's new-frame
            // latch, and the host publishes a frame only when that latch is set. Without this the
            // host showed NO frame at all, while the machine ran 356 million instructions
            // (measured 2026-10-29 through the Avalonia host, Sun4c_DrawsThroughTheAvaloniaHost).
            // The scheduler ticks a forwarder rather than the chip, because the display option can
            // swap the card after construction and the scheduler has no way to drop a device.
            // The forwarder ticks the on-board framebuffer too, when the model has one.
            if (_displayCard != null || _onboardDisplay != null)
            {
                RegisterDeviceByFrequency(new FramebufferVsync(this), 66.0, "Framebuffer (66 Hz vertical sync)");
            }

            // Seed the IDPROM into NVRAM 0x7D8 so the PROM can read its machine type and MAC.
            SeedIdprom();

            // The MK48T02 is battery backed: what the PROM keeps in it (its settings) is still there
            // at the next power-on. One file per model, as the models share the Sun4c folder.
            _nvram.NvramId = config.ConfigId + "-mk48t02";
            RegisterNonVolatileMemory(_nvram);
            LoadNonVolatileMemory();

            // Use SPARCCpu.RaiseInterrupt / ClearInterrupt rather than
            // setting PendingInterruptLevel directly: RaiseInterrupt also
            // sets the SPC_INTERRUPT bit in CpuState.SpcFlags, which is
            // the gate SPARCCpu.ExecuteOne checks before consulting the
            // PIL / ET / PendingInterruptLevel state. Without that bit,
            // the level is recorded but the trap never fires — which is
            // exactly the bug that surfaced when PROM's wait-for-IRQ
            // spin loop at 0xFFEC1124 never woke up.
            _intReg.OnIplChanged += ipl =>
            {
                if (ipl > 0) _cpu.RaiseInterrupt(ipl);
                else _cpu.ClearInterrupt();
            };

            // ── Alternate-space (LDA / STA) decode, spec §1-§2 ───────────
            // Bound once to instance methods: no closure on the access path.
            _cpu.State.AsiRead = AsiRead;
            _cpu.State.AsiWrite = AsiWrite;

            // ── MMU and physical bus ─────────────────────────────────────
            // The MMU is the translator from power-up. Boot state is a property of the
            // MMU (it alone sees which access is a supervisor instruction fetch); the
            // system enable register's NOTBOOT bit drives it.
            _cpu.State.PhysicalBus = _bus;
            _cpu.State.Translator = _mmu;
            // The cache is looked up by virtual address before the MMU, so the machine takes
            // every fetch, load and store (ISparcMemoryPath); the translator above stays for
            // the debugger.
            _cpu.State.MemoryPath = this;
            _systemEnable.OnSoftwareReset += () => _softwareResetPending = true;
            _systemEnable.OnNotBootChanged += inNormalMode => _mmu.BootState = !inNormalMode;

            // Bus timeouts, spec §5 and §9. One handler per space, bound once.
            UnmappedAccessCallback onUnmapped = OnUnmappedAccess;
            _bus.SetSpaceUnmappedAccessHandler((int)Sun4cMemorySpace.OBMEM, onUnmapped);
            _bus.SetSpaceUnmappedAccessHandler((int)Sun4cMemorySpace.OBIO, onUnmapped);
            _bus.SetSpaceUnmappedAccessHandler((int)Sun4cMemorySpace.VME_D16, onUnmapped);
            _bus.SetSpaceUnmappedAccessHandler((int)Sun4cMemorySpace.VME_D32, onUnmapped);
        }

        /// <summary>
        /// Strongly-typed accessor for the SPARC CPU — debugger / trace / tests use this rather than casting the base <c>Cpu</c>.
        /// </summary>
        public SPARCCpu Sparc => _cpu;

        /// <summary>
        /// The Sun-4c MMU, the CPU's translator at all times.
        /// </summary>
        public Sun4cMMU MmuChip => _mmu;

        /// <summary>
        /// The Mostek 48T02 NVRAM / TOD clock chip, at OBIO 0xF2000000. Bytes 0x7D8-0x7F7 hold the IDPROM (spec §8).
        /// </summary>
        public Mostek48T02 Nvram => _nvram;

        /// <summary>
        /// The Sun-4c interrupt register at OBIO 0xF5000000. Drives the SPARC CPU's pending IPL.
        /// </summary>
        public Sun4cInterruptRegister InterruptRegister => _intReg;

        /// <summary>
        /// System Enable register (control space 0x40000000) controlling boot state, DVMA, cache, and software reset.
        /// </summary>
        public Sun4cSystemEnable SystemEnable => _systemEnable;

        /// <summary>
        /// How many times the watchdog reset the machine since it was built: the CPU stopped in
        /// error mode and started again from the PROM.
        /// </summary>
        public int WatchdogResets { get; private set; }

        /// <summary>
        /// The cache tag and data RAMs as control space shows them (ASI 2, 0x8 / 0x9).
        /// </summary>
        public Sun4cCacheArrays CacheArrays => _cache;

        /// <summary>
        /// Auxiliary I/O register at 0xF7400003 — front-panel LED + floppy control bits.
        /// </summary>
        public Sun4cAuxIO AuxIO => _auxio;

        /// <summary>
        /// Memory error (parity control) register at OBIO 0xF4000000.
        /// </summary>
        public Sun4cParityRegister ParityRegister => _parity;

        /// <summary>
        /// Intel 82072 floppy controller at OBIO 0xF7200000.
        /// </summary>
        public Intel82072 FloppyController => _fdc;

        /// <summary>
        /// AMD 79C30A audio chip at OBIO 0xF7201000, or null on a variant without one.
        /// </summary>
        public Am79C30A? AudioChip => _audio;

        /// <summary>
        /// AMD Am7990 LANCE at SBus slot 0 offset 0xC00000 (PA 0xF8C00000), or null on a variant without one.
        /// </summary>
        public SunLance? Lance => _lance;

        /// <summary>
        /// The Sun serial mouse on SCC0 channel B.
        /// </summary>
        public SunSerialMouse Mouse => _mouse;

        /// <summary>
        /// SCC1 channel A, the PROM's serial console.
        /// </summary>
        public IMachineConsole Ttya => _ttya;

        /// <summary>
        /// SCC1 channel B.
        /// </summary>
        public IMachineConsole Ttyb => _ttyb;

        /// <summary>
        /// Releases what the machine holds outside the emulation: the TCP port and calls of a modem
        /// on a serial port. Called by the host when the machine is detached; the ports stay as
        /// they are, only the modems' telephone lines close.
        /// </summary>
        public void Dispose()
        {
            _serialPrinters.ClosePhoneLines();
        }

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

        /// <summary>
        /// <c>true</c> once a real PROM image is in the EPROM.
        /// </summary>
        public bool IsRomLoaded => _promLoaded;

        /// <inheritdoc/>
        /// <remarks>
        /// True by default. The PROM monitor and a text console draw no pointer at all, and that is
        /// where a Sun-4c starts; SunView and OpenWindows draw one, so the user turns this off for them.
        /// </remarks>
        public bool ShowHostCursor => _showHostCursor;

        /// <summary>
        /// Sun-4c counter / timer pair at OBIO 0xF3000000, driving IPL 10 and IPL 14.
        /// </summary>
        public Sun4cCounterTimer CounterTimer => _counterTimer;

        /// <summary>
        /// Resolved variant configuration. Test code reads this to verify the machine wired the right RAM / PROM / display.
        /// </summary>
        public Sun4cMachineConfig Config => _config;

        /// <summary>
        /// NCR 53C90 ESP SCSI board. Null on diskless variants (SLC, ELC). External code mounts disks through this.
        /// </summary>
        public SunESPBoard? EspBoard => _espBoard;

        /// <summary>
        /// Display framebuffer chip: the slot 1 card, else the on-board framebuffer, else null.
        /// Strongly-typed accessor downcast happens in tests.
        /// </summary>
        public IChip? DisplayChip => (_displayCard ?? _onboardDisplay)?.Chip;

        /// <summary>
        /// The missing FCode PROM of the card in slot 1, without which the boot PROM uses ttya.
        /// </summary>
        /// <remarks>
        /// The bwtwo takes no PROM here (none is known), so it is not named. Nor is a card beside a
        /// framebuffer on the board, which the boot PROM draws on by itself.
        /// </remarks>
        public override string? MissingScreenRom
        {
            get
            {
                if (_displayCard == null || _onboardDisplay != null || !_displayCard.NeedsProm)
                {
                    return null;
                }
                return _displayType == Sun4cDisplayType.CgThree ? NoCgThreeProm : NoCgSixProm;
            }
        }

        /// <summary>
        /// The framebuffer on the board at SBus slot 3 (the IPX GX, the IPC bwtwo), or null on a model without one.
        /// </summary>
        public IChip? OnboardDisplayChip => _onboardDisplay?.Chip;

        /// <summary>
        /// Primary display chip, as the host UI discovers it.
        /// </summary>
        /// <remarks>
        /// <para><b>Why this had to be added</b></para>
        /// The machine built a real framebuffer — bwtwo, cgthree or cgsix depending on the
        /// variant — and exposed it only as <see cref="DisplayChip"/>. The host finds a display
        /// by testing <c>machine as IGraphicsMachine</c>, which this type did not implement, so
        /// nothing ever asked for the framebuffer and NOT ONE FRAME was published. Measured
        /// 2026-09-05 through the Avalonia host: no frame at all in 25 seconds, where a machine
        /// that merely fails to boot still publishes black ones.
        ///
        /// <para>
        /// Distinct from the CoCo 3 fault, which looked identical from the outside: there
        /// the display was wired up correctly and only its new-frame latch was never set. Here
        /// the host was never told a display existed.
        /// </para>
        ///
        /// <para>
        /// Every catalogued variant (ss1, ss1+, ss2, ipc, ipx, elc, slc) builds one of the
        /// three framebuffers, so this is non-null for all of them. Only
        /// <c>Sun4cDisplayType.None</c> leaves the slot empty, and no variant selects it — hence
        /// a thrown error rather than a null, which would surface as a NullReferenceException
        /// somewhere inside the host with nothing pointing back here.
        /// </para>
        /// </remarks>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the variant was composed with no framebuffer chip.
        /// </exception>
        public IDisplayChip Display
        {
            get
            {
                IDisplayChip? display = DisplayChip as IDisplayChip;
                if (display == null)
                {
                    throw new InvalidOperationException(
                        "This Sun-4c variant was composed without a framebuffer chip, so it has "
                        + "no display to show. IGraphicsMachine.Display is documented as never "
                        + "null on a correctly-composed machine.");
                }
                return display;
            }
        }

        /// <summary>
        /// Console serial controller (SCC1 at 0xF1000000). Channel A = ttya, channel B = ttyb. Host code attaches a terminal here.
        /// </summary>
        public Z8530SCC SccConsole => _sccConsole;

        /// <summary>
        /// Keyboard / mouse SCC (SCC0 at 0xF0000000). Channel A = Sun-Type-4 keyboard, channel B = Sun shape-mouse.
        /// </summary>
        public Z8530SCC SccKeyboard => _sccKeyboard;

        /// <summary>
        /// Try to load this variant's PROM image from <paramref name="romDirectory"/>.
        /// Walks <see cref="Sun4cMachineConfig.PromFileNames"/> in order;
        /// returns the first one that exists on disk. Used by the
        /// directory-resolving factory <see cref="FromRomDirectory"/> and
        /// available standalone for hosts that want to surface a UI
        /// "PROM not found — please install X" dialog.
        /// </summary>
        /// <param name="romDirectory">
        /// Filesystem directory the host has populated with PROM files (typically the path declared by <c>[MediaDirectory(Firmware)]</c>).
        /// </param>
        /// <param name="config">
        /// Variant config whose <see cref="Sun4cMachineConfig.PromFileNames"/> chain is probed.
        /// </param>
        /// <param name="image">
        /// Loaded bytes on success; empty array on failure.
        /// </param>
        /// <param name="resolvedPath">
        /// Full path of the file that was found; empty string on failure.
        /// </param>
        /// <returns>
        /// <c>true</c> if a PROM file was found and read.
        /// </returns>
        public static bool TryLoadPromImage(
            string romDirectory,
            Sun4cMachineConfig config,
            out byte[] image,
            out string resolvedPath)
        {
            // Delegates to MachineBase.TryLoadFirmwareByFilename so every machine
            // package shares one loader implementation (walks the [MediaDirectory]
            // attributes on the concrete type, probes the candidate filename chain
            // inside each declared subdirectory). The public shape stays the same
            // so existing callers / tests are unchanged.
            return MachineBase.TryLoadFirmwareByFilename(
                typeof(Sun4cMachine),
                romDirectory,
                config.PromFileNames,
                out image,
                out resolvedPath);
        }

        /// <summary>
        /// Construct a Sun-4c machine for <paramref name="configId"/>, looking
        /// up the PROM image in <paramref name="romDirectory"/> via the
        /// per-variant <see cref="Sun4cMachineConfig.PromFileNames"/> chain.
        /// If no PROM is found the machine still constructs with the
        /// <c>0xFF</c> placeholder so callers see a clean variant smoke
        /// pass; <paramref name="loadedPromPath"/> reports which file
        /// was used (empty when none).
        /// </summary>
        /// <param name="configId">
        /// Sun-4c variant id.
        /// </param>
        /// <param name="romDirectory">
        /// Filesystem directory the host has populated with PROM files.
        /// </param>
        /// <param name="loadedPromPath">
        /// Out: full path of the PROM that was loaded; empty when none was found.
        /// </param>
        public static Sun4cMachine FromRomDirectory(string configId, string romDirectory, out string loadedPromPath)
        {
            Sun4cMachineConfig cfg = Sun4cMachineConfig.ForVariant(Sun4cMachineConfig.ParseConfigId(configId));
            if (TryLoadPromImage(romDirectory, cfg, out byte[] image, out string path))
            {
                loadedPromPath = path;
                return new Sun4cMachine(configId, image);
            }
            loadedPromPath = string.Empty;
            return new Sun4cMachine(configId);
        }

        /// <summary>
        /// Load this variant's PROM from the machine's media folder into the EPROM.
        /// </summary>
        /// <remarks>
        /// Called by the host after it builds the machine with its parameterless constructor.
        /// Looks for <see cref="Sun4cMachineConfig.PromFileNames"/> in the folders the
        /// <c>[MediaDirectory]</c> attributes name. The image is clipped to the variant's PROM
        /// size and the rest stays 0xFF. The host resets the machine afterwards, so the CPU starts
        /// in the new image.
        /// </remarks>
        /// <param name="romsRoot">
        /// The machine's media folder, which holds the ROMs folder.
        /// </param>
        /// <returns>
        /// <c>true</c> when a PROM was found and installed.
        /// </returns>
        public bool TryLoadRomFromDirectory(string romsRoot)
        {
            if (string.IsNullOrWhiteSpace(romsRoot)) return false;
            _romsRoot = romsRoot;
            InstallCardProm();
            if (!TryLoadPromImage(romsRoot, _config, out byte[] image, out string path)) return false;

            int copyLen = image.Length < _promData.Length ? image.Length : _promData.Length;
            for (int i = 0; i < _promData.Length; i++)
            {
                _promData[i] = i < copyLen ? image[i] : (byte)0xFF;
            }
            _promLoaded = true;
            Logger.Log($"[Sun4c] {_config.DisplayName}: PROM loaded from {path}", Logger.LogLevel.Information);
            return true;
        }

        // ── IInputMachine ────────────────────────────────────────────────
        //
        // The host suppresses KeyDown for keys that make a character while text input is passed
        // through, so KeyDown sends the key's make code every time it comes, and TextInput types
        // the keys that give a character (retrocore-keyboard-input skill).

        /// <summary>
        /// Forward a host key press to the Sun keyboard as a make code.
        /// </summary>
        /// <remarks>
        /// A key already down sends nothing: host auto-repeat would otherwise send Shift again
        /// and again, and SunOS flips shift on each press (see <see cref="SunKeyboardKeys"/>).
        /// </remarks>
        /// <param name="key">
        /// Host key from the window's event pump.
        /// </param>
        public void KeyDown(HostKey key)
        {
            _keys.Press(SunKeyboardMapper.MapHostKeyToSun(key));
        }

        /// <summary>
        /// Forward a host key release: the break code, then IDLE when no key is left down.
        /// </summary>
        /// <param name="key">
        /// Host key from the window's event pump.
        /// </param>
        public void KeyUp(HostKey key)
        {
            _keys.Release(SunKeyboardMapper.MapHostKeyToSun(key));
        }

        /// <summary>
        /// Type one host character as the Sun keys that give it, with Shift held only when the
        /// Sun keyboard needs it.
        /// </summary>
        /// <param name="c">
        /// Printable character, already resolved by the host keyboard layout.
        /// </param>
        public void TextInput(char c)
        {
            byte code = SunKeyboardMapper.MapCharToSun(c, out bool needsShift);
            _keys.Type(code, needsShift);
        }

        // ── IPointerInputMachine ─────────────────────────────────────────

        /// <summary>
        /// Host mouse movement and buttons into the Sun mouse on SCC0 channel B.
        /// </summary>
        /// <param name="deltaX">
        /// Horizontal movement in host pixels; positive is right.
        /// </param>
        /// <param name="deltaY">
        /// Vertical movement in host pixels; positive is down (the mouse encoder flips it for
        /// the Sun protocol).
        /// </param>
        /// <param name="button1">
        /// Left button held.
        /// </param>
        /// <param name="button2">
        /// Right button held.
        /// </param>
        /// <param name="button3">
        /// Middle button held.
        /// </param>
        public void MoveThreeButtonPointer(int deltaX, int deltaY, bool button1, bool button2, bool button3)
        {
            _mouse.AccumulateDeltas(deltaX, deltaY);
            _mouse.UpdateButtons(button1, button3, button2);
        }

        /// <inheritdoc/>
        public void MovePointer(int deltaX, int deltaY, bool button1, bool button2)
        {
            MoveThreeButtonPointer(deltaX, deltaY, button1, button2, false);
        }

        // ── IConfigurableMachine ─────────────────────────────────────────

        /// <summary>
        /// Apply the host's arguments: disk mounts and the <c>host-cursor</c> option.
        /// </summary>
        /// <remarks>
        /// Storage flags (<c>--mount</c>, <c>--mount-ro</c>, <c>--hdd=N=file</c>, <c>--media</c>,
        /// <c>--dir</c>) go to the shared StorageArgParser, which mounts through the "scsi0" slot
        /// and skips anything else. The host-cursor fallback is the CURRENT value, so an argument
        /// list that does not mention it (a storage-only call) leaves it alone.
        /// Host networking: <c>--net=</c> and <c>--net-device=</c> attach the "le" LANCE to a host
        /// network through the shared
        /// <see cref="RetroCore.Machines.Base.Network.EthernetManager.ApplyHostNetworking"/>,
        /// so an unknown value is refused here exactly as on the Sun-3 and the RISC-V machine; a list
        /// that names neither leaves the network as it is.
        /// </remarks>
        /// <param name="args">
        /// The arguments, as the options window or the command line gives them.
        /// </param>
        public void ConfigureFromArgs(string[] args)
        {
            if (args == null) return;
            ModemPhoneBookOptions.Apply(CharacterDevices.ModemPhoneBook, args);
            StorageArgParser.ApplyAll(this, args);
            _showHostCursor = AbsolutePointerOptions.ParseHostCursor(args, _showHostCursor);

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                // --ttyb=terminal or --ttyb=printer.
                if (_serialPrinters.TryConfigure(a)) continue;
                if (!a.StartsWith(DisplayOptionPrefix, StringComparison.OrdinalIgnoreCase)) continue;

                // An empty value keeps the model's own card, the option's default.
                string value = a.Substring(DisplayOptionPrefix.Length).Trim().ToLowerInvariant();
                if (value.Length == 0) continue;
                if (!TrySelectDisplayCard(value))
                {
                    throw new ArgumentException(
                        "Sun4cMachine: unsupported --display value '" + value + "'. Use cgthree|cgsix|bwtwo.");
                }
            }

            if (RetroCore.Machines.Base.Network.HostNetworkOptions.TryReadAll(args, out string netMode, out string netDevice))
            {
                Ethernet.ApplyHostNetworking(netMode, netDevice);
            }

            // The port forwards saved with the setup (net-forward), on the backend just chosen.
            RetroCore.Machines.Base.Network.PortForwardOptions.Apply(Ethernet, args);
        }

        /// <summary>
        /// Fit a different framebuffer card in SBus slot 1, and reset the machine.
        /// </summary>
        /// <remarks>
        /// The old card comes off the bus with its video memory and card PROM. The new one goes on
        /// at the same slot, with its card PROM from the media folder when one is there
        /// (<see cref="TryLoadRomFromDirectory"/> keeps the folder). The scheduler keeps ticking
        /// whichever card is fitted (<see cref="FramebufferVsync"/>). The host reads
        /// <see cref="Display"/> again afterwards. Asking for the card already fitted only resets.
        /// </remarks>
        /// <param name="card">
        /// <c>cgthree</c>, <c>cgsix</c> or <c>bwtwo</c>.
        /// </param>
        /// <returns>
        /// <c>false</c> when <paramref name="card"/> names no card.
        /// </returns>
        public bool TrySelectDisplayCard(string card)
        {
            Sun4cDisplayType type;
            switch (card)
            {
                case "cgthree": type = Sun4cDisplayType.CgThree; break;
                case "cgsix": type = Sun4cDisplayType.CgSix; break;
                case "bwtwo": type = Sun4cDisplayType.BwTwo; break;
                default: return false;
            }

            if (type != _displayType)
            {
                MemoryMapper obio = _bus.GetSpaceMapper((int)Sun4cMemorySpace.OBIO);
                obio.RemoveDevice(DisplayDeviceName);
                obio.RemoveDevice(DisplayVramDeviceName);
                obio.RemoveDevice(CardPromDeviceName);

                SunSbusFramebuffer fitted = BuildDisplayCard(type)!;
                obio.InstallDevice(fitted.Registers, DisplayDeviceName);
                obio.InstallDevice(fitted.VideoMemory, DisplayVramDeviceName);
                _bus.RegisterChip(fitted.Chip, DisplayDeviceName);
                _displayCard = fitted;
                _displayType = type;
                ConnectFramebuffer(_displayCard);
                InstallCardProm();
                Logger.Log($"[Sun4c] {_config.DisplayName}: {card} fitted in SBus slot 1", Logger.LogLevel.Information);
            }

            Reset();
            return true;
        }

        /// <summary>
        /// Hardware-reset the machine: reset the CPU + every chip back to
        /// power-on state and transition <see cref="MachineBase.RunState"/>
        /// to <see cref="MachineRunState.Stopped"/>.
        /// </summary>
        public override void Reset()
        {
            ResetSystem();

            // The keyboard and the mouse sit at the end of a serial line, not on the board's reset
            // line, so only power-on resets them.
            _keys.Clear();
            _kbdAwaitingLedStatus = false;
            _mouse.Reset();
            EnterStopped();
        }

        /// <summary>
        /// The one reset a Sun-4c has: "a reset of the entire machine that causes system registers
        /// to be restored to a known state" (SPARCstation-1 Programmer's Model, Draft 8.4, chapter
        /// 6, page 19). Power-on, watchdog and software all give it. RAM keeps its contents and so
        /// does the battery-backed NVRAM.
        /// </summary>
        private void ResetSystem()
        {
            _softwareResetPending = false;
            _cpu.Reset();
            _nvram.Reset();
            _intReg.Reset();
            _systemEnable.Reset();
            _cache.Reset();
            _auxio.Reset();
            _counterTimer.Reset();
            _parity.Reset();
            _parityMemory.Reset();
            UpdateParityRouting();
            _fdc.Reset();
            _audio?.Reset();
            _lance?.Reset();
            _mmu.Reset();          // also back into boot state
            _eprom.Reset();
            _espBoard?.Reset();
            _displayCard?.Reset();
            _onboardDisplay?.Reset();
            _sccConsole.Reset();
            _sccKeyboard.Reset();
            _sccConsoleIrq = false;
            _sccKeyboardIrq = false;
            _dvmaActive = false;
            _dvmaTimedOut = false;

            // Re-seed IDPROM (Reset() on Mostek leaves NVRAM intact — battery
            // backed — but we keep the explicit re-seed call symmetric with
            // the ctor for clarity).
            SeedIdprom();
        }

        /// <summary>
        /// Reset the running machine because software asked for it, or because the CPU stopped in
        /// error mode (a trap while traps are off), which is the watchdog reset.
        /// </summary>
        /// <remarks>
        /// "The SE_WATCHDOG bit in the Synchronous Error Register is set to one on
        /// watchdog-initiated resets, and set to zero for all other resets" (SPARCstation-1
        /// Programmer's Model, Draft 8.4, page 20). Kept out of <see cref="Step"/>: it is rare.
        /// </remarks>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void ResetWhileRunning()
        {
            // Both at once is a stop on the way out of the store that asked: the program asked.
            bool watchdog = !_softwareResetPending;
            if (watchdog)
            {
                WatchdogResets++;
            }
            // A machine that cannot start resets for ever: log resets 1, 2, 4, 8 and so on.
            if (watchdog && BitOperations.IsPow2(WatchdogResets))
            {
                Logger.Log($"[Sun4c] Watchdog reset {WatchdogResets}: a trap came while traps were off, at PC 0x{_cpu.State.PC:X8}", Logger.LogLevel.Warning);
            }
            ResetSystem();
            if (watchdog)
            {
                _mmu.ErrorRegisters.MarkSync(Sun4cSyncErrorBits.Watchdog);
            }
        }

        /// <summary>
        /// Retire up to <paramref name="maxInstructions"/> SPARC instructions,
        /// checking <see cref="MachineBase.StopRequested"/> between batches so
        /// external stops interrupt execution promptly. Calls
        /// <c>SPARCCpu.ExecuteOne</c> non-virtually inside the inner loop per
        /// the canonical machine pattern.
        /// </summary>
        public override long Run(int maxInstructions)
        {
            long executed = RunScheduled(new BoardStep(this), maxInstructions);
            // Writes the battery memory to its file a while after software changed it.
            ServiceNonVolatileMemory(executed);
            return executed;
        }

        /// <summary>
        /// Execute one CPU instruction and advance the device scheduler by its cycles: one
        /// iteration of the <see cref="Run"/> loop, for tests and tracers that look at every
        /// instruction.
        /// </summary>
        public void Step()
        {
            // Emulated time moves by the instruction's cycles (CpuTiming), plus the wait states of
            // its EPROM byte cycles.
            int cycles = _cpu.ExecuteOne();
            if (_cpu.StopMode != StopMode.NONE)
            {
                // Stopped in front of an instruction by the debugger: nothing ran, time stands still.
                return;
            }
            int waits = TakeEpromWaitClocks();
            if (_softwareResetPending || _cpu.State.HaltedFlag != 0)
            {
                ResetWhileRunning();
            }
            DeviceScheduler?.ProcessTicks(cycles + waits);
        }

        /// <summary>
        /// CPU clocks the last instruction waited on the EPROM. Clears the EPROM's count and adds
        /// the clocks to the CPU's cycle count, which a host sizes a frame by.
        /// </summary>
        /// <remarks>
        /// Every byte the CPU read from the EPROM, its own instruction fetches included, was a
        /// byte cycle on the 8-bit bus while the CPU waited. With the cache disabled "no cache
        /// fills will be performed and all IU reads will miss" (S4 Chip Set, S4-Cache System
        /// Enable Register), so every read counts. With it enabled a hit never reaches the EPROM
        /// and a miss reaches it as a line fill, whose reads the EPROM counts like any other.
        /// </remarks>
        /// <returns>
        /// CPU clocks to add to the instruction's own cycles.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int TakeEpromWaitClocks()
        {
            if (_eprom.PendingByteCycles == 0) return 0;
            int clocks = _eprom.TakeByteCycles() * _epromByteCycleCpuClocks;
            _cpu.AddWaitClocks(clocks);
            return clocks;
        }

        /// <summary>
        /// CPU clocks in one EPROM byte cycle for this model: the byte cycle's bus clocks at the
        /// model's bus clock, counted in CPU clocks.
        /// </summary>
        /// <param name="config">
        /// The model.
        /// </param>
        /// <returns>
        /// CPU clocks, or 0 where the model's bus clock is not documented.
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// The CPU clock is not a whole multiple of the bus clock, which no documented model has.
        /// </exception>
        private static int EpromByteCycleCpuClocks(Sun4cMachineConfig config)
        {
            if (config.SbusClockHz == 0) return 0;
            if (config.CpuClockHz % config.SbusClockHz != 0)
            {
                throw new InvalidOperationException(
                    $"{config.ConfigId}: CPU clock {config.CpuClockHz} Hz is not a whole multiple of the bus clock {config.SbusClockHz} Hz.");
            }
            return Sun4cMachineConfig.EpromByteCycleClocks * (int)(config.CpuClockHz / config.SbusClockHz);
        }

        /// <summary>
        /// Write the variant's IDPROM into NVRAM bytes 0x7D8-0x7F7 (spec §8, CS p19-20).
        /// </summary>
        private void SeedIdprom()
        {
            byte[] idprom = SunIdpromBlob.Format(_config.IdpromMachineType);
            if (idprom.Length > Sun4cIdpromLength)
            {
                throw new InvalidOperationException(
                    $"IDPROM blob is {idprom.Length} bytes; the Sun-4c IDPROM is {Sun4cIdpromLength} (NVRAM 0x7D8-0x7F7).");
            }
            for (int i = 0; i < idprom.Length; i++)
            {
                _nvram.NvramData[Sun4cIdpromOffset + i] = idprom[i];
            }
        }

        // ── SCSI storage slot ────────────────────────────────────────────

        /// <summary>
        /// The SCSI storage slot shared with the other Sun machines: one unit per ESP target, each a
        /// disk or CD-ROM of a chosen drive model, with media through the storage manager.
        /// </summary>
        private ScsiStorageSlot _scsiSlot = null!;

        /// <summary>
        /// Registers the ESP's targets as the "scsi0" storage slot: unit = target ID 0 to 6, 7 is
        /// the ESP. Each target is a disk or CD-ROM of a chosen drive model, the Sun3Disk
        /// preset by default, the generic Sun SCSI disk the other Sun machines use. The aliases of
        /// the SS2's PROM (OBP 2.9, <c>devalias</c>): disk is sd@3,0 and cdrom is sd@6,0:c.
        /// </summary>
        /// <param name="esp">
        /// The ESP board the targets attach to.
        /// </param>
        private void RegisterScsiStorageSlot(SunESPBoard esp)
        {
            _scsiSlot = new ScsiStorageSlot(
                esp,
                ScsiControllerId,
                esp.MaxSCSIDevices,
                -1,
                "Sun4c",
                StorageManager.Mount,
                StorageManager.MountFromData,
                StorageManager.Unmount,
                defaultDiskModel: "Sun3Disk",
                defaultTapeModel: null,
                defaultCdromModel: "GenericCDROM",
                adjust: SunScsiDrives.Adjust);
            Storage.RegisterSlot(
                _scsiSlot.Descriptor(
                    ScsiControllerId,
                    "NCR 53C90 ESP SCSI controller (" + _config.DisplayName + "); unit = target ID 0-6. The PROM's disk alias is target 3, cdrom is target 6."),
                mountHandler: _scsiSlot.MountStream,
                unmountHandler: _scsiSlot.Unmount,
                isMountedHandler: _scsiSlot.IsMounted,
                mountTypedFileHandler: _scsiSlot.MountFile,
                suggestDeviceTypeHandler: _scsiSlot.SuggestDeviceType,
                describeUnitHandler: _scsiSlot.Describe);
            Storage.SetImageSizes(ScsiControllerId, SunScsiDrives.NewDiskSizes);
        }

        // ── Sun keyboard ─────────────────────────────────────────────────

        /// <summary>
        /// A byte the machine sent to the keyboard on SCC0 channel A.
        /// </summary>
        /// <remarks>
        /// SPARC Keyboard Specification Version 1, section 3.2.2:
        ///  - 0x01 reset: 0xFF, 0x04, then 0x7F when no key is down.
        ///  - 0x02 / 0x03 bell on and off, 0x0A / 0x0B click on and off: no answer. The keyboard
        ///    has no speaker here, so they change nothing else either.
        ///  - 0x0E LED command: followed by a status byte (bit 0 Num Lock, 1 Compose, 2 Scroll
        ///    Lock, 3 Caps Lock). The status byte is taken and not treated as a command; there
        ///    are no LEDs to light.
        ///  - 0x0F layout: 0xFE, then the layout switch byte, 0x00 for UNITED STATES.
        /// The SS1+ PROM sends 0x01, 0x0B, 0x0F at "Reset/Initialize Keyboard"; with no answer to
        /// 0x0F it printed "Can't find keyboard table for keyboard type ff".
        /// </remarks>
        /// <param name="command">
        /// The byte the machine sent.
        /// </param>
        /// <exception cref="NotSupportedException">
        /// Thrown for a command the specification does not list.
        /// </exception>
        private void OnKeyboardCommand(byte command)
        {
            if (_kbdAwaitingLedStatus)
            {
                _kbdAwaitingLedStatus = false;
                return;
            }

            switch (command)
            {
                case SunKbdCmdReset:
                    // A reset keyboard holds no keys; it reports IDLE last.
                    _keys.Clear();
                    _keys.Send(SunKbdReplyResetAck);
                    _keys.Send(SunKbdReplyType4);
                    _keys.Send(SunKbdReplyIdle);
                    break;
                case SunKbdCmdBellOn:
                case SunKbdCmdBellOff:
                case SunKbdCmdClickOn:
                case SunKbdCmdClickOff:
                    break;
                case SunKbdCmdLed:
                    _kbdAwaitingLedStatus = true;
                    break;
                case SunKbdCmdLayout:
                    _keys.Send(SunKbdReplyLayout);
                    _keys.Send(SunKbdLayoutUnitedStates);
                    break;
                default:
                    throw new NotSupportedException(
                        $"Sun keyboard command 0x{command:X2} is not in the SPARC Keyboard Specification; what the keyboard does with it is not known.");
            }
        }

        // ── Bus timeouts (spec §5, §9) ─────────────────────────────────────

        /// <summary>
        /// Called by the bus when nothing answers a physical address.
        /// </summary>
        /// <remarks>
        /// What the access was decides what happens, checked in this order:
        ///  - OBMEM inside the 64 MB RAM range: an empty RAM set. A hole: reads give the
        ///    bus default 0xFF, writes are lost, no error (PDF p17-18: "writes are lost
        ///    and reads return close to all ones").
        ///  - A DVMA cycle: an asynchronous DVMA error (ASER, level 15), never a CPU trap.
        ///  - A debugger peek (the MMU's last translation was not a CPU access): nothing.
        ///  - A CPU write to type 0 or 1: a buffered write. ASER / ASEVAR and level 15,
        ///    no trap (PDF p66-68: "Timeout errors on buffered write cycles are reported
        ///    with SB_MERR_").
        ///  - Anything else (a CPU read, or a write to type 2 / 3): synchronous. SER /
        ///    SEVAR and a precise access trap.
        /// </remarks>
        /// <param name="physicalAddress">
        /// Physical address nobody answered.
        /// </param>
        /// <param name="space">
        /// Bus space, which is the PTE type.
        /// </param>
        /// <param name="isRead">
        /// <c>true</c> for a read, <c>false</c> for a write.
        /// </param>
        private void OnUnmappedAccess(uint physicalAddress, int space, bool isRead)
        {
            if (space == (int)Sun4cMemorySpace.OBMEM && physicalAddress <= Sun4cRamRangeEnd)
            {
                return;
            }

            if (_dvmaActive)
            {
                _mmu.ErrorRegisters.LatchAsync(Sun4cAsyncErrorBits.DvmaError | Sun4cAsyncErrorBits.Timeout, physicalAddress);
                _intReg.RaiseAsyncError();
                _dvmaTimedOut = true;
                return;
            }

            if (!_mmu.LastWasCpuAccess)
            {
                return;
            }

            if (_fillInProgress)
            {
                // Which word of the line the error is reported for, and whether the line is
                // loaded, is not in the documents.
                throw new NotSupportedException(
                    $"Sun-4c cache: a line fill timed out at PA 0x{physicalAddress:X8} space {space}; what the cache and the error registers do then is not documented.");
            }

            bool buffered = !isRead
                && (space == (int)Sun4cMemorySpace.OBMEM || space == (int)Sun4cMemorySpace.OBIO);
            if (buffered)
            {
                LatchBufferedWriteTimeout();
                _intReg.RaiseAsyncError();
                return;
            }

            _mmu.LatchSyncTimeout();
            _cpu.SignalAccessError();
        }

        /// <summary>
        /// Latch a buffered CPU write that timed out, with the size and data the cache chip
        /// records for it on boards that have the asynchronous error data registers.
        /// </summary>
        /// <remarks>
        /// The size is what the integer unit drives on SIZE[1:0] for the store (Cypress CY7C601
        /// Table 5-2: byte 0, halfword 1, word 2, store double 3), read here from the store
        /// instruction in progress (<c>CpuState.IR</c>, SPARC V8 Appendix F op3 codes). The data
        /// is the store's rd, and rd + 1 for a store double. For a byte or halfword store the
        /// whole register is recorded; which bus lanes the hardware latches then is not stated in
        /// any document on disk. A floating-point or coprocessor store throws: its data comes from
        /// registers this path does not read. An LDSTUB throws too: it stores 0xFF, and whether
        /// its store half can time out after its load half answered is not modelled.
        /// </remarks>
        /// <exception cref="NotSupportedException">
        /// The write is not an integer store, or is a floating-point or coprocessor store.
        /// </exception>
        private void LatchBufferedWriteTimeout()
        {
            uint ir = _cpu.State.IR;
            int op3 = (int)((ir >> 19) & 0x3F);
            int sizeCode;
            if ((ir >> 30) != 3)
            {
                throw new NotSupportedException($"Sun-4c buffered write timeout outside a store instruction (IR 0x{ir:X8}).");
            }
            switch (op3 & 0x2F)
            {
                case 0x05: sizeCode = 0; break;   // STB, STBA
                case 0x06: sizeCode = 1; break;   // STH, STHA
                case 0x04: sizeCode = 2; break;   // ST, STA
                case 0x07: sizeCode = 3; break;   // STD, STDA
                case 0x0F: sizeCode = 2; break;   // SWAP, SWAPA: the store half writes rd
                default:
                    throw new NotSupportedException(
                        $"Sun-4c buffered write timeout on op3 0x{op3:X2} (IR 0x{ir:X8}): only integer stores record their data here.");
            }
            int rd = (int)((ir >> 25) & 0x1F);
            uint data1 = _cpu.ReadIntegerRegister(sizeCode == 3 ? rd & 0x1E : rd);
            uint data2 = sizeCode == 3 ? _cpu.ReadIntegerRegister((rd & 0x1E) + 1) : 0u;
            _mmu.LatchAsyncWriteTimeout(sizeCode, data1, data2);
        }

        // ── Main RAM parity ───────────────────────────────────────────────

        /// <summary>
        /// A store to the parity register or MER: route main RAM through the parity path while it is needed.
        /// </summary>
        /// <param name="parity">
        /// The parity control byte now held.
        /// </param>
        /// <param name="memoryError">
        /// The MER byte now held.
        /// </param>
        private void OnParityControlChanged(byte parity, byte memoryError)
        {
            UpdateParityRouting();
        }

        /// <summary>
        /// Takes main RAM's fast range out while <see cref="Sun4cParityMemory.NeedsRouting"/>, and puts
        /// it back once nothing needs the parity path.
        /// </summary>
        /// <remarks>
        /// Checked on every store to the parity register or MER and on reset. When the last byte with
        /// inverse parity is rewritten by an ordinary store, the path stays in use until the next
        /// store to the register; that costs speed, never behaviour.
        /// </remarks>
        private void UpdateParityRouting()
        {
            bool needed = _parityMemory.NeedsRouting;
            if (needed == _parityRouted) return;
            MemorySpace obmem = _bus.GetSpace((int)Sun4cMemorySpace.OBMEM)!;
            if (needed)
            {
                obmem.RemoveFastMemory(0);
            }
            else
            {
                obmem.InstallFastMemory(0, (uint)_ramData.Length - 1, _ramData, isReadOnly: false, "Main RAM");
            }
            _parityRouted = needed;
        }

        /// <summary>
        /// The size of the CPU access in progress, for the parity path: 4 for a fetch, else from the
        /// load or store instruction in IR.
        /// </summary>
        /// <returns>
        /// 1, 2 or 4; a doubleword access reaches memory as two words, and a cache line fill as
        /// whole words.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// The access is DVMA, or IR is not a load or store whose size is known.
        /// </exception>
        private int CpuAccessBytes()
        {
            if (_dvmaActive)
            {
                throw new NotSupportedException("Sun-4c parity: DVMA access to main RAM while the parity path is in use.");
            }
            if (_fillInProgress || _cpu.State.Fetching != 0) return 4;

            uint ir = _cpu.State.IR;
            int op3 = (int)((ir >> 19) & 0x3F);
            if ((ir >> 30) == 3)
            {
                if (op3 < 0x20)
                {
                    switch (op3 & 0x0F)
                    {
                        case 0x01: case 0x05: case 0x09: case 0x0D: return 1;   // LDUB STB LDSB LDSTUB (and the A forms)
                        case 0x02: case 0x06: case 0x0A: return 2;              // LDUH STH LDSH
                        case 0x00: case 0x03: case 0x04: case 0x07: case 0x0F: return 4;   // LD LDD ST STD SWAP
                    }
                }
                else if (op3 < 0x28)
                {
                    return 4;   // LDF LDFSR LDDF STF STFSR STDFQ STDF: words
                }
            }
            throw new NotSupportedException(
                $"Sun-4c parity: cannot size the CPU access for IR 0x{ir:X8} (op3 0x{op3:X2}).");
        }

        /// <summary>
        /// The parity path found an error on the CPU access in progress: SER MEMERR and SEVAR, and the
        /// access traps (SS2 OpenBoot 2.9 parity test: tt 9, SER 0x08, SEVAR the byte VA).
        /// </summary>
        private void OnParityError()
        {
            _mmu.LatchSyncMemoryError();
            _cpu.SignalAccessError();
        }

        /// <summary>
        /// DVMA to main RAM while the parity path is in use: what DVMA writes as parity during a
        /// parity test, and what it does on a parity error, is not documented.
        /// </summary>
        /// <param name="pa">
        /// Physical address of the DVMA cycle.
        /// </param>
        /// <param name="space">
        /// Its page type.
        /// </param>
        private void ThrowIfDvmaDuringParityTest(uint pa, int space)
        {
            if (_parityRouted && space == (int)Sun4cMemorySpace.OBMEM && _parityMemory.IsMappedAddress(pa))
            {
                throw new NotSupportedException(
                    $"Sun-4c parity: DVMA to main RAM at 0x{pa:X8} while a parity test runs or a byte holds inverse parity.");
            }
        }

        // ── DVMA (spec §10) ───────────────────────────────────────────────

        /// <summary>
        /// ESP DMA read: the DMA address register holds a VA; DVMA is translated in
        /// context 0 as a supervisor access (PDF p25: "forces Context 0").
        /// </summary>
        private bool DvmaReadByte(uint virtualAddress, out byte value)
        {
            if (!_mmu.TranslateAtContext(virtualAddress, AccessKind.Read, AsiSupervisorData, 0,
                                         out uint pa, out int space, out _))
            {
                _mmu.ErrorRegisters.LatchAsync(Sun4cAsyncErrorBits.DvmaError, virtualAddress);
                _intReg.RaiseAsyncError();
                value = 0;
                return false;
            }
            ThrowIfDvmaDuringParityTest(pa, space);
            _dvmaActive = true;
            _dvmaTimedOut = false;
            value = _bus.ReadPhysical(pa, space);
            _dvmaActive = false;
            // A time-out passes no data to the device (S4-DMA spec section 5.3).
            if (_dvmaTimedOut)
            {
                value = 0;
                return false;
            }
            return true;
        }

        /// <summary>
        /// ESP DMA write, translated like <see cref="DvmaReadByte"/>.
        /// </summary>
        private bool DvmaWriteByte(uint virtualAddress, byte value)
        {
            if (!_mmu.TranslateAtContext(virtualAddress, AccessKind.Write, AsiSupervisorData, 0,
                                         out uint pa, out int space, out _))
            {
                _mmu.ErrorRegisters.LatchAsync(Sun4cAsyncErrorBits.DvmaError, virtualAddress);
                _intReg.RaiseAsyncError();
                return false;
            }
            ThrowIfDvmaDuringParityTest(pa, space);
            _dvmaActive = true;
            _dvmaTimedOut = false;
            _bus.WritePhysical(pa, space, value);
            _dvmaActive = false;
            return !_dvmaTimedOut;
        }

        /// <summary>
        /// LANCE DVMA halfword read: the 24-bit LANCE address with the top 8 VA bits all ones,
        /// translated like <see cref="DvmaReadByte"/>, big-endian (the byte at the lower address
        /// is the high byte).
        /// </summary>
        /// <remarks>
        /// The halfword is fetched as two byte DVMA cycles. Both bytes are in the same page, so
        /// the translation and any error are the same as for one halfword cycle.
        /// </remarks>
        /// <param name="lanceAddress">
        /// The address the LANCE puts out; only bits 23:0 exist.
        /// </param>
        /// <returns>
        /// The halfword.
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// The DVMA cycle failed. The machine has latched the error in ASER and raised level 15;
        /// what the LANCE itself does after an SBus error is not documented, so it is not modelled.
        /// </exception>
        private ushort LanceDvmaRead(uint lanceAddress)
        {
            uint va = Sun4cLanceDvmaHigh | (lanceAddress & 0x00FF_FFFF);
            if (!DvmaReadByte(va, out byte hi) || !DvmaReadByte(va + 1, out byte lo))
            {
                throw LanceDvmaError(va, isWrite: false);
            }
            return (ushort)((hi << 8) | lo);
        }

        /// <summary>
        /// LANCE DVMA halfword write, translated like <see cref="LanceDvmaRead"/>.
        /// </summary>
        /// <param name="lanceAddress">
        /// The address the LANCE puts out; only bits 23:0 exist.
        /// </param>
        /// <param name="value">
        /// The halfword; the high byte goes to the lower address.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// The DVMA cycle failed; see <see cref="LanceDvmaRead"/>.
        /// </exception>
        private void LanceDvmaWrite(uint lanceAddress, ushort value)
        {
            uint va = Sun4cLanceDvmaHigh | (lanceAddress & 0x00FF_FFFF);
            if (!DvmaWriteByte(va, (byte)(value >> 8)) || !DvmaWriteByte(va + 1, (byte)value))
            {
                throw LanceDvmaError(va, isWrite: true);
            }
        }

        private static InvalidOperationException LanceDvmaError(uint va, bool isWrite)
        {
            string what = isWrite ? "write" : "read";
            return new InvalidOperationException(
                $"Sun-4c LANCE DVMA {what} at VA 0x{va:X8} failed (ASER latched, level 15 raised); what the LANCE does after an SBus error is not modelled");
        }

        // ── The CPU's memory path: cache, MMU and bus ─────────────────────

        /// <inheritdoc/>
        bool ISparcMemoryPath.Read(uint virtualAddress, AccessKind kind, int asi, int sizeBytes, out uint value, out TranslationFault fault)
        {
            return MemoryRead(virtualAddress, kind, asi, sizeBytes, out value, out fault);
        }

        /// <inheritdoc/>
        bool ISparcMemoryPath.Write(uint virtualAddress, int asi, int sizeBytes, uint value, out TranslationFault fault)
        {
            return MemoryWrite(virtualAddress, asi, sizeBytes, value, out fault);
        }

        /// <summary>
        /// A CPU load or fetch in device space (ASI 0x08-0x0B): the cache first, then the MMU and the bus.
        /// </summary>
        /// <remarks>
        /// With the cache enabled, in this order (S4 Chip Set, S4-Cache "Cache Hits" and "Cache Fills"):
        ///  - a boot-state supervisor fetch goes to the EPROM untranslated (CS p21) and leaves the
        ///    cache alone. Between the S4-Cache and the S4-MMU it is a control-space cycle, CTL
        ///    code 7 "EPROM (Boot Cycle, Supv. Instr. Fetch)" (S4-MMU page 2, S4-Cache page 24),
        ///    and a hit or a fill needs a device-space cycle (S4-Cache, "Cache Hits", "Cache Fills").
        ///  - a hit returns the cached data; the MMU takes no part (no Ref bit, no protection check).
        ///  - a miss is translated. A fault traps and fills nothing. A page with the Don't Cache
        ///    bit is read from the bus as with the cache off. Any other page fills the line.
        /// With the cache disabled every read is translated and goes to the bus.
        /// </remarks>
        /// <param name="virtualAddress">
        /// The address the CPU presents.
        /// </param>
        /// <param name="kind">
        /// A data read or an instruction fetch.
        /// </param>
        /// <param name="asi">
        /// 0x08 to 0x0B.
        /// </param>
        /// <param name="sizeBytes">
        /// 1, 2 or 4.
        /// </param>
        /// <param name="value">
        /// The data, right-aligned.
        /// </param>
        /// <param name="fault">
        /// The translation fault, if any.
        /// </param>
        /// <returns>
        /// <c>false</c> on a translation fault.
        /// </returns>
        private bool MemoryRead(uint virtualAddress, AccessKind kind, int asi, int sizeBytes, out uint value, out TranslationFault fault)
        {
            if (_cache.Enabled)
            {
                if (asi != AsiSupervisorInstruction || kind != AccessKind.InstructionFetch || !_mmu.BootState)
                {
                    bool supervisor = asi == AsiSupervisorInstruction || asi == AsiSupervisorData;
                    if (_cache.TryReadHit(virtualAddress, supervisor, _mmu.Context, sizeBytes, out value))
                    {
                        fault = TranslationFault.None;
                        return true;
                    }
                    if (!_mmu.Translate(virtualAddress, kind, asi, out uint fillPa, out int fillSpace, out fault))
                    {
                        value = 0;
                        return false;
                    }
                    uint pte = _mmu.LastPte;
                    if ((pte & (uint)Sun4cPteBits.NonCacheable) == 0)
                    {
                        value = FillLine(virtualAddress, fillPa, fillSpace, sizeBytes, pte);
                        return true;
                    }
                    value = BusRead(fillPa, fillSpace, sizeBytes);
                    return true;
                }
            }

            if (!_mmu.Translate(virtualAddress, kind, asi, out uint pa, out int space, out fault))
            {
                value = 0;
                return false;
            }
            value = BusRead(pa, space, sizeBytes);
            return true;
        }

        /// <summary>
        /// A CPU store in device space (ASI 0x08-0x0B): translated, written through to the bus, and
        /// with the cache enabled applied to the line.
        /// </summary>
        /// <remarks>
        /// The MMU checks every write (S4-Cache, "Cache Write Hits"). A write hit (W set in the tag)
        /// updates the cached bytes; a write miss invalidates the line
        /// (Programmer's Model 7.4), and so does a write that faults in the MMU
        /// (<see cref="Sun4cCacheArrays.DropRefusedWrite"/>).
        /// </remarks>
        /// <param name="virtualAddress">
        /// The address the CPU presents.
        /// </param>
        /// <param name="asi">
        /// 0x0A or 0x0B (or 0x08 and 0x09 by STA).
        /// </param>
        /// <param name="sizeBytes">
        /// 1, 2 or 4.
        /// </param>
        /// <param name="value">
        /// The data, right-aligned.
        /// </param>
        /// <param name="fault">
        /// The translation fault, if any.
        /// </param>
        /// <returns>
        /// <c>false</c> on a translation fault.
        /// </returns>
        private bool MemoryWrite(uint virtualAddress, int asi, int sizeBytes, uint value, out TranslationFault fault)
        {
            if (!_mmu.Translate(virtualAddress, AccessKind.Write, asi, out uint pa, out int space, out fault))
            {
                if (_cache.Enabled) _cache.DropRefusedWrite(virtualAddress);
                return false;
            }
            if (_cache.Enabled)
            {
                bool supervisor = asi == AsiSupervisorInstruction || asi == AsiSupervisorData;
                _cache.WriteThrough(virtualAddress, supervisor, _mmu.Context, sizeBytes, value, IsStoreDouble(_cpu.State.IR),
                    cacheable: (_mmu.LastPte & (uint)Sun4cPteBits.NonCacheable) == 0);
            }
            switch (sizeBytes)
            {
                case 1: _bus.WritePhysical(pa, space, (byte)value); break;
                case 2: _bus.WritePhysical16(pa, space, (ushort)value); break;
                default: _bus.WritePhysical32(pa, space, value); break;
            }
            return true;
        }

        /// <summary>
        /// Reads a whole line from memory into the cache and returns the part the CPU asked for.
        /// </summary>
        /// <remarks>
        /// The word the CPU asked for is read first and the rest follow in order, wrapping at the
        /// end of the line (S4-Cache, "Cache Fills"). A parity error on any word latches SER and
        /// SEVAR with the CPU's address and traps, and the line is loaded all the same
        /// (Programmer's Model, parity register notes). The tag takes the context register and the
        /// page's W and S bits (Programmer's Model 7.3). A line never crosses a 4 KB page, so the
        /// physical addresses of its words are contiguous.
        /// </remarks>
        /// <param name="virtualAddress">
        /// The address of the read that missed.
        /// </param>
        /// <param name="pa">
        /// Its physical address.
        /// </param>
        /// <param name="space">
        /// Its bus space.
        /// </param>
        /// <param name="sizeBytes">
        /// 1, 2 or 4.
        /// </param>
        /// <param name="pte">
        /// The page table entry the translation used.
        /// </param>
        /// <returns>
        /// The data the CPU asked for, right-aligned.
        /// </returns>
        private uint FillLine(uint virtualAddress, uint pa, int space, int sizeBytes, uint pte)
        {
            int lineBytes = _cache.LineBytes;
            int words = lineBytes >> 2;
            uint lineOffsetMask = (uint)lineBytes - 1;
            uint linePa = pa & ~lineOffsetMask;
            int first = (int)((pa & lineOffsetMask) >> 2);
            _fillInProgress = true;
            try
            {
                for (int i = 0; i < words; i++)
                {
                    int w = (first + i) & (words - 1);
                    _fillWords[w] = _bus.ReadPhysical32(linePa + (uint)(w << 2), space);
                }
            }
            finally
            {
                _fillInProgress = false;
            }
            _cache.Fill(virtualAddress, _mmu.Context,
                (pte & (uint)Sun4cPteBits.Write) != 0,
                (pte & (uint)Sun4cPteBits.System) != 0,
                new ReadOnlySpan<uint>(_fillWords, 0, words));

            uint word = _fillWords[first];
            switch (sizeBytes)
            {
                case 1: return (word >> (int)((3 - (pa & 3)) * 8)) & 0xFF;
                case 2: return (word >> (int)((2 - (pa & 2)) * 8)) & 0xFFFF;
                default: return word;
            }
        }

        /// <summary>
        /// One read on the physical bus, of the access's size.
        /// </summary>
        /// <param name="pa">
        /// Physical address.
        /// </param>
        /// <param name="space">
        /// Bus space.
        /// </param>
        /// <param name="sizeBytes">
        /// 1, 2 or 4.
        /// </param>
        /// <returns>
        /// The data, right-aligned.
        /// </returns>
        private uint BusRead(uint pa, int space, int sizeBytes)
        {
            switch (sizeBytes)
            {
                case 1: return _bus.ReadPhysical(pa, space);
                case 2: return _bus.ReadPhysical16(pa, space);
                default: return _bus.ReadPhysical32(pa, space);
            }
        }

        /// <summary>
        /// <c>true</c> when the instruction is a store double, which never hits the cache
        /// (S4-Cache, "Cache Hits"): STD, STDA, STDFQ, STDF, STDCQ, STDC (SPARC V8 Appendix F op3).
        /// </summary>
        /// <param name="ir">
        /// The instruction in progress.
        /// </param>
        /// <returns>
        /// Whether it stores a doubleword.
        /// </returns>
        private static bool IsStoreDouble(uint ir)
        {
            if ((ir >> 30) != 3) return false;
            switch ((ir >> 19) & 0x3F)
            {
                case 0x07:
                case 0x17:
                case 0x26:
                case 0x27:
                case 0x36:
                case 0x37:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Throws on a model whose cache line size is not known (ELC, SLC).
        /// </summary>
        private void ThrowIfCacheUnknown()
        {
            if (!_cacheGeometryKnown)
            {
                throw new NotSupportedException(
                    $"{_config.ConfigId}: the cache line size of this model is not known (Sun4cMachineConfig.CacheLineBytes), so its cache is not modelled.");
            }
        }

        // ── Alternate-space decode (spec §1, §2) ───────────────────────────

        private uint AsiRead(uint address, int asi, int sizeBytes)
        {
            switch (asi)
            {
                case AsiControl:
                    return ReadControlSpace(address, sizeBytes);
                case AsiSegmentMap:
                    return _mmu.ReadSegmap(address);
                case AsiPageMap:
                    // Page map entries are words (PDF p29); a byte access reads one byte of one.
                    return sizeBytes == 4 ? _mmu.ReadPte(address) : ReadPageMapPart(address, sizeBytes);
                case AsiFlushSegment:
                case AsiFlushPage:
                case AsiFlushContext:
                    // Flushes are stores (PDF p30). A load from a flush ASI is not described.
                    return UndefinedAsiAccess(address, asi, isRead: true);
                default:
                    if ((uint)(asi - AsiUserInstruction) <= 3u)
                    {
                        return DeviceSpaceRead(address, asi, sizeBytes);
                    }
                    return UndefinedAsiAccess(address, asi, isRead: true);
            }
        }

        private bool TryHardwareFlush(uint address, int asi, int sizeBytes)
        {
            Sun4cCacheFlushKind kind;
            switch (asi)
            {
                case AsiHardwareFlushSegment: kind = Sun4cCacheFlushKind.Segment; break;
                case AsiHardwareFlushPage: kind = Sun4cCacheFlushKind.Page; break;
                case AsiHardwareFlushContext: kind = Sun4cCacheFlushKind.Context; break;
                case AsiHardwareFlushAny: kind = Sun4cCacheFlushKind.Any; break;
                default: return false;
            }
            _cache.FlushPageOfLines(kind, address, sizeBytes, _mmu.Context);
            return true;
        }

        private void AsiWrite(uint address, int asi, int sizeBytes, uint value)
        {
            switch (asi)
            {
                case AsiControl:
                    WriteControlSpace(address, sizeBytes, value);
                    return;
                case AsiSegmentMap:
                    // "Half and fullword stores will work but are not recommended" (PDF p29);
                    // the entry is the low byte of the stored value.
                    _mmu.WriteSegmap(address, (byte)value);
                    return;
                case AsiPageMap:
                    if (sizeBytes == 4) _mmu.WritePte(address, value);
                    else WritePageMapPart(address, sizeBytes, value);
                    return;
                case AsiFlushSegment:
                    _cache.Flush(Sun4cCacheFlushKind.Segment, address, sizeBytes, _mmu.Context);
                    return;
                case AsiFlushPage:
                    _cache.Flush(Sun4cCacheFlushKind.Page, address, sizeBytes, _mmu.Context);
                    return;
                case AsiFlushContext:
                    // The cache is write-through (PDF p29), so memory never lacks data a line
                    // holds; a flush shows only in the tags (S4-Cache page 19).
                    _cache.Flush(Sun4cCacheFlushKind.Context, address, sizeBytes, _mmu.Context);
                    return;
                default:
                    if ((uint)(asi - AsiUserInstruction) <= 3u)
                    {
                        DeviceSpaceWrite(address, asi, sizeBytes, value);
                        return;
                    }
                    if (_config.CacheRules == Sun4cCacheRules.SparcStation2 && TryHardwareFlush(address, asi, sizeBytes))
                    {
                        return;
                    }
                    UndefinedAsiAccess(address, asi, isRead: false);
                    return;
            }
        }

        /// <summary>
        /// LDA with ASI 0x08-0x0B: an ordinary translated load in that space (spec §1).
        /// </summary>
        private uint DeviceSpaceRead(uint address, int asi, int sizeBytes)
        {
            AccessKind kind = asi <= 0x09 ? AccessKind.InstructionFetch : AccessKind.Read;
            if (!MemoryRead(address, kind, asi, sizeBytes, out uint value, out _))
            {
                _cpu.SignalAccessError();
                return 0;
            }
            return value;
        }

        /// <summary>
        /// STA with ASI 0x08-0x0B: an ordinary translated store in that space (spec §1).
        /// </summary>
        private void DeviceSpaceWrite(uint address, int asi, int sizeBytes, uint value)
        {
            if (!MemoryWrite(address, asi, sizeBytes, value, out _))
            {
                _cpu.SignalAccessError();
            }
        }

        /// <summary>
        /// An ASI the Sun-4c does not define (spec §1, "Not in the documents"). Fails loudly: a logged defect and a data access trap.
        /// </summary>
        private uint UndefinedAsiAccess(uint address, int asi, bool isRead)
        {
            Logger.Log(
                $"[Sun4c] {(isRead ? "load from" : "store to")} undefined ASI 0x{asi:X2} at 0x{address:X8}, PC=0x{_cpu.State.PC:X8}: not modelled, behaviour not in the documents",
                Logger.LogLevel.Error);
            _cpu.SignalAccessError();
            return 0;
        }

        private uint ReadPageMapPart(uint address, int sizeBytes)
        {
            uint value = _mmu.ReadPagemapByte(address);
            if (sizeBytes == 2)
            {
                value = (value << 8) | _mmu.ReadPagemapByte(address + 1);
            }
            return value;
        }

        private void WritePageMapPart(uint address, int sizeBytes, uint value)
        {
            if (sizeBytes == 2)
            {
                _mmu.WritePagemapByte(address, (byte)(value >> 8));
                _mmu.WritePagemapByte(address + 1, (byte)value);
                return;
            }
            _mmu.WritePagemapByte(address, (byte)value);
        }

        // ── Control space (ASI 0x02), register picked by A31:28 (spec §2, PDF p11) ──

        private uint ReadControlSpace(uint address, int sizeBytes)
        {
            switch (address & 0xF000_0000u)
            {
                case 0x0000_0000u:
                    // The IDPROM's place on other Sun-4s. On the Sun-4c "a timeout will occur".
                    return ControlSpaceTimeout(address, isWrite: false);
                case 0x3000_0000u:
                    // A0 = 0 reads the MMU copy, A0 = 1 the cache chip's copy (PDF p28).
                    // STBA writes both, so they always hold the same value.
                    return _mmu.Context;
                case 0x4000_0000u:
                    return _systemEnable.Register;
                case 0x6000_0000u:
                    return _mmu.ErrorRegisters.Read(address & _errorRegisterOffsetMask, sizeBytes);
                case 0x7000_0000u:
                    // Diagnostic register: "Any access ... will be ignored (with an ACK)"
                    // (PDF p232). The value a load sees is not stated; still to settle in step 4.
                    return 0;
                case 0x8000_0000u:
                    ThrowIfCacheUnknown();
                    return _cache.ReadTag(address, sizeBytes);
                case 0x9000_0000u:
                    ThrowIfCacheUnknown();
                    return _cache.ReadData(address, sizeBytes);
                case 0xF000_0000u:
                    return _sccConsole.ReadByte(SerialBypassAddress(address));
                default:
                    throw ReservedControlSpace(address, isWrite: false);
            }
        }

        private void WriteControlSpace(uint address, int sizeBytes, uint value)
        {
            switch (address & 0xF000_0000u)
            {
                case 0x0000_0000u:
                    ControlSpaceTimeout(address, isWrite: true);
                    return;
                case 0x3000_0000u:
                    _mmu.Context = (byte)value;
                    return;
                case 0x4000_0000u:
                    _systemEnable.Write((byte)value);
                    if (_systemEnable.CacheEnabled) ThrowIfCacheUnknown();
                    _cache.SetCacheEnabled(_systemEnable.CacheEnabled);
                    return;
                case 0x6000_0000u:
                    _mmu.ErrorRegisters.Write(address & _errorRegisterOffsetMask, sizeBytes, value);
                    return;
                case 0x7000_0000u:
                    // "Writes are ignored and do not time out" (PDF p11).
                    return;
                case 0x8000_0000u:
                    ThrowIfCacheUnknown();
                    _cache.WriteTag(address, sizeBytes, value);
                    return;
                case 0x9000_0000u:
                    ThrowIfCacheUnknown();
                    _cache.WriteData(address, sizeBytes, value);
                    return;
                case 0xF000_0000u:
                    _sccConsole.WriteByte(SerialBypassAddress(address), (byte)value);
                    return;
                default:
                    throw ReservedControlSpace(address, isWrite: true);
            }
        }

        /// <summary>
        /// A control-space slot the Programmer's Model lists as reserved on the SPARCstation 1
        /// (A31:28 = 0x1, 0x2, 0x5, 0xA to 0xE; spec section 2, PDF p11). The documents do not say
        /// what an access there does, so it is not modelled.
        /// </summary>
        /// <param name="address">
        /// The control-space address.
        /// </param>
        /// <param name="isWrite">
        /// The access was a store.
        /// </param>
        /// <returns>
        /// The exception to throw.
        /// </returns>
        private static InvalidOperationException ReservedControlSpace(uint address, bool isWrite)
        {
            return new InvalidOperationException(
                $"Sun-4c control space {(isWrite ? "store to" : "load from")} reserved slot 0x{address:X8}: not described by the documents, not modelled");
        }

        /// <summary>
        /// Serial port MMU bypass (ASI 2, 0xF0000000, byte access, A[2:1] used): it reaches
        /// the serial SCC, with the same byte layout as its OBIO window — +0 B control,
        /// +2 B data, +4 A control, +6 A data (spec §2).
        /// </summary>
        private static uint SerialBypassAddress(uint address) => Sun4cScc1Base + (address & 0x6u);

        /// <summary>
        /// A control-space cycle nobody answers: SER timeout and a precise data access trap.
        /// </summary>
        private uint ControlSpaceTimeout(uint address, bool isWrite)
        {
            _mmu.ErrorRegisters.LatchSync(Sun4cSyncErrorBits.Timeout, address, isWrite);
            _cpu.SignalAccessError();
            return 0;
        }

        // ── Construction ───────────────────────────────────────────────────

        /// <summary>
        /// Bundle of artefacts the ctor needs to construct in one pass — the
        /// system bus, the SPARC CPU bound to it, the backing byte[] arrays for
        /// RAM and PROM, and every chip that sits on the bus. They are all built
        /// before the bus is materialised.
        /// </summary>
        private readonly struct Sun4cBootBundle
        {
            public readonly SystemBus.SystemBus Bus;
            public readonly SPARCCpu Cpu;
            public readonly byte[] RamData;
            public readonly byte[] PromData;
            public readonly Sun4cEprom Eprom;
            public readonly SunESPBoard? Esp;
            public readonly SunSbusFramebuffer? DisplayCard;
            public readonly SunSbusFramebuffer? OnboardDisplay;
            public readonly Z8530SCC SccConsole;
            public readonly Z8530SCC SccKeyboard;
            public readonly Mostek48T02 Nvram;
            public readonly Sun4cInterruptRegister IntReg;
            public readonly Sun4cAuxIO AuxIo;
            public readonly Sun4cCounterTimer CounterTimer;
            public readonly Sun4cParityRegister Parity;
            public readonly Intel82072 Fdc;
            public readonly Am79C30A? Audio;
            public readonly SunLance? Lance;
            public readonly bool PromLoaded;

            public Sun4cBootBundle(SystemBus.SystemBus bus, SPARCCpu cpu, byte[] ramData, byte[] promData,
                                   Sun4cEprom eprom, SunESPBoard? esp, SunSbusFramebuffer? displayCard, SunSbusFramebuffer? onboardDisplay,
                                   Z8530SCC sccConsole, Z8530SCC sccKeyboard,
                                   Mostek48T02 nvram, Sun4cInterruptRegister intReg,
                                   Sun4cAuxIO auxIo, Sun4cCounterTimer counterTimer,
                                   Sun4cParityRegister parity, Intel82072 fdc, Am79C30A? audio,
                                   SunLance? lance, bool promLoaded)
            {
                Bus = bus;
                Cpu = cpu;
                RamData = ramData;
                PromData = promData;
                Eprom = eprom;
                Esp = esp;
                DisplayCard = displayCard;
                OnboardDisplay = onboardDisplay;
                SccConsole = sccConsole;
                SccKeyboard = sccKeyboard;
                Nvram = nvram;
                IntReg = intReg;
                AuxIo = auxIo;
                CounterTimer = counterTimer;
                Parity = parity;
                Fdc = fdc;
                Audio = audio;
                Lance = lance;
                PromLoaded = promLoaded;
            }
        }

        /// <summary>
        /// Allocate RAM + PROM, build every on-board chip at its physical address in
        /// its space (spec §5), then construct the SPARC CPU on the finished bus.
        /// </summary>
        private static Sun4cBootBundle BuildBundle(Sun4cMachineConfig config, byte[]? promImage)
        {
            // EPROM contents: the image, 0xFF past its end (an erased EPROM reads all ones).
            byte[] promData = new byte[config.PromSize];
            for (int i = 0; i < promData.Length; i++) promData[i] = 0xFF;
            if (promImage != null && promImage.Length > 0)
            {
                int copyLen = promImage.Length < promData.Length ? promImage.Length : promData.Length;
                for (int i = 0; i < copyLen; i++) promData[i] = promImage[i];
            }

            // RAM byte[] starts zeroed. One contiguous block from PA 0; the per-model
            // set layout (holes, 4 MB repeats) is step 7 of TODO.md.
            byte[] ramData = new byte[config.RamSizeBytes];
            uint ramEnd = config.RamSizeBytes - 1;
            Sun4cEprom eprom = new Sun4cEprom(Sun4cPromBase, promData);

            // ── SBus slot 0 (on-board) ──────────────────────────────────
            SunESPBoard? esp = null;
            if (config.HasScsi)
            {
                // The chip is told the clock it is ticked at (the CPU clock, see the scheduler
                // section of the constructor), so its time accounting and the scheduler agree.
                esp = new SunESPBoard(Sun4cEspRegBase, Sun4cEspRegLen, "esp", Sun4cEspDmaBase, espClockHz: (int)config.CpuClockHz);
                // The board ships with no SCSI targets. The machine's "scsi0" storage slot
                // (RegisterScsiStorageSlot) creates one per mounted disk image.
            }
            byte[] slot0Id =
            {
                (byte)(Sun4cSlot0IdWord >> 24), unchecked((byte)(Sun4cSlot0IdWord >> 16)),
                unchecked((byte)(Sun4cSlot0IdWord >> 8)), unchecked((byte)Sun4cSlot0IdWord),
            };

            // ── SCC console + keyboard SCCs ─────────────────────────────
            //   SCC0 at 0xF0000000 — keyboard channel A + mouse channel B
            //   SCC1 at 0xF1000000 — console ttya channel A + ttyb channel B
            // Byte layout +0 B control, +2 B data, +4 A control, +6 A data (PDF p17-18),
            // so channelPin = A2 and dataCommandPin = A1.
            Z8530SCC sccKeyboard = new Z8530SCC("scc-keyboard", channelPin: 2, dataCommandPin: 1);
            sccKeyboard.SetAddressRange(Sun4cScc0Base, Sun4cScc0Base + 0x0F);
            Z8530SCC sccConsole = new Z8530SCC("scc-console", channelPin: 2, dataCommandPin: 1);
            sccConsole.SetAddressRange(Sun4cScc1Base, Sun4cScc1Base + 0x0F);

            // ── Other on-board I/O ──────────────────────────────────────
            Mostek48T02 nvram = new Mostek48T02(nvramSize: 2048, startAddress: Sun4cClockBase);
            Sun4cInterruptRegister intReg = new Sun4cInterruptRegister(Sun4cIntRegBase);
            Sun4cAuxIO auxio = new Sun4cAuxIO(Sun4cAuxioBase);
            Sun4cCounterTimer counterTimer = new Sun4cCounterTimer(Sun4cCounterBase);
            Sun4cParityRegister parity = new Sun4cParityRegister(Sun4cParityBase, config.HasMemoryErrorRegister);
            Intel82072 fdc = new Intel82072(Sun4cFdcBase, Sun4cFdcWindowBytes);
            Am79C30A? audio = config.HasAudio ? new Am79C30A(Sun4cAudioBase) : null;
            SunLance? lance = config.HasLance ? new SunLance(Sun4cLanceBase, Sun4cLanceRegLen, "lance") : null;

            // ── Framebuffer card ────────────────────────────────────────
            // A model with its framebuffer on the board (IPX, IPC) starts with slot 1 empty.
            SunSbusFramebuffer? displayCard = null;
            SunSbusFramebuffer? onboardDisplay = null;
            if (!config.DisplayOnBoard)
            {
                displayCard = BuildDisplayCard(config.DefaultDisplay);
            }
            else if (config.DefaultDisplay == Sun4cDisplayType.CgSix)
            {
                // ── On-board framebuffer at slot 3 (IPX GX) ─────────────
                // Its driver is in the boot PROM, so it has no FCode PROM of its own.
                onboardDisplay = SunSbusFramebuffer.CreateCgSix(Sun4cSbusSlot3Base, "cgsix (on board)", promSize: 0);
            }
            else if (config.DefaultDisplay == Sun4cDisplayType.BwTwo)
            {
                // ── On-board framebuffer at slot 3 (IPC bwtwo) ──────────
                onboardDisplay = SunSbusFramebuffer.CreateBwTwo(Sun4cSbusSlot3Base, "bwtwo (on board)");
            }
            else
            {
                throw new NotSupportedException(
                    "Sun4cMachine: no on-board " + config.DefaultDisplay + " framebuffer is modelled; only the IPX GX (cgsix) and the IPC bwtwo.");
            }

            // ── Bus: one space per PTE type (spec §3, §5) ───────────────
            SpaceMemoryBuilder obio = new MachineBuilder()
                .WithCpuType(CpuArchitecture.SPARC)
                .Memory()
                .Space((int)Sun4cMemorySpace.OBMEM, "OBMEM")
                    .Ram(0x0000_0000, ramEnd, ramData, "Main RAM")
                .Space((int)Sun4cMemorySpace.OBIO, "OBIO")
                    // The whole 0xF6xxxxxx slot reaches the EPROM, addressed by the VA
                    // (CS p21, p236); Sun4cMMU hands back the address inside this window.
                    // A device rather than a fast region, so that every byte cycle on the
                    // 8-bit port is seen and charged (Sun4cEprom).
                    // First in the list: the bus asks the devices in this order, for each byte,
                    // and no other device is read as often.
                    .Device(eprom, "EPROM")
                    .Chip(sccKeyboard, "SCC0 (keyboard/mouse)")
                    .Chip(sccConsole, "SCC1 (serial)")
                    .Chip(nvram, "MK48T02 NVRAM/TOD")
                    .Chip(counterTimer, "Counter/timers")
                    .Chip(parity, "Memory error register")
                    .Chip(intReg, "Interrupt register")
                    .Chip(fdc, "Intel 82072 floppy controller")
                    .Chip(auxio, "Auxiliary I/O")
                    .Rom(Sun4cSbusSlot0Base, Sun4cSbusSlot0Base + 3, slot0Id, "SBus slot 0 ID");

            if (audio != null)
            {
                obio.Chip(audio, "AMD 79C30A audio");
            }

            if (lance != null)
            {
                obio.Chip(lance, "AMD Am7990 LANCE");
            }

            if (esp != null)
            {
                obio.Chip(esp, "ESP")
                    .Device(esp.DmaRegisters, "ESP DMA registers");
            }

            // The card's FCode PROM comes later, from the media folder (InstallCardProm).
            if (displayCard != null)
            {
                obio.Chip(displayCard.Chip, DisplayDeviceName)
                    .Device(displayCard.VideoMemory, DisplayVramDeviceName);
            }

            if (onboardDisplay != null)
            {
                obio.Chip(onboardDisplay.Chip, OnboardDisplayDeviceName)
                    .Device(onboardDisplay.VideoMemory, OnboardDisplayVramDeviceName);
            }

            SystemBus.SystemBus bus = obio
                // VMEbus page types: no Sun-4c has a VMEbus; every access times out.
                .Space((int)Sun4cMemorySpace.VME_D16, "Type 2 (VME, absent)")
                .Space((int)Sun4cMemorySpace.VME_D32, "Type 3 (VME, absent)")
                .Build();

            // Endian flows automatically when SPARCCpu is constructed below —
            // CpuBase reads it from the [CpuDescription] attribute and pushes
            // it to bus.SetEndian. No machine-level override needed.
            SPARCCpu cpu = new SPARCCpu(bus, config.IsSparcV8 ? CpuLevel.CY7C601 : CpuLevel.MB86900);
            cpu.Timing = config.CpuTiming;
            cpu.Fpu = config.Fpu;
            return new Sun4cBootBundle(bus, cpu, ramData, promData, eprom, esp, displayCard, onboardDisplay, sccConsole, sccKeyboard,
                                       nvram, intReg, auxio, counterTimer, parity, fdc, audio, lance,
                                       promLoaded: promImage != null && promImage.Length > 0);
        }

        /// <summary>
        /// Build one framebuffer card for SBus slot 1, at its addresses in the slot.
        /// </summary>
        /// <param name="type">
        /// The card to build.
        /// </param>
        /// <returns>
        /// The card, without its FCode PROM; null for <c>Sun4cDisplayType.None</c>.
        /// </returns>
        private static SunSbusFramebuffer? BuildDisplayCard(Sun4cDisplayType type)
        {
            switch (type)
            {
                case Sun4cDisplayType.BwTwo:
                    return SunSbusFramebuffer.CreateBwTwo(Sun4cSbusSlot1Base, "bwtwo");
                case Sun4cDisplayType.CgThree:
                    return SunSbusFramebuffer.CreateCgThree(Sun4cSbusSlot1Base, "cgthree", SunSbusFramebuffer.CgThreePromSize);
                case Sun4cDisplayType.CgSix:
                    return SunSbusFramebuffer.CreateCgSix(Sun4cSbusSlot1Base, "cgsix", SunSbusFramebuffer.TurboGxPlusPromSize);
                case Sun4cDisplayType.None:
                default:
                    return null;
            }
        }

        /// <summary>
        /// Put the slot 1 card's FCode PROM on the bus at card offset 0, when the card has one in the
        /// media folder.
        /// </summary>
        /// <remarks>
        /// The cgthree and the cgsix have a known card PROM (<see cref="CardPromFiles"/>). With no file, card
        /// offset 0 stays unmapped and an access to it times out, as an SBus slot with nothing behind
        /// that address does; the boot PROM then reports the card as an unknown device. A file of
        /// the wrong size is refused rather than padded.
        /// </remarks>
        /// <exception cref="InvalidDataException">
        /// Thrown when the card PROM file is not the size of the card's PROM.
        /// </exception>
        private void InstallCardProm()
        {
            if (_romsRoot == null || _displayCard == null || !_displayCard.NeedsProm) return;
            string card = _displayCard.Chip.Name;
            string[] files = CardPromFiles(_displayType);
            if (!MachineBase.TryLoadFirmwareByFilename(typeof(Sun4cMachine), _romsRoot, files,
                                                       out byte[] image, out string path))
            {
                Logger.Log($"[Sun4c] {_config.DisplayName}: no {card} card PROM ({files[0]}) in {_romsRoot}; "
                           + "the boot PROM will not recognise the card", Logger.LogLevel.Warning);
                return;
            }
            _displayCard.FitProm(image, path);
            _bus.GetSpaceMapper((int)Sun4cMemorySpace.OBIO).InstallDevice(_displayCard.Prom!, CardPromDeviceName);
            Logger.Log($"[Sun4c] {_config.DisplayName}: {card} card PROM loaded from {path}", Logger.LogLevel.Information);
        }

        /// <summary>
        /// The files a slot 1 card's FCode PROM can be in.
        /// </summary>
        /// <param name="type">
        /// The card.
        /// </param>
        /// <returns>
        /// The file names, the first choice first; empty when no PROM of the card is known.
        /// </returns>
        private static string[] CardPromFiles(Sun4cDisplayType type)
        {
            return type switch
            {
                Sun4cDisplayType.CgThree => s_cgThreeCardPromFiles,
                Sun4cDisplayType.CgSix => s_cgSixCardPromFiles,
                _ => Array.Empty<string>(),
            };
        }

        /// <summary>
        /// Connects a framebuffer's lines to the board: its interrupt to level 7, and the machine's
        /// time to the cgsix.
        /// </summary>
        /// <remarks>
        /// The cgthree and the bwtwo have the S4-Video chip. The GX drives SBIRQ5* (Single Chip GX/TGX
        /// Theory of Operations, Sun, July 1993), which is level 7 too. The cgsix counts its raster from the machine's time, so a program that
        /// waits for the vertical sync in its THC sees it come and go. A card taken out of
        /// its slot is not ticked any more, so its old connection cannot raise anything.
        /// </remarks>
        /// <param name="framebuffer">
        /// The framebuffer, or null for none.
        /// </param>
        private void ConnectFramebuffer(SunSbusFramebuffer? framebuffer)
        {
            switch (framebuffer?.Chip)
            {
                case SunCgThree cgThree:
                    cgThree.OnIRQ += _intReg.SetVideoPending;
                    break;
                case SunBwTwo bwTwo:
                    bwTwo.OnIRQ += _intReg.SetVideoPending;
                    break;
                case SunCgSix cgSix:
                    cgSix.TimeSource = ReadEmulatedNanoseconds;
                    cgSix.OnIRQ += _intReg.SetVideoPending;
                    break;
            }
        }

        private long ReadEmulatedNanoseconds() => DeviceScheduler?.CurrentTime.Nanoseconds ?? 0;

        /// <summary>
        /// Ticks whichever framebuffer card is in slot 1 at its vertical sync.
        /// </summary>
        /// <remarks>
        /// The scheduler cannot drop a device, and the <c>display</c> option swaps the card after
        /// construction, so the scheduler holds this forwarder and the forwarder holds the machine.
        /// </remarks>
        private sealed class FramebufferVsync : ISchedulableDevice
        {
            private readonly Sun4cMachine _machine;

            /// <summary>
            /// Forward vertical-sync ticks to the card <paramref name="machine"/> has fitted.
            /// </summary>
            /// <param name="machine">
            /// The machine whose card is ticked.
            /// </param>
            public FramebufferVsync(Sun4cMachine machine)
            {
                _machine = machine;
            }

            /// <summary>
            /// Tick the fitted card.
            /// </summary>
            /// <param name="tick">
            /// The scheduler tick.
            /// </param>
            public void Clock(in SchedulerTick tick)
            {
                _machine._displayCard?.Clock(tick);
                _machine._onboardDisplay?.Clock(tick);
            }
        }

        // One turn of the shared run loop (MachineBase.RunScheduled).
        private readonly struct BoardStep : IScheduledCpuStep
        {
            private readonly Sun4cMachine _machine;

            public BoardStep(Sun4cMachine machine) => _machine = machine;

            public void Execute() => _machine.Step();
        }
    }
}
