//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Cpu;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Memory;
using RetroCore.Abstractions.Printing;
using RetroCore.Abstractions.Storage;
using RetroCore.Adapters.Console.Zilog;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Amd;
using RetroCore.Chips.NationalSemi;
using RetroCore.Chips.Sun;
using RetroCore.Chips.Sun.SCSI;
using RetroCore.Devices.SCSI;
using RetroCore.Chips.ThreeCom;
using RetroCore.Chips.Zilog.SCC.Z8530;
using RetroCore.Common;
using RetroCore.CPU.Base;
using RetroCore.CPU.MC68K;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Console;
using RetroCore.Machines.Base.Help;
using RetroCore.Machines.Base.Network;
using RetroCore.Machines.Base.Scheduler;
using RetroCore.Machines.Sun2.Mmu;
using RetroCore.SystemBus;

// References (this machine emulation has been inspired by):
//   * https://github.com/sigurbjornl/emulator-sun-2
//   * https://github.com/lisper/emulator-sun-2/blob/master/sim/sun2.c
//   * https://github.com/mamedev/mame/blob/master/src/mame/sun/sun2.cpp
//   * Engineering Manual for Sun 2/50, Oct 1984:
//     https://bitsavers.org/pdf/sun/sun2/2_50/Engineering_Manual_for_Sun_2_50_Oct84.pdf

namespace RetroCore.Machines.Sun2
{
    /// <summary>
    /// Sun-2 family workstation emulator (MC68010 @ 10 MHz, 24-bit virtual
    /// addressing via Sun-2 MMU, 4 MB RAM ceiling). Single <see
    /// cref="MachineAttribute"/> class covers both within-family variants
    /// (Sun-2/50 VMEbus desktop, Sun-2/120 Multibus deskside) via the
    /// constructor <c>configId</c> and the
    /// <see cref="Sun2MachineConfig"/> enum-variant pattern documented in
    /// <c>src/docs/architecture/sun2-machine-port-briefing.md</c>.
    /// </summary>
    /// <remarks>
    /// <para>Sun-2 layered architecture (per the Sun-2 Engineering Manual):</para>
    /// <list type="bullet">
    ///   <item><description><b>CPU layer</b> — MC68010 with bus-error / system-enable / diag / IDPROM registers exposed via FC=3 MOVS instructions.</description></item>
    ///   <item><description><b>MMU layer</b> — proprietary Sun-2 MMU providing virtual / physical address spaces, address translation, protection, and sharing (two context registers — one user, one system).</description></item>
    ///   <item><description><b>Device layer</b> — main memory, system bus (VMEbus or Multibus), I/O devices (Z8530 SCC, MM58167B RTC, Sun-2 Multibus SCSI board, 3C400 Ethernet, SunBwTwo framebuffer).</description></item>
    /// </list>
    /// <para>Built on the canonical <see cref="RetroCore.SystemBus.SystemBus"/>
    /// + <see cref="MachineBuilder"/>. The MMU is plugged into the CPU via
    /// <c>CpuState.Translator</c> / <c>CpuState.PhysicalBus</c> (the Option-E
    /// architecture). At construction Translator is null — the CPU boots
    /// through the flat-bus surface where PROM is aliased into the reset-
    /// vector region; once PROM POST programs the MMU and writes the
    /// system-enable register, future commits will toggle Translator over
    /// to <see cref="Sun2MMU"/>.</para>
    /// </remarks>
    [MachineHelp("Sun", "Sun2")]
    [Machine(
        // The Sun abort key, shown in a host's window title (text kept beside the key mapping).
        KeyHints = new[] { RetroCore.Chips.Sun.SunKeyboardMapper.AbortKeyHint },
        // F11 is the Sun L1 (Stop) key: a host window gives it to the machine and keeps it off full screen.
        ClaimedHostKeys = new[] { RetroCore.Abstractions.Input.HostKey.F11 },
        CpuClockHz = 10_000_000,
        FolderName = "Sun2",
        WindowTitle = "Sun-2 Workstation Emulator",
        Description = "Sun-2/120, Multibus deskside: 10 MHz MC68010, Sun-2 MMU, black-and-white screen, SCSI disk and tape, 3Com Ethernet.",
        Id = "sun2",
        DisplayName = "Sun-2",
        Family = "MC68K",
        Vendor = "Sun Microsystems",
        ScreenWidth = 1152,
        ScreenHeight = 900,
        XFactor = 1,
        YFactor = 1,
        Tags = new[] { "sun", "sun-2", "mc68010", "workstation" })]
    // HardDisks, like the Sun-3: the SCSI targets are hard disks (the slot's "disk" device kind is
    // MachineMediaType.HardDisks). Hard disks live in their own folder, "HardDisks", apart from
    // floppies, so a disk image can never be mounted in the wrong kind of drive.
    [MediaDirectory(MachineMediaType.HardDisks, "HardDisks", "Sun-2 SCSI disk images")]
    [MediaDirectory(MachineMediaType.Tapes, "Tapes", "Sun-2 SCSI QIC tape images")]
    [MediaDirectory(MachineMediaType.OpticalDisks, "CD", "Sun-2 SCSI CD-ROM images (.iso)")]
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "Sun-2 PROM images")]
    // The boot PROM is REQUIRED and there are no bytes of it in the code: it is a file in the ROMs
    // folder (or one picked in the ROM Manager). This class is the Sun-2/120 (Multibus), which
    // takes the Rev 1.0F image, or else the Rev R image. With no good file the PROM is empty (all
    // zero bytes), the slot is reported missing in the ROM report, and the host tells the user
    // which file to put where. [MachineRom] is not inherited: the Sun-2/50 (Sun2Variants.cs)
    // declares its own slot for the VMEbus PROM.
    [MachineRom(PromSlot, Required = true,
        Description = "Sun-2/120 Multibus boot PROM: Rev 1.0F (Sun2_multi_bootrom_10f.bin, 64 KB) or Rev R (Sun2_multi_bootrom_R.bin, 32 KB).",
        Files = new[] { MultibusPromFilename, MultibusPromAltFilename },
        Sizes = new[] { 65536, 32768 },
        Md5 = new[] { "04b2f4a8ca50b7eb470cade5f8febf78", "ff07ea27859ea275e0789edc1cfa057f" })]
    // Not sealed: the Sun-2/50 is a thin subclass with its own catalogue entry (Sun2Variants.cs).
    [MachineOption(Tab = MachineOptionTab.Ports, Name = EthernetOption, Default = EthernetFitted,
        Values = EthernetFitted + "|" + EthernetNone,
        RequiresReset = true,
        Description = "The Ethernet board of the Multibus models: 3com = 3Com 3C400 (ec0); none = no board. With the board and no bootable disk, the boot PROM waits for a server on the network and does not try the tape.")]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = HostNetworkOptions.Net, Default = "none",
        Values = HostNetworkOptions.NetValues,
        ValueLabels = HostNetworkOptions.NetValueLabels,
        ValueDescriptions = HostNetworkOptions.NetValueDescriptions,
        ValueParameters = HostNetworkOptions.NetValueParameters,
        RequiresReset = false,
        Description = "Host networking for the 3Com Ethernet board (ec0) of the Multibus models: none = no wire (transmits dropped); pcap = bridge a real host adapter (needs a pcap driver; pick the adapter with net-device)."
            + HostNetworkOptions.PcapHelp)]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = HostNetworkOptions.NetDevice, Default = "",
        RequiresReset = false,
        DynamicValues = "ethernet-adapters",
        Description = "When net=pcap, the host adapter to bind to — pick from the live list the host provides (its real network adapters); empty binds the first available adapter.")]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = HostNetworkOptions.NetForward, Default = "",
        Repeatable = true, Kind = MachineOptionKind.PortForwards, RequiresReset = false,
        ValueCheck = typeof(PortForwardRuleCheck),
        Description = HostNetworkOptions.NetForwardHelp)]
    // What serial port B (ttyb) is connected to: a terminal tab or a serial printer. Sun-2
    // Architecture Manual (15 December 1983), section 6.6 "Serial Port" (p.15-16): the serial ports
    // are a Zilog 8530 SCC clocked at 4.9152 MHz, interrupt level 6, channel B control at offset 0
    // and data at offset 2.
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
    public class Sun2Machine : MachineBase, IGraphicsMachine, IInputMachine, IConsoleHost, IConfigurableMachine,
        IPrinterMachine, IPrinterPortMachine, IDisposable
    {
        // ── Memory-space discriminators ───────────────────────────────────
        // Per Sun-2 architecture: PTE bits 24:22 select bus / address-space
        // routing (OBMEM / OBIO / MBMEM / MBIO). Adding a synthetic
        // ControlSpace = 7 slot for the FC=3 register chip wrappers (kept
        // distinct from the four bus-routing spaces).

        /// <summary>OBMEM = 0 (on-board memory).</summary>
        public const int SpaceObmem = 0;
        /// <summary>OBIO = 1 (on-board I/O).</summary>
        public const int SpaceObio = 1;
        /// <summary>MBMEM = 2 (Multibus / VMEbus memory).</summary>
        public const int SpaceMbmem = 2;
        /// <summary>MBIO = 3 (Multibus / VMEbus I/O).</summary>
        public const int SpaceMbio = 3;
        /// <summary>ControlSpace = 7 (FC=3 register chip wrappers; sits above the four bus-routing spaces).</summary>
        public const int SpaceControl = 7;

        // ── OBIO device addresses ─────────────────────────────────────────
        //
        // These are the LOW aliases, not the legacy's 0x7F_xxxx values, and that difference was
        // settled by observation rather than argument. The legacy
        // (MachineSun2Memory.cs:508-515) places SCC2 at 0x7F_2000 and the RTC at 0x7F_2800, but
        // it also places the PROM at 0x7F_0000-0x7F_7FFF, so those three windows overlap — the
        // legacy's own numbers cannot all be right, and the Sun-2 there was never seen to boot.
        //
        // What the firmware actually does: with a recording handler on unmapped OBIO accesses
        // (Sun2StallDisasmDiagTests.ReportUnclaimedObioAddresses), the boot PROM writes to OBIO
        // 0x002000/0x002004 and 0x002800-0x002803, and touches 0x7F_2xxx not once. Moving the
        // chips here takes the unclaimed-write count from six addresses to zero.
        // The offsets come from the legacy's own OBIO decode (MachineSun2Memory.cs:1274-1284),
        // which is the path that runs once the MMU is live:
        //
        //     0x2000: Serial Port   -> SCC2
        //     0x2800: STC (System Timers)
        //     0x3800: RTC
        //
        // Note the TIMER and the RTC are the other way round from the addresses the legacy's own
        // CONSTRUCTORS use (RTC 0x7F_2800, STC 0x7F_3800, lines 512-515). The two disagree, and
        // the decode is the one that wins on hardware — the constructor addresses only ever
        // matched through the `IsMappedAddress` checks that run first on the boot-mode surface.
        // Wiring them the constructor's way is why the PROM's 28 writes to OBIO 0x2800 landed on
        // the RTC and the timer was never armed.
        private const uint Scc2BaseAddress = 0x00_2000;
        private const uint Scc2EndAddress = 0x00_200F;
        private const uint StcBaseAddress = 0x00_2800;
        private const uint StcLength = 30;
        private const uint RtcBaseAddress = 0x00_3800;

        // The MM58167B's 32 registers are word-spaced on this bus: register R is at offset 2R
        // (the chip decodes it so, ChipRegisterMap Stride = 2), so the chip spans 0x40 bytes.
        // This was 0x20, which cut off every register from 0x10 up: interrupt status and
        // control, counter reset, the status bit at 0x3828 and GO read the floating 0xFF, and
        // SunOS 2.0 and 4.0.3 both said "WARNING: no TOD clock". The legacy machine sent the
        // whole block 0x3800-0x38FF to the chip (MachineSun2Memory OBIO decode) and its SunOS
        // found "tod0 at obio 0x3800".
        private const uint RtcLength = 0x40;
        // Multibus-only chip addresses (SCSI board + 3C400 Ethernet) lifted
        // from legacy MachineSun2Memory.cs:522 / 531.
        //
        // The SCSI board is the Sun-built "Sun SCSI 2" Multibus board (sc0), NOT an NCR5380:
        // NetBSD's sun2 GENERIC config lists it as "PAL+logic-based Sun SCSI 2 Multibus/VME SCSI
        // controller", "sc0 at mbmem0 addr 0x80000 ipl 2", and keeps the NCR5380 driver (si) for
        // the later "Sun SCSI 3" VME board only. The legacy machine used the same Sun-built
        // board (Emulated.HW.Sun.SCSI.Sun2.SCSIHostAdapter, now Chips.Sun Sun2SCSIBoard). The
        // registers are 16 bytes: data, command/status, interface control, DMA address and DMA
        // count (Multibus SCSI Programming manual, Jul 1983, cited in Sun2SCSIBoard.cs).
        private const uint Scsi1BaseAddress = 0x00_80000;
        private const uint Scsi1Length = 0x10;
        // SunOS manual, ec(4S): "device ec0 at mbmem ? csr 0xe0000 priority 3", 8 KB of Multibus memory.
        private const uint Ethernet3C400Base = 0x000E_0000;
        private const uint Ethernet3C400Length = 0x2000;
        private const string EthernetDeviceName = "ec0 Ethernet (MBMEM)";
        private const string EthernetOption = "ethernet";
        private const string EthernetFitted = "3com";
        private const string EthernetNone = "none";

        // ── Sun-2 IRQ levels lifted verbatim from legacy
        // MachineSun2Memory.cs:1664-1700 (IRQ_LEVEL enum):
        //   IRQ_SCC          = 6  (Z8530 keyboard/mouse + serial console + bwtwo VSYNC)
        //   IRQ_9513_TIMER1  = 7  (AM9513 timer 1)
        //   IRQ_9513_TIMER2  = 5  (AM9513 timer 2)
        //   IRQ_SC           = 2  (Sun-2 Multibus SCSI board, sc0)
        private const int IrqLevelTimer1 = 7;
        private const int IrqLevelScc = 6;
        private const int IrqLevelTimer2 = 5;
        private const int IrqLevelScsi = 2;
        private const int IrqLevelEthernet = 3;

        private readonly Sun2MachineConfig _config;
        private readonly MC68KCpu _cpu;
        private readonly Sun2MMU _mmu;
        private readonly Sun2SegmapRegister _segmap;
        private readonly Sun2PagemapRegister _pagemap;
        private readonly Sun2ContextUserRegister _contextUser;
        private readonly Sun2ContextSystemRegister _contextSystem;
        private readonly Sun2DiagRegister _diagRegister;

        /// <summary>FC=3 system-enable register; owns the boot-state bit the translator reads.</summary>
        private readonly Sun2SystemEnableRegister _sysEnable;

        /// <summary>FC=3 ID PROM; the boot PROM checks its machine-type byte during POST.</summary>
        private readonly Sun2IdpromChip _idprom;

        /// <summary>Boot-aware translator: FC=3 to control space, FC=6 to PROM while in boot state.</summary>
        private readonly Sun2BootTranslator _bootTranslator;
        private readonly Sun2BusErrRegister _busErrRegister;
        private readonly byte[] _ramData;
        private readonly byte[] _promData;
        private readonly SunBwTwo _bwtwo;
        private readonly Z8530SCC _sccKbdMouse;
        private readonly Z8530SCC _sccSerial;
        private readonly MM58167B _rtc;

        /// <summary>AM9513 system timing controller. POST will not finish without its ticks.</summary>
        private readonly Am9513STC _stc;

        /// <summary>
        /// The AM9513's F1 input: the Sun-2's 19.6608 MHz basic clock divided by 4.
        /// </summary>
        public const double StcF1Hz = 19_660_800.0 / 4.0;

        /// <summary>
        /// The clock of both serial chips, whatever the CPU's: 4.9152 MHz (Sun-2 Architecture
        /// Manual, 15 December 1983, section 6.6 "Serial Port", page 15).
        /// </summary>
        public const double SccClockHz = 4_915_200.0;
        private readonly Sun2SCSIBoard? _scsi;
        private readonly E3C400? _ethernet;
        private readonly E3C400EthernetController? _ethernetController;
        private bool _ethernetFitted;

        /// <summary>Serial port A (zs0 channel A) as a console port; the PROM's fallback console.</summary>
        private readonly Z8530ChannelConsole _ttya;

        /// <summary>Serial port B (zs0 channel B) as a console port.</summary>
        private readonly Z8530ChannelConsole _ttyb;

        // The ttyb setting (terminal or serial printer) and the printer on it.
        private readonly Z8530PrinterPorts _serialPrinters;

        /// <summary>Both serial console ports, primary first.</summary>
        private readonly IMachineConsole[] _consoles;

        // ── SCC IRQ aggregation. Sun-2 wires three IRQ sources (keyboard/
        // mouse SCC, serial-console SCC, bwtwo VSYNC) onto the same IPL 6
        // line. Latch each source's level locally; the highest-or-OR of all
        // three drives PendingInterruptLevel.
        private bool _sccKbdIrq;

        /// <summary>AM9513 timer 1 pending (IPL 7).</summary>
        private bool _timer1Irq;

        /// <summary>AM9513 timer 2 pending (IPL 5).</summary>
        private bool _timer2Irq;
        private bool _sccSerialIrq;
        private bool _bwtwoIrq;
        private bool _scsiIrq;
        private bool _ethernetIrq;

        /// <summary>Strongly-typed CPU accessor.</summary>
        public MC68KCpu Cpu68010 => _cpu;

        /// <summary>Resolved variant configuration.</summary>
        public Sun2MachineConfig Config => _config;

        /// <summary>The Sun-2 MMU translator. Externally accessible for test fixtures and debugger UIs to program PTEs.</summary>
        public Sun2MMU Mmu => _mmu;

        /// <summary>FC=3 segmap chip wrapper.</summary>
        public Sun2SegmapRegister Segmap => _segmap;

        /// <summary>FC=3 pagemap chip wrapper.</summary>
        public Sun2PagemapRegister Pagemap => _pagemap;

        /// <summary>FC=3 user context-register chip wrapper.</summary>
        public Sun2ContextUserRegister ContextUserRegister => _contextUser;

        /// <summary>FC=3 supervisor context-register chip wrapper.</summary>
        public Sun2ContextSystemRegister ContextSystemRegister => _contextSystem;

        /// <summary>FC=3 diagnostic register.</summary>
        public Sun2DiagRegister DiagRegister => _diagRegister;

        /// <summary>FC=3 system-enable register. Exposed so a test can read the boot-state bit directly.</summary>
        public Sun2SystemEnableRegister SystemEnable => _sysEnable;

        /// <summary>FC=3 ID PROM. Exposed so a test can check the machine-type byte POST compares against.</summary>
        public Sun2IdpromChip Idprom => _idprom;

        /// <summary>FC=3 bus-error latch.</summary>
        public Sun2BusErrRegister BusErrorRegister => _busErrRegister;

        /// <summary>BwTwo monochrome framebuffer (1152x900 @ 66 Hz).</summary>
        public SunBwTwo BwTwo => _bwtwo;

        /// <summary>
        /// <see cref="IGraphicsMachine"/> implementation -- the primary display chip the host UI
        /// blits to the screen. Returns the same <see cref="SunBwTwo"/> framebuffer as
        /// <see cref="BwTwo"/>, mirroring how the Sun-3 exposes its identical chip.
        /// </summary>
        /// <remarks>
        /// The chip was always constructed and wired here (including its VSYNC on IPL 6), but the
        /// machine did not implement <see cref="IGraphicsMachine"/>, so no host could ever reach
        /// it: the catalogue reported no display and the UI had nothing to blit. That looks
        /// exactly like a machine that fails to boot, which is why this was mistaken for a boot
        /// failure rather than a missing interface.
        /// </remarks>
        public IDisplayChip Display => _bwtwo;

        /// <summary>AM9513 system timing controller (OBIO 0x7F_3800).</summary>
        public Am9513STC Stc => _stc;

        /// <summary>Z8530 SCC for keyboard / mouse (SCC1 in the legacy naming).</summary>
        public Z8530SCC SccKeyboardMouse => _sccKbdMouse;

        /// <summary>Z8530 SCC for the serial console (SCC2 in the legacy naming).</summary>
        public Z8530SCC SccSerial => _sccSerial;

        /// <summary>National Semi MM58167B real-time clock.</summary>
        public MM58167B Rtc => _rtc;

        /// <summary>
        /// Sun-2 Multibus SCSI board (sc0 at MBMEM 0x80000, IPL 2) — Sun-2/120 only, null on the
        /// Sun-2/50 VMEbus variant (see <c>Nuget/BUGS.md</c>).
        /// </summary>
        public Sun2SCSIBoard? Scsi => _scsi;

        /// <inheritdoc/>
        IMachineConsole IConsoleHost.PrimaryConsole => _ttya;

        /// <inheritdoc/>
        System.Collections.Generic.IReadOnlyList<IMachineConsole> IConsoleHost.Consoles => _consoles;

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

        /// <summary>
        /// The 3Com 3C400 Ethernet board (ec0) of the Multibus models; <c>null</c> on the Sun-2/50
        /// and when the option <c>ethernet</c> is <c>none</c>.
        /// </summary>
        public E3C400? EthernetBoard => _ethernetFitted ? _ethernet : null;

        /// <summary>
        /// Name of the boot PROM's ROM slot. The Sun-2/120 class and the Sun-2/50 class each
        /// declare a slot of this name with their own PROM files.
        /// </summary>
        public const string PromSlot = "prom";

        /// <summary>
        /// Multibus PROM filename (Sun-2/120 Rev 1.0F, 64 KB). Looked up first
        /// by <see cref="FromRomDirectory"/> when the configId resolves to a
        /// Multibus variant. The file is in the machine's ROMs folder; it is not in the package.
        /// </summary>
        public const string MultibusPromFilename = "Sun2_multi_bootrom_10f.bin";

        /// <summary>
        /// Alternate Multibus PROM filename (Sun-2/120 Rev R, 32 KB). Probed
        /// after <see cref="MultibusPromFilename"/> as a fallback. The legacy emulator carried
        /// both Multibus PROM revisions.
        /// </summary>
        public const string MultibusPromAltFilename = "Sun2_multi_bootrom_R.bin";

        /// <summary>
        /// VMEbus PROM filename (Sun-2/50 Rev Q, 32 KB). Looked up by
        /// <see cref="FromRomDirectory"/> when the configId resolves to a
        /// VMEbus variant.
        /// </summary>
        public const string VmePromFilename = "Sun2_vme_bootrom.bin";

        /// <summary>
        /// Construct a Sun-2 machine for the given <paramref name="configId"/>
        /// (<c>"50"</c> = Sun-2/50 VMEbus, <c>"120"</c> = Sun-2/120 Multibus)
        /// with the boot PROM image supplied explicitly by the caller. Throws
        /// <see cref="ArgumentException"/> on unknown configIds.
        /// </summary>
        /// <param name="configId">Sun-2 within-family configId.</param>
        /// <param name="promImage">PROM byte array to install at <see cref="Sun2MachineConfig.PromBaseAddress"/>. The machine uses the supplied array's length verbatim (no fixed window size) -- pass the real PROM image (32 or 64 KB) the variant expects. A null or empty array gives a machine with an empty PROM (all zero bytes) whose ROM report says the PROM slot is missing.</param>
        /// <param name="clock">
        /// Where the MM58167B time-of-day clock takes its time. Null sets it to the host's time
        /// now, at power-on, and from there it moves only with the machine. Tests pass a fixed
        /// start (<see cref="MM58167BClockSource.Machine"/>) so every run sees the same times.
        /// </param>
        public Sun2Machine(string configId, byte[] promImage, MM58167BClockSource? clock = null)
            : this(Sun2MachineConfig.ForVariant(Sun2MachineConfig.ParseConfigId(configId)), promImage,
                  ReportForGivenImage(Sun2MachineConfig.ForVariant(Sun2MachineConfig.ParseConfigId(configId)), promImage), clock)
        {
        }

        /// <summary>
        /// Parameterless ctor required for catalogue discovery: the Cli/UI host attaches machines
        /// via <c>Activator.CreateInstance</c>, which cannot see the configId/PROM ctors.
        /// </summary>
        /// <remarks>
        /// <para>Defaults to the Sun-2/<b>120</b> Multibus variant, which is the one with a boot
        /// path in this project (see <c>TODO.md</c>). It previously defaulted to the /50 VMEbus
        /// variant and probed ONLY <see cref="VmePromFilename"/> — a file that is not shipped —
        /// so on a normal machine the PROM silently came back empty, the 68010 read its reset
        /// vector out of unmapped memory and died with an address error at
        /// <c>PC=$FFFFFFFF</c> on the first instruction. That looked like an emulation bug and was
        /// really a missing file plus the wrong default variant.</para>
        /// <para>The PROM is looked up through this class's <see cref="PromSlot"/> ROM slot (the
        /// Multibus Rev 1.0F image, or else Rev R). With no good file the PROM is empty and the
        /// slot is reported missing in <see cref="MachineBase.RomReport"/>, so the host shows which
        /// file to put where instead of a running machine.</para>
        /// </remarks>
        public Sun2Machine() : this(Sun2MachineVariant.Sun2_120)
        {
        }

        /// <summary>
        /// Builds the Sun-2 model <paramref name="variant"/> with its own boot PROM from
        /// <c>&lt;RetroCore home&gt;\Machines\Sun2\</c>, picked by bus type as <see cref="FromRomDirectory"/> picks it.
        /// The per-model catalogue entries in Sun2Variants.cs use it.
        /// </summary>
        /// <remarks>
        /// The PROM comes from the <see cref="PromSlot"/> ROM slot of the model's own class
        /// (<see cref="MachineTypeFor"/>), looked up in the data folder in use. With no good file
        /// the PROM is empty and the slot is reported missing in <see cref="MachineBase.RomReport"/>.
        /// </remarks>
        /// <param name="variant">
        /// The model to build.
        /// </param>
        protected Sun2Machine(Sun2MachineVariant variant)
            : this(Sun2MachineConfig.ForVariant(variant), ResolvePromReport(Sun2MachineConfig.ForVariant(variant), null), null)
        {
        }

        /// <summary>
        /// Gives the catalogue class of a Sun-2 model: the class whose <c>[MachineRom]</c> line
        /// names that model's boot PROM files.
        /// </summary>
        /// <param name="variant">The model.</param>
        /// <returns><see cref="Sun2Model50Machine"/> for the Sun-2/50, else <see cref="Sun2Machine"/> (the Sun-2/120).</returns>
        public static Type MachineTypeFor(Sun2MachineVariant variant)
        {
            return variant == Sun2MachineVariant.Sun2_50 ? typeof(Sun2Model50Machine) : typeof(Sun2Machine);
        }

        /// <summary>
        /// Runs the ROM lookup for one model and gives the report the constructor records.
        /// </summary>
        /// <remarks>
        /// One thing is done on top of the plain lookup: a PROM picked by an override that is not
        /// one of the slot's sizes is reported as a size mismatch, because the lookup takes an
        /// override as it is. A file found by name was already checked against the slot's sizes
        /// and MD5 sums.
        /// </remarks>
        /// <param name="config">The model's configuration.</param>
        /// <param name="machineHome">
        /// The machine's folder (the one that holds the ROMs folder), or <see langword="null"/>
        /// for the folder in the data folder in use.
        /// </param>
        /// <returns>One result: the <see cref="PromSlot"/> slot.</returns>
        private static RomSlotResult[] ResolvePromReport(Sun2MachineConfig config, string? machineHome)
        {
            Type machineType = MachineTypeFor(config.Variant);
            System.Collections.Generic.IReadOnlyList<RomSlotResult> resolved = RomManager.Resolve(machineType, null, machineHome);
            RomSlotResult[] report = new RomSlotResult[resolved.Count];
            for (int i = 0; i < resolved.Count; i++)
            {
                RomSlotResult result = resolved[i];
                MachineRomAttribute? declared = MachineRomAttribute.Find(machineType, result.Slot);
                if (result.IsSatisfied && declared != null && declared.Sizes.Length > 0
                    && Array.IndexOf(declared.Sizes, result.Data.Length) < 0)
                {
                    result = new RomSlotResult(result.Slot, RomSlotState.SizeMismatch, result.Required, result.Description,
                        result.ResolvedPath, Array.Empty<byte>(), result.Md5,
                        System.IO.Path.GetFileName(result.ResolvedPath) + " is " + result.Data.Length
                            + " bytes; a Sun-2/" + config.ConfigId + " boot PROM is " + SizesText(declared.Sizes) + " bytes");
                }
                if (result.IsSatisfied)
                {
                    Logger.Log("[Sun2] Boot PROM loaded: " + result.ResolvedPath + " (" + (result.Data.Length / 1024) + " KB).",
                        Logger.LogLevel.Machine);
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
        /// <param name="config">The model's configuration.</param>
        /// <param name="promImage">The image given to the constructor.</param>
        /// <returns>The report.</returns>
        private static RomSlotResult[] ReportForGivenImage(Sun2MachineConfig config, byte[] promImage)
        {
            if (promImage != null && promImage.Length > 0)
            {
                return Array.Empty<RomSlotResult>();
            }
            MachineRomAttribute? declared = MachineRomAttribute.Find(MachineTypeFor(config.Variant), PromSlot);
            return new[]
            {
                new RomSlotResult(PromSlot, RomSlotState.Missing, true, declared != null ? declared.Description : string.Empty,
                    null, Array.Empty<byte>(), null, "No boot PROM image was given to the Sun-2/" + config.ConfigId + " constructor."),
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

        // The sizes of a slot as text, for a message: "65536 or 32768".
        private static string SizesText(int[] sizes)
        {
            string text = string.Empty;
            for (int i = 0; i < sizes.Length; i++)
            {
                text += (i == 0 ? string.Empty : " or ") + sizes[i];
            }
            return text;
        }

        /// <summary>
        /// Construct a Sun-2 machine for <paramref name="configId"/>, looking up
        /// the variant-appropriate PROM image in <paramref name="romsRoot"/>
        /// through the ROM lookup (<see cref="RomManager"/>) and the model's
        /// <see cref="PromSlot"/> slot, so the file's size and MD5 are checked. Multibus
        /// variants (Sun-2/120) probe <see cref="MultibusPromFilename"/> first
        /// then <see cref="MultibusPromAltFilename"/>; VMEbus variants
        /// (Sun-2/50) probe <see cref="VmePromFilename"/>.
        /// </summary>
        /// <param name="configId">Sun-2 within-family configId.</param>
        /// <param name="romsRoot">Filesystem root the host has populated with PROM files (typically <c>&lt;RetroCore home&gt;\Machines\Sun2</c>; in unit tests the directory produced by a temporary folder).</param>
        /// <param name="loadedPromPath">Out: absolute path of the PROM file that was loaded. Empty when no good file was found: the machine still constructs, with an empty PROM (all zero bytes) and the slot reported missing in its ROM report.</param>
        /// <returns>Constructed <see cref="Sun2Machine"/> instance.</returns>
        public static Sun2Machine FromRomDirectory(string configId, string romsRoot, out string loadedPromPath)
        {
            Sun2MachineConfig cfg = Sun2MachineConfig.ForVariant(Sun2MachineConfig.ParseConfigId(configId));
            RomSlotResult[] report = ResolvePromReport(cfg, romsRoot);
            loadedPromPath = string.Empty;
            for (int i = 0; i < report.Length; i++)
            {
                if (report[i].IsSatisfied && report[i].ResolvedPath != null)
                {
                    loadedPromPath = report[i].ResolvedPath!;
                }
            }
            return new Sun2Machine(cfg, report, null);
        }

        // Builds from a ROM report: the PROM is the slot's bytes, and the report is recorded.
        private Sun2Machine(Sun2MachineConfig config, RomSlotResult[] romReport, MM58167BClockSource? clock)
            : this(config, PromBytesOf(romReport), romReport, clock)
        {
        }

        private Sun2Machine(Sun2MachineConfig config, byte[] promImage, RomSlotResult[] romReport, MM58167BClockSource? clock)
            : this(config, Build(config, promImage, clock), romReport)
        {
        }

        private Sun2Machine(Sun2MachineConfig config, BuildBundle bundle, RomSlotResult[] romReport)
            : base(bundle.Bus, bundle.Cpu)
        {
            _config = config;
            // The per-slot result of the ROM lookup: the host reads it to tell the user which
            // file is missing or wrong, and shows that instead of a machine with no PROM.
            SetRomReport(romReport);
            _cpu = bundle.Cpu;
            _ramData = bundle.RamData;
            _promData = bundle.PromData;
            _bwtwo = bundle.BwTwo;
            _sccKbdMouse = bundle.SccKbdMouse;
            _keys = new SunKeyboardKeys(_sccKbdMouse);
            _sccSerial = bundle.SccSerial;
            _rtc = bundle.Rtc;
            // "A battery powers the clock when the main power is off" (Sun-2 Architecture Manual,
            // 15 December 1983, section 6.11), so the RAM in the clock chip outlives this run.
            RegisterNonVolatileMemory(_rtc);
            LoadNonVolatileMemory();
            _stc = bundle.Stc;
            _scsi = bundle.Scsi;
            // Discoverable by the bus-debug UI / tests. A machine built without the SCSI board
            // has no bus, and Register ignores null.
            DebugBuses.Register("SCSI", BusKind.Scsi, _scsi?.Bus);
            _ethernet = bundle.Ethernet;

            // Serial ports A and B (zs0 at OBIO 0x2000) as console ports. The boot PROM falls back
            // to port A when no keyboard answers its reset ("Using RS232 A input.", a string in
            // all three Sun-2 PROMs), and its "u" command moves the console between the ports
            // at any time, so both have to be reachable from the host.
            _ttya = new Z8530ChannelConsole(_sccSerial, channelA: true, "ttya", ConsoleKind.Serial);
            _ttyb = new Z8530ChannelConsole(_sccSerial, channelA: false, "ttyb", ConsoleKind.Serial);
            _consoles = new IMachineConsole[] { _ttya, _ttyb };
            // A terminal on shared ttyb drives CTS only here. NOT VERIFIED for the Sun-2: no Sun-2
            // document with the terminal cable was found (2026-11-22). CTS is the one input both
            // documented Sun cables drive (Sun-3/60: CTS; SPARCstation 10: CTS and DCD).
            // SCC clock 4.9152 MHz, independent of the CPU clock (Sun-2 Architecture Manual, 15 December
            // 1983, section 6.6 "Serial Port", page 15). A modem on ttyb: its clear to send reaches
            // the SCC's CTS and its carrier the SCC's DCD. The Sun-2/120 CPU Board Theory of
            // Operation (800-1185-01, 28 September 1984), Table 1-1 "J1 Connector Pins", carries
            // port B's CTSB on pin 34 and DCDB on pin 40 as two separate lines (port A: CTSA pin 9,
            // DCDA pin 15).
            _serialPrinters = new Z8530PrinterPorts(CharacterDevices, RetroCore.Adapters.Console.Zilog.Z8530PrinterHandshake.Cts,
                new RetroCore.Adapters.Console.Zilog.Z8530ModemCable(
                    RetroCore.Adapters.Console.Zilog.Z8530ModemSignal.ClearToSend, RetroCore.Adapters.Console.Zilog.Z8530ModemSignal.CarrierDetect,
                    SccClockHz, 0, () => (DeviceScheduler ?? throw new InvalidOperationException("The machine has no scheduler yet, so the modem has no time.")).CurrentTime.Nanoseconds) { Network = Ethernet },
                _ttyb);

            // Sun-2 MMU + FC=3 register chip wrappers.
            _mmu = new Sun2MMU();
            _segmap = new Sun2SegmapRegister(_mmu);
            _pagemap = new Sun2PagemapRegister(_mmu);
            _contextUser = new Sun2ContextUserRegister(_mmu);
            _contextSystem = new Sun2ContextSystemRegister(_mmu);
            _diagRegister = new Sun2DiagRegister();
            _busErrRegister = new Sun2BusErrRegister();

            // The two FC=3 chips the boot PROM actually depends on. Without the IDPROM its
            // machine-type compare at 0xEF01D4 fails and it spins in the LED-blink error loop
            // for ever; without the system-enable register it has no way to leave boot state.
            _sysEnable = new Sun2SystemEnableRegister();

            // EN.INT and the three software interrupt bits live in this register, so every
            // write to it can change what the CPU sees on its interrupt lines.
            _sysEnable.Written += UpdatePendingInterruptLevel;
            _idprom = new Sun2IdpromChip(config.BusType == Sun2BusType.Multibus
                ? Sun2IdpromChip.MachineTypeMultibus
                : Sun2IdpromChip.MachineTypeVme);

            // FC=3 accesses land in their own memory space, so the register wrappers can never
            // collide with RAM. Installed here rather than in the builder chain because they
            // reference the MMU, which only exists once construction reaches this point.
            MemoryMapper controlMapper = bundle.Bus.GetSpaceMapper(SpaceControl);
            controlMapper.InstallDevice(_idprom, _idprom.Name);
            controlMapper.InstallDevice(_sysEnable, _sysEnable.Name);
            controlMapper.InstallDevice(_segmap, _segmap.Name);
            controlMapper.InstallDevice(_pagemap, _pagemap.Name);
            controlMapper.InstallDevice(_contextUser, _contextUser.Name);
            controlMapper.InstallDevice(_contextSystem, _contextSystem.Name);
            controlMapper.InstallDevice(_diagRegister, _diagRegister.Name);
            controlMapper.InstallDevice(_busErrRegister, _busErrRegister.Name);

            WireUnmappedAccessPolicies(bundle.Bus);

            // ── MMU plug-in ──────────────────────────────────────────────
            // PhysicalBus carries the memory-space discriminators that match the translator's
            // `space` out param.
            //
            // The translator is installed ALWAYS and never swapped. It used to be null, which
            // meant the CPU ran on a flat bus with the function code ignored entirely: every
            // MOVES the PROM issued to a control register landed on ordinary RAM, so no FC=3
            // register was reachable at all, and boot-mode PROM redirection had to be faked with
            // an 8-byte overlay of the reset vector at address 0. Leaving boot state is a BIT in
            // the system-enable register, not a change of object.
            _bootTranslator = new Sun2BootTranslator(
                _mmu,
                _sysEnable,
                config.PromBaseAddress,
                (uint)_promData.Length,
                SpaceControl,
                SpaceObio);

            _cpu.State.PhysicalBus = bundle.Bus;
            _cpu.State.Translator = _bootTranslator;

            // Sun-2 CPU is 10 MHz, bwtwo refresh is 66 Hz. ClockSpeed = 0
            // disables CPU-clock throttling — the bwtwo VSYNC paces the run
            // loop instead.
            _cpu.ClockSpeed = 0;

            // ── Device scheduler ─────────────────────────────────────────
            // The scheduler owns every chip's Tick(); nothing here hand-ticks. This machine had
            // NO scheduler at all, so not one chip ever ticked: the bwtwo never reached a VSYNC
            // and so never latched HasNewFrame, which is why the Avalonia host showed a blank
            // screen for it.
            //
            // One scheduler tick is one CPU clock: Run feeds what each instruction took. It used
            // to feed one tick per instruction, so every rate below was several times slow.
            CpuClockHz = config.CpuClockHz;
            EnableDeviceScheduler(config.CpuClockHz);
            RegisterDeviceByFrequency(_rtc, MM58167B.CrystalHz, "MM58167B (clock, 32.768 kHz crystal)");
            RegisterDeviceByFrequency(_sccKbdMouse, SccClockHz, "Z8530SCC (keyboard/mouse, 4.9152 MHz)");
            RegisterDeviceByFrequency(_sccSerial, SccClockHz, "Z8530SCC (serial console, 4.9152 MHz)");
            if (_scsi != null) RegisterDeviceByFrequency(_scsi, Sun2SCSIBoard.StepHz, "Sun-2 SCSI board (sc0)");
            // The E3C400 needs no clock: it works on the CPU's writes and on arriving frames.
            RegisterDeviceByFrequency(_bwtwo, 66.0, "SunBwTwo (framebuffer, 66 Hz VSYNC)");

            // AM9513A: one chip tick is one period of its F1 input, which on the Sun-2 is the
            // 19.6608 MHz basic clock divided by 4 = 4.9152 MHz (NetBSD sys/arch/sun2/sun2/
            // clock.c: SUN2_CLK_BASIC 19660800, "F1 ticks CLK_BASIC/4 times a second"). The
            // chip divides that further itself (F2 = F1/16 ...) for counters that select it.
            //
            // This used to be a quarter of the CPU clock (2.5 MHz, from the legacy
            // MachineSun2Memory.cs:698), and the chip stepped every counter on every tick
            // whatever source it selected. SunOS 4.0.3 programs counter 2 to count F2 with a
            // load of 6144 (50 Hz) and counter 1 the same with 7680 (40 Hz); measured, they
            // fired 407 and 325 times a machine second, 8.14 times too fast. The kernel's
            // keyboard repeat timer then fired while Enter was held for a tenth of a second,
            // so one press of Enter reached the shell six times.
            RegisterDeviceByFrequency(_stc, StcF1Hz, "Am9513 STC (system timer, F1 4.9152 MHz)");

            // ── IRQ aggregation ─────────────────────────────────────────────
            // Per legacy MachineSun2Memory.cs:1664-1700, Sun-2 IRQ levels:
            //   IPL 6 — Z8530 SCCs (keyboard/mouse + serial) + bwtwo VSYNC
            //   IPL 2 — Sun-2 Multibus SCSI board (sc0)
            // The SCC chips and bwtwo all share IPL 6 — OR their pending
            // state and drive the CPU. MC68K's PendingInterruptLevel takes
            // the highest pending level, so we set the highest of {SCC,SCSI}
            // any time a source transitions.

            _sccKbdMouse.OnInterruptChanged += asserted =>
            {
                _sccKbdIrq = asserted;
                UpdatePendingInterruptLevel();
            };
            _sccSerial.OnInterruptChanged += asserted =>
            {
                _sccSerialIrq = asserted;
                UpdatePendingInterruptLevel();
            };
            _bwtwo.OnIRQ += state =>
            {
                _bwtwoIrq = state;
                UpdatePendingInterruptLevel();
            };
            if (_ethernet != null)
            {
                _ethernet.OnInterrupt += asserted =>
                {
                    _ethernetIrq = asserted;
                    UpdatePendingInterruptLevel();
                };
                _ethernetController = new E3C400EthernetController("ec", _ethernet);
                FitEthernetBoard(true);
            }
            if (_scsi != null)
            {
                _scsi.OnInterrupt += asserted =>
                {
                    _scsiIrq = asserted;
                    UpdatePendingInterruptLevel();
                };

                // DMA goes through the MMU: Sun-2 DVMA addresses land in the top megabyte of
                // kernel virtual space (NetBSD sun2 dvma.h: DVMA_MAP_BASE 0x00F00000, "the
                // virtual to physical translations are controlled by the same MMU used by the
                // CPU"). The board already adds 0xF00000 to its DMA address register.
                _scsi.DmaRead = ScsiDmaRead;
                _scsi.DmaWrite = ScsiDmaWrite;

                // Storage: the board receives the StorageManager block callbacks under "scsi0",
                // and the host sees one slot each for disks and tapes.
                AddController(ScsiControllerId, _scsi);
                RegisterScsiStorageSlots();
            }

            // bwtwo copy mode: writes to the copy block of main memory also go to the frame
            // buffer. See ApplyBwTwoCopyMode.
            _obmemSpace = bundle.Bus.GetSpace(SpaceObmem)!;
            _obmemMapper = bundle.Bus.GetSpaceMapper(SpaceObmem);
            _copyBlock = new BwTwoCopyBlock(_ramData, _bwtwo);
            _bwtwo.CopyModeChanged += ApplyBwTwoCopyMode;

            // Sun keyboard protocol responder — see OnSccKeyboardChannelATransmit.
            _sccKbdMouse.OnChannelATransmit += OnSccKeyboardChannelATransmit;

            // AM9513 timer interrupts. Timer 1 is IPL 7, timer 2 is IPL 5 (legacy
            // MachineSun2Memory._stc_OnInterruptTimer:638). POST counts timer ticks in a
            // RAM cell and will not leave its wait loop without them.
            _stc.OnInterruptTimer += OnStcInterrupt;

            // Re-present still-asserted lines after every interrupt the CPU takes.
            _cpu.OnInterruptAcknowledged += OnCpuInterruptAcknowledged;

            Reset();

            Logger.Log($"[Sun2] Initialized: {_config.DisplayName} ({_config.BusType}, {_ramData.Length / 1024} KB RAM, PROM @ 0x{_config.PromBaseAddress:X6})",
                       Logger.LogLevel.Machine);
        }

        // ── Bus construction ──────────────────────────────────────────────

        private readonly struct BuildBundle
        {
            public readonly SystemBus.SystemBus Bus;
            public readonly MC68KCpu Cpu;
            public readonly byte[] RamData;
            public readonly byte[] PromData;
            public readonly SunBwTwo BwTwo;
            public readonly Z8530SCC SccKbdMouse;
            public readonly Z8530SCC SccSerial;
            public readonly MM58167B Rtc;

            /// <summary>AM9513 system timing controller; POST waits on its tick counter.</summary>
            public readonly Am9513STC Stc;
            public readonly Sun2SCSIBoard? Scsi;
            public readonly E3C400? Ethernet;

            public BuildBundle(SystemBus.SystemBus bus, MC68KCpu cpu, byte[] ramData, byte[] promData,
                               SunBwTwo bwtwo, Z8530SCC sccKbdMouse, Z8530SCC sccSerial, MM58167B rtc,
                               Am9513STC stc,
                               Sun2SCSIBoard? scsi, E3C400? ethernet)
            {
                Bus = bus;
                Cpu = cpu;
                RamData = ramData;
                PromData = promData;
                BwTwo = bwtwo;
                SccKbdMouse = sccKbdMouse;
                SccSerial = sccSerial;
                Rtc = rtc;
                Stc = stc;
                Scsi = scsi;
                Ethernet = ethernet;
            }
        }

        private static BuildBundle Build(Sun2MachineConfig config, byte[] promImage, MM58167BClockSource? clock)
        {
            // PROM image is supplied by the caller -- the machine no longer
            // ships embedded byte[] PROMs. The three reference Sun-2 boot
            // PROMs (Sun2_multi_bootrom_10f.bin, Sun2_multi_bootrom_R.bin,
            // Sun2_vme_bootrom.bin -- verbatim copies of the legacy
            // Emulated.Machines/Sun/Sun2/ROMChips/.cs byte[] literals) are
            // files in the machine's ROMs folder, found through the ROM
            // lookup (the PromSlot slot); they are not in the repository.
            // Defensive copy so external mutation
            // can't poison the bus surface. Empty / null images produce an
            // empty PROM byte[] -- the machine still constructs (so wiring
            // tests pass) but boot-from-PROM tests cannot make forward
            // progress, and the ROM report says the PROM slot is missing.
            byte[] promData;
            if (promImage != null && promImage.Length > 0)
            {
                promData = new byte[promImage.Length];
                Array.Copy(promImage, 0, promData, 0, promImage.Length);
            }
            else
            {
                // Allocate the documented PROM size for the variant so bus
                // installs still succeed. The PROM is left empty (all zero
                // bytes): there is no stand-in content, and the caller's ROM
                // report says the slot is missing (ResolvePromReport /
                // ReportForGivenImage), which is what the host shows the user.
                promData = new byte[config.PromSize];
            }

            byte[] ramData = new byte[config.RamSizeBytes];

            // ── Chips constructed before .Build() so the slow-path
            // MemoryMapper installs them BEFORE PROM's fast-path range, which
            // would otherwise shadow chips that live at addresses inside the
            // PROM window (SCC2 at 0x7F_2000 / RTC at 0x7F_2800 sit inside
            // the Multibus PROM at 0x7F_0000-0x7F_7FFF).
            //
            // We work around the fast-path-beats-slow-path order by NOT
            // installing PROM as one fast-path range covering 0x7F_0000-
            // 0x7F_7FFF; instead we split it into sub-ranges that avoid the
            // OBIO chip windows. Each sub-range is a sliced byte[] so writes
            // (which PROM ignores) stay isolated.

            // ── On-board chips (both bus variants) ───────────────────────
            //
            // BwTwo monochrome framebuffer at the per-variant OBMEM address
            // (Multibus = 0x70_0000, VMEbus = 0x00_0000). Lifted from legacy
            // MachineSun2Memory.cs:485 / 497 — both variants use the
            // Multibus bwtwo board variant per the legacy comment "VME
            // Sun-2/50: bwtwo at obmem 0x000000".
            SunBwTwo bwtwo = new SunBwTwo(SunBwTwo.BwTwoType.Multibus, name: "Sun2 BWTWO");
            bwtwo.SetRegisterBaseAddress(config.BwTwoBaseAddress + 0x8_1800);
            bwtwo.SetVramBaseAddress(config.BwTwoBaseAddress);

            // Z8530 SCC #1 (keyboard / mouse) at the per-variant OBMEM
            // address. Legacy: 2 = channel pin (A1), 1 = data/cmd pin (A0).
            Z8530SCC sccKbdMouse = new Z8530SCC("SCC1 Keyboard", channelPin: 2, dataCommandPin: 1);
            sccKbdMouse.SetAddressRange(config.Scc1BaseAddress, config.Scc1BaseAddress + 0xFF);

            // Z8530 SCC #2 (serial console) at OBIO 0x7F_2000. Same chip
            // wiring as SCC #1. Legacy MachineSun2Memory.cs:508.
            Z8530SCC sccSerial = new Z8530SCC("SCC2 SerialPort", channelPin: 2, dataCommandPin: 1);
            sccSerial.SetAddressRange(Scc2BaseAddress, Scc2EndAddress);

            // MM58167B real-time clock at OBIO 0x7F_2800. Legacy
            // MachineSun2Memory.cs:512.
            // The clock is set once, at power-on; after that nothing here reads the host's clock.
            MM58167B rtc = new MM58167B(RtcBaseAddress, RtcLength, "RTC MM58167B",
                clock ?? MM58167BClockSource.Machine(DateTime.Now, MM58167B.CrystalHz),
                "sun2-" + config.ConfigId + "-mm58167b");

            // AM9513 system timing controller at OBIO 0x7F_3800, window 30 bytes
            // (legacy MachineSun2Memory.cs:515). POST spins on its tick counter, so a
            // machine without it cannot finish booting -- see the wiring note below.
            Am9513STC stc = new Am9513STC(StcBaseAddress, StcLength, "Am9513 STC");

            // ── Multibus-only chips ─────────────────────────────────────
            //
            // Sun-2 Multibus SCSI board (sc0) at MBMEM 0x80_000 (legacy line 522, NetBSD sun2
            // GENERIC "sc0 at mbmem0 addr 0x80000 ipl 2"). This used to be an NCR5380, which is
            // the Sun-3 "si" chip, not anything a Sun-2/120 had — and it was installed only on
            // the flat boot surface, where 0x80000 is inside main RAM and the board was never
            // reachable. The PROM sees the board only through MBMEM, below.
            //
            // The Sun-2/50 VMEbus variant gets no SCSI board: its board sits on the VMEbus
            // (NetBSD: "sc0 at vme0 addr 0x200000", or the NCR5380 "si0" board at the same
            // address), the /50 does not yet get through POST, and nothing models its VMEbus.
            // Recorded in Nuget/BUGS.md.
            Sun2SCSIBoard? scsi = null;
            E3C400? ethernet = null;
            if (config.BusType == Sun2BusType.Multibus)
            {
                scsi = new Sun2SCSIBoard(Scsi1BaseAddress, Scsi1Length, "sc0",
                                         Sun2SCSIBoard.Sun2SCSIBoardType.Multibus);

                // The address in the board's own ROM is made up. The boot PROM does not use it: it
                // writes the address from the ID PROM into the board's address RAM.
                ethernet = new E3C400(new byte[] { 0x02, 0x60, 0x8C, 0xDE, 0xAD, 0x01 },
                                      Ethernet3C400Base, Ethernet3C400Length, "ec0 3Com 3C400");
            }

            // ── Bus construction ────────────────────────────────────────────
            // Flat-bus surface (Translator=null, boot mode):
            //   * Main RAM at 0..RamSizeBytes-1
            //   * Chips installed as slow-path IMemoryDevice (RTC, SCCs,
            //     SCSI, BwTwo register window + VRAM)
            //   * PROM as fast-path RAM at config.PromBaseAddress and at the
            //     0xEF_0000 alias — but SPLIT into sub-ranges to avoid
            //     overlap with the OBIO chip windows that sit inside the
            //     Multibus PROM region (0x7F_2000 / 0x7F_2800).
            //   * Boot-mode reset-vector overlay at 0x0000_0000-0x0000_0007
            //     mirrors PROM bytes 0..7 so the MC68010 reads SSP=0x1000 /
            //     PC=0xEF_00E8 at reset (modelled after the legacy
            //     `#if _map_rom_` block in Sun2MMU.cs:548-552 that
            //     redirects OBIO page-frame-0 to PROM at 0xEF_0000).
            //
            // Space-aware surface (Translator=_mmu, post-boot):
            //   * OBMEM = 0, OBIO = 1, MBMEM = 2, MBIO = 3, ControlSpace = 7
            //
            // The shared byte[] arrays for RAM and PROM make writes via
            // either path visible to the other.

            MemoryBuilder mem = new MachineBuilder()
                .WithCpuType(CpuArchitecture.MC68000)
                .Memory()
                    .Ram(0x0000_0000, config.RamSizeBytes - 1, ramData, "Main RAM (flat)");

            // ── Slow-path chips FIRST so they shadow any later fast-path
            //    region. Slow-path is checked AFTER fast-path in the SystemBus
            //    dispatch order, so to actually make chips win we sub-divide
            //    the PROM fast-path region around them. The Chip() install
            //    here registers them with the slow-path mapper; the PROM
            //    sub-range install below carefully avoids their address windows.

            mem.Chip(sccKbdMouse, "SCC1 Keyboard")
               .Memory()
               .Chip(sccSerial, "SCC2 SerialPort")
               .Memory()
               .Chip(rtc, "RTC MM58167B")
               .Memory()
               .Chip(bwtwo, "Sun2 BWTWO")
               .Memory()
               .Device(bwtwo.Vram, "Sun2 BWTWO VRAM");

            // The SCSI board is NOT installed on this flat surface: 0x80000 here is main RAM.
            // It goes into the MBMEM space after Build(), see below. FitEthernetBoard does the same for the Ethernet board.

            // ── PROM sub-ranges (Multibus). The PROM window 0x7F_0000-
            //    0x7F_7FFF contains the SCC2 (0x7F_2000-0x7F_200F) and RTC
            //    (0x7F_2800-0x7F_281F) chip windows. Carve PROM into
            //    sub-ranges that skip those chip windows so fast-path PROM
            //    never shadows them. Each sub-range gets its own sliced
            //    byte[] copy because FastMemoryRange indexes data starting
            //    at offset 0 (it does not honour an arbitrary slice offset).
            InstallPromSubRanges(mem, promData, config);

            // PROM shadow at 0xEF_0000 — modelled after the legacy
            // `#if _map_rom_` block which redirects OBIO page-frame-0 to PROM
            // at 0xEF_0000. The shadow window is outside the OBIO chip range
            // so the full PROM length installs as one fast-path region.
            const uint PromShadowBase = 0x00EF_0000;
            uint promShadowEnd = PromShadowBase + (uint)promData.Length - 1;
            // Installed as ROM, not RAM. These flat PROM windows share the PROM byte array
            // with the OBIO-space PROM the CPU actually runs, and a RAM range is "volatile
            // memory": a power cycle (MachineBase.ColdReset -> SystemBus.ClearVolatileMemory)
            // zeroed it. The app's Power cycle button therefore wiped the boot PROM itself, the
            // 68010 fetched a zero reset vector, and the screen stayed dark for good - while the
            // headless tests, which only ever call Reset(), passed.
            mem.ROM(PromShadowBase, promShadowEnd, "PROM (flat, 0xEF shadow)").LoadArray(promData);

            SystemBus.SystemBus bus = mem
                // ── Space 0: OBMEM — On-Board Memory ──
                .Space(SpaceObmem, "OBMEM")
                    .Ram(0x0000_0000, config.RamSizeBytes - 1, ramData, "Main RAM (OBMEM)")
                    // The on-board chips must live in the SPACES the MMU routes to, not only on
                    // the flat surface built above.
                    //
                    // The flat installs are the boot-mode surface. Once POST programs the MMU
                    // every access arrives here carrying a space from the PTE, and a space that
                    // holds nothing but memory returns 0xFF for every register. The machine then
                    // looks catastrophically broken while actually being fine: POST passed, the
                    // PROM left boot state — and then it read 0xFF from the console status
                    // register, concluded a character was permanently waiting, and spun at
                    // 0xEF51CA for ever. The framebuffer stayed black for the same reason, the
                    // bwtwo being just as unreachable.
                    //
                    // Addresses are the legacy's own (MachineSun2Memory.cs:483-500): bwtwo and
                    // the keyboard SCC are OBMEM devices, at 0x70_0000 / 0x78_0000 on the
                    // Multibus /120 and 0x00_0000 / 0x08_0000 on the VMEbus /50. Both come from
                    // the config so the variants stay correct.
                    .Chip(bwtwo, "Sun2 BWTWO (OBMEM)")
                    .Device(bwtwo.Vram, "Sun2 BWTWO VRAM (OBMEM)")
                    .Chip(sccKbdMouse, "SCC1 Keyboard (OBMEM)")
                // ── Space 1: OBIO — On-Board I/O ──
                .Space(SpaceObio, "OBIO")
                    .Rom(config.PromBaseAddress, config.PromBaseAddress + (uint)promData.Length - 1, promData, "PROM (OBIO native)")
                    .Rom(PromShadowBase, promShadowEnd, promData, "PROM (OBIO 0xEF window)")
                    // SCC2 (serial console) and the RTC are OBIO devices, so they belong in this
                    // space for the same reason bwtwo belongs in OBMEM — see the note there.
                    .Chip(sccSerial, "SCC2 SerialPort (OBIO)")
                    .Chip(rtc, "RTC MM58167B (OBIO)")
                    .Chip(stc, "Am9513 STC (OBIO)")
                // The OBIO frame-0 PROM alias does NOT belong here — it lives in
                // Sun2BootTranslator.ApplyObioPromAlias, and this is why.
                //
                // Installing an alias in this space was tried on 2026-09-02 and changed
                // nothing, which briefly looked like the idea was wrong. It was not; the
                // PLACEMENT was. By the time a lookup reaches this mapper the MMU has already
                // folded the address down to pa = (pfn << 11) | (va & 0x7FF), so the top bits
                // of the virtual address are gone. POST compares a PROM byte read at
                // VA 0x7FFF, and only the full low-16-bit offset finds it: promData[0x7FFF]
                // is 0xFC, while the page offset alone gives promData[0x07FF] = 0x79 and the
                // legacy's `promBase | (va & 0xF800)` gives promData[0x7800] = 0x00. Applying
                // the alias in the translator, where the virtual address is still intact,
                // took POST from 213 distinct PCs to a full clean run.
                // ── Space 2: MBMEM — Multibus / VMEbus Memory ── (SCSI board installed below)
                .Space(SpaceMbmem, "MBMEM")
                // ── Space 3: MBIO — Multibus / VMEbus I/O ── (empty placeholder)
                .Space(SpaceMbio, "MBIO")
                // ── Space 7: ControlSpace — FC=3 register chip wrappers ──
                // Declared here so the bucket EXISTS; the wrappers themselves are installed in
                // the constructor, because they reference the MMU which is only built there.
                //
                // This declaration used to be missing entirely — SpaceControl was a constant
                // referenced nowhere else — so every FC=3 access the boot PROM made fell through
                // to flat RAM and no control register was ever reachable.
                .Space(SpaceControl, "ControlSpace")
                .Build();

            // Sun-2 Multibus SCSI board in Multibus memory space, where a PTE of type MBMEM with
            // physical address 0x80000 reaches it (NetBSD: "sc0 at mbmem0 addr 0x80000").
            // Installed here rather than in the chain above because it exists on the Multibus
            // variant only.
            if (scsi != null)
            {
                bus.GetSpaceMapper(SpaceMbmem).InstallDevice(scsi, "sc0 SCSI (MBMEM)");
            }

            // Endian flows automatically from CpuBase via [CpuDescription] on MC68KCpu.

            // ── Boot-mode reset-vector overlay ──────────────────────────
            // The MC68010 reads SSP from byte 0..3 and PC from byte 4..7
            // (supervisor data, FC=5). With Translator=null at construction
            // the CPU bypasses the MMU and reads from the flat bus, where
            // RAM at 0..7 reads zero — the CPU would then jump to PC=0.
            //
            // Mirror PROM bytes 0..7 into a small overlay at 0x0000_0000
            // so the reset vector reads SSP=PROM[0..3], PC=PROM[4..7]. The
            // overlay is installed enabled at construction; the legacy MMU
            // clears the equivalent boot-mode flag once PROM POST programs
            // the system-enable register. The shipped Sun2MMU does NOT
            // expose a boot-mode toggle, so for now the overlay stays
            // enabled — once Translator flips to _mmu, the CPU's
            // PhysicalBus.ReadPhysical* path is used for translated
            // accesses anyway, bypassing this overlay.
            byte[] resetVector = new byte[8];
            Array.Copy(promData, 0, resetVector, 0, 8);
            bus.InstallOverlay(
                startAddress: 0x0000_0000,
                endAddress: 0x0000_0007,
                data: resetVector,
                readOnly: true,
                name: "Sun2 boot-mode reset vector",
                enabled: true);

            MC68KCpu cpu = new MC68KCpu(bus, CpuLevel.M68010);
            return new BuildBundle(bus, cpu, ramData, promData,
                                   bwtwo, sccKbdMouse, sccSerial, rtc, stc, scsi, ethernet);
        }

        /// <summary>
        /// Install PROM as one or more fast-path RAM regions at
        /// <c>config.PromBaseAddress</c> while carefully avoiding the OBIO
        /// chip windows that the Sun-2 Multibus layout puts inside the
        /// 0x7F_0000-0x7F_7FFF PROM region (SCC2 at 0x7F_2000-0x7F_200F and
        /// RTC at 0x7F_2800-0x7F_281F). Each sub-range gets its own sliced
        /// byte[] copy because <c>FastMemoryRange.Read</c> indexes data
        /// starting at offset 0 — it has no notion of "this region is a
        /// slice starting at offset N of a larger array".
        /// </summary>
        private static void InstallPromSubRanges(MemoryBuilder mem, byte[] promData, Sun2MachineConfig config)
        {
            uint promBase = config.PromBaseAddress;
            uint promEnd = promBase + (uint)promData.Length - 1;

            // Disjoint OBIO chip windows that sit inside the Multibus PROM
            // region. Empty array for VMEbus PROM at 0x40_0000 — no chips
            // inside that window. Each pair is (startInclusive, endInclusive).
            ChipWindow[] avoids;
            if (promBase <= Scc2EndAddress && promEnd >= Scc2BaseAddress)
            {
                avoids = new[]
                {
                    new ChipWindow(Scc2BaseAddress, Scc2EndAddress),
                    new ChipWindow(RtcBaseAddress, RtcBaseAddress + RtcLength - 1),
                };
            }
            else
            {
                avoids = Array.Empty<ChipWindow>();
            }

            uint cursor = promBase;
            for (int i = 0; i < avoids.Length && cursor <= promEnd; i++)
            {
                ChipWindow w = avoids[i];
                if (w.End < cursor) continue;
                uint runStart = cursor;
                uint runEnd = w.Start > 0 ? w.Start - 1 : runStart;
                if (runStart <= runEnd && runEnd <= promEnd)
                {
                    int len = (int)(runEnd - runStart + 1);
                    byte[] slice = new byte[len];
                    Array.Copy(promData, (int)(runStart - promBase), slice, 0, len);
                    mem.ROM(runStart, runEnd, $"PROM (flat, native, sub@0x{runStart:X6})").LoadArray(slice);
                }
                cursor = w.End + 1;
            }

            if (cursor <= promEnd)
            {
                int len = (int)(promEnd - cursor + 1);
                byte[] slice = new byte[len];
                Array.Copy(promData, (int)(cursor - promBase), slice, 0, len);
                mem.ROM(cursor, promEnd, $"PROM (flat, native, sub@0x{cursor:X6})").LoadArray(slice);
            }
        }

        private readonly struct ChipWindow
        {
            public readonly uint Start;
            public readonly uint End;
            public ChipWindow(uint start, uint end) { Start = start; End = end; }
        }

        // ── Lifecycle ─────────────────────────────────────────────────────

        /// <inheritdoc/>
        public override void Reset()
        {
            // The MMU's segment and page maps are NOT cleared here. They are static RAM that the
            // RESET line does not touch, and the boot PROM depends on that: when its warm-start
            // pattern is still in main memory (0x066E/0x0672 holding a value and its complement)
            // it saves the PTE of page 0, maps page 0 onto itself, leaves boot state and jumps
            // back through the old maps. Clearing them here left every page invalid, so that
            // jump took a bus error while stacking a bus error, the 68010 halted at 0xEF02C2,
            // and the app's Reset button gave a black screen for good. A power cycle does lose
            // them - see ColdReset.
            //
            // RESET puts the machine back in boot state, so the CPU's reset-vector fetch at
            // address 0 goes to the boot PROM again. Without this a power cycle after the PROM
            // had left boot state fetched the vector from the bus and took a bus error there.
            _sysEnable.Reset();
            _diagRegister.Reset();
            _busErrRegister.Reset();
            // RESET leaves the frame buffer memory alone, like main RAM; only a power cycle
            // (ColdReset) clears it.
            _bwtwo.ResetControl();
            _sccKbdMouse.Reset();
            _stc.Reset();
            _sccSerial.Reset();
            _rtc.Reset();
            _scsi?.Reset();
            _ethernet?.Reset();
            _sccKbdIrq = false;
            _timer1Irq = false;
            _level7Taken = false;
            _timer2Irq = false;
            _sccSerialIrq = false;
            _bwtwoIrq = false;
            _scsiIrq = false;
            _ethernetIrq = false;
            ClearSunKeyState();
            _cpu.PendingInterruptLevel = 0;
            _cpu.Reset();
            EnterStopped();
        }

        /// <summary>
        /// Power cycle: the MMU maps lose their contents with the power, then main RAM is cleared
        /// and the machine is reset as by <see cref="Reset"/>.
        /// </summary>
        public override void ColdReset()
        {
            ResetDeviceScheduler();   // the power was off, so time starts again at zero
            _mmu.Reset();
            _bwtwo.Reset();
            base.ColdReset();
        }

        /// <summary>
        /// Runs up to <paramref name="maxInstructions"/> instructions, and gives every chip the
        /// clocks each one took.
        /// </summary>
        /// <param name="maxInstructions">
        /// The most instructions to run.
        /// </param>
        /// <returns>
        /// The number of instructions run.
        /// </returns>
        public override long Run(int maxInstructions)
        {
            long executed = RunScheduled(new BoardStep(_cpu, DeviceScheduler!), maxInstructions);
            // Writes the clock chip's RAM to its file a while after software changed it.
            ServiceNonVolatileMemory(executed);
            return executed;
        }

        /// <summary>
        /// One instruction, and then its clocks for the chips.
        /// </summary>
        private readonly struct BoardStep : IScheduledCpuStep
        {
            private readonly MC68KCpu _cpu;
            private readonly DeviceScheduler _scheduler;

            public BoardStep(MC68KCpu cpu, DeviceScheduler scheduler)
            {
                _cpu = cpu;
                _scheduler = scheduler;
            }

            /// <inheritdoc/>
            public void Execute()
            {
                // ExecuteOneSafe turns an access no device answers (WireUnmappedAccessPolicies)
                // into the 68010's own bus error, which the PROM's "is this board fitted?" probes
                // catch. In front of a breakpoint it runs nothing and returns 0 clocks.
                _scheduler.ProcessTicks(_cpu.ExecuteOneSafe());
            }
        }

        // ── bwtwo copy mode ───────────────────────────────────────────────
        //
        // In copy mode the video board writes into the frame buffer every byte that is written
        // to a 128 KB block of main memory (SunBwTwo explains the CSR bits and what SunOS 2.0
        // was measured doing with them). Main RAM is normally one fast-path range, and a write
        // that hits a fast range never reaches a device, so while copy mode is on the RAM from
        // the copy block upward is served by BwTwoCopyBlock instead: same backing array, plus
        // the duplicate write into the frame buffer. RAM below the block stays on the fast path
        // (a fast range starting at 0 indexes the shared array by address, so it can simply be
        // shortened). SunOS puts the block at the top of memory, so only those 128 KB pay the
        // slower path.

        /// <summary>Name of the copy-block device in the OBMEM mapper.</summary>
        private const string CopyBlockDeviceName = "Main RAM with bwtwo copy block (OBMEM)";

        /// <summary>OBMEM space; its main-RAM fast range is reshaped when copy mode changes.</summary>
        private readonly MemorySpace _obmemSpace;

        /// <summary>OBMEM slow-path mapper; holds <see cref="_copyBlock"/> while copy mode is on.</summary>
        private readonly MemoryMapper _obmemMapper;

        /// <summary>RAM from the copy block upward, duplicating copy-block writes into the frame buffer.</summary>
        private readonly BwTwoCopyBlock _copyBlock;

        /// <summary>Reshape main RAM in OBMEM for the copy mode the bwtwo CSR now selects.</summary>
        /// <param name="enabled">True while copy mode is on.</param>
        /// <param name="copyBase">Physical address of the 128 KB copy block.</param>
        private void ApplyBwTwoCopyMode(bool enabled, uint copyBase)
        {
            uint ramEnd = (uint)_ramData.Length - 1;

            // Main RAM is the only fast range at address 0 in OBMEM.
            _obmemSpace.RemoveFastMemory(0);
            _obmemMapper.RemoveDevice(CopyBlockDeviceName);

            if (!enabled || copyBase > ramEnd)
            {
                // A copy block outside installed RAM never sees a write, so there is nothing to
                // duplicate.
                _obmemSpace.InstallFastMemory(0, ramEnd, _ramData, isReadOnly: false, "Main RAM (OBMEM)");
                return;
            }

            if (copyBase > 0)
            {
                _obmemSpace.InstallFastMemory(0, copyBase - 1, _ramData, isReadOnly: false, "Main RAM (OBMEM, below bwtwo copy block)");
            }

            _copyBlock.Place(copyBase, ramEnd);
            _obmemMapper.InstallDevice(_copyBlock, CopyBlockDeviceName);
        }

        /// <summary>
        /// Main RAM from the bwtwo copy block to the end of memory, with each write inside the
        /// block also written to the frame buffer.
        /// </summary>
        private sealed class BwTwoCopyBlock : IMemoryDevice
        {
            private readonly byte[] _ram;
            private readonly SunBwTwo _bwtwo;
            private uint _start;
            private uint _end;

            /// <summary>Create the block over the machine's main RAM.</summary>
            /// <param name="ram">Main RAM backing array (shared with the fast ranges).</param>
            /// <param name="bwtwo">Frame buffer that receives the duplicate writes.</param>
            public BwTwoCopyBlock(byte[] ram, SunBwTwo bwtwo)
            {
                _ram = ram;
                _bwtwo = bwtwo;
            }

            /// <summary>Set the range this device serves.</summary>
            /// <param name="copyBase">Start of the copy block.</param>
            /// <param name="ramEnd">Last RAM address.</param>
            public void Place(uint copyBase, uint ramEnd)
            {
                _start = copyBase;
                _end = ramEnd;
            }

            /// <inheritdoc/>
            public string Name => CopyBlockDeviceName;

            /// <inheritdoc/>
            public string ChipType => "RAM";

            /// <inheritdoc/>
            public bool IsEnabled { get; set; } = true;

            /// <inheritdoc/>
            public void Reset()
            {
            }

            /// <inheritdoc/>
            public uint StartAddress => _start;

            /// <inheritdoc/>
            public uint EndAddress => _end;

            /// <inheritdoc/>
            public uint Size => _end - _start + 1;

            /// <inheritdoc/>
            public ushort MemoryType { get; set; }

            /// <inheritdoc/>
            public bool IsMappedAddress(uint address) => address - _start <= _end - _start;

            /// <inheritdoc/>
            public byte ReadByte(uint address) => _ram[address];

            /// <inheritdoc/>
            public void WriteByte(uint address, byte value)
            {
                _ram[address] = value;
                uint offset = address - _start;
                if (offset < SunBwTwo.CopyBlockSize) _bwtwo.CopyWrite(offset, value);
            }
        }

        // ── Interrupt aggregation ─────────────────────────────────────────
        // ── Bus-error causes, from the legacy SUN2_BUSERROR flags
        // (Emulated.Machines/Sun/Sun2/SunDevices.cs:311-320).

        /// <summary>Bus-error cause: bus timeout — nothing answered at that address.</summary>
        private const byte BusErrTimeout = 0x04;

        /// <summary>Bus-error latch: the cause bits below are meaningful.</summary>
        private const byte BusErrValid = 0x80;

        /// <summary>
        /// Make an access to an address no device claims behave like the hardware: a bus timeout
        /// that faults the CPU, rather than a quiet <c>0xFF</c>.
        /// </summary>
        /// <param name="bus">The system bus whose per-space policies to set.</param>
        /// <remarks>
        /// <para><b>Why a quiet 0xFF is not harmless.</b> The boot PROM finds out which optional
        /// controllers are fitted by touching their registers and seeing whether the access
        /// faults — absence IS the bus error. Returning <c>0xFF</c> tells the PROM that every
        /// possible board is present, and it then waits on one that cannot answer.</para>
        /// <para>That is precisely where this port stopped. With POST passing cleanly, the PROM
        /// wrote <c>0x80</c> to Multibus I/O <c>0x7FEE45</c> and spun for ever at
        /// <c>0xEF8D56</c> waiting for bit 7 to clear, having concluded from a floating
        /// <c>0xFF</c> that a disk controller was installed. Nothing ever reached the screen or
        /// either serial channel, so the machine looked dead when in fact it had booted and was
        /// politely waiting for hardware nobody had plugged in.</para>
        /// <para>Modelled on <c>Sun3Machine.WireUnmappedAccessPolicies</c>, which does the same
        /// job for a machine that reaches <c>login:</c>. The cause bits are the Sun-2's own, not
        /// the Sun-3's, and must not be copied across.</para>
        /// <para>OBIO and control space deliberately keep the default <c>0xFF</c>: the legacy
        /// treats an unmapped read there as a floating bus and an unmapped register write as
        /// silently accepted, and faulting them would break the register probes POST relies on.
        /// </para>
        /// <para>On the VMEbus Sun-2/50 the cause a real machine latches would be
        /// <c>VMEBUSERR</c> (0x40) rather than <c>TIMEOUT</c>. Both make the probe fault, which
        /// is what the PROM tests; the distinction is recorded here rather than acted on,
        /// because nothing yet reads the cause byte back closely enough to tell.</para>
        /// </remarks>
        private void WireUnmappedAccessPolicies(SystemBus.SystemBus bus)
        {
            bus.SetSpaceUnmappedAccessHandler(SpaceObmem, OnBoardMemoryUnanswered, defaultByte: 0xFF);
            bus.SetSpaceUnmappedAccessHandler(SpaceMbmem, RaiseTimeout, defaultByte: 0xFF);
            bus.SetSpaceUnmappedAccessHandler(SpaceMbio, RaiseTimeout, defaultByte: 0xFF);

            // OBIO and ControlSpace: no handler, so the default 0xFF stands.
        }

        // Puts the 3Com board in its Multibus slot, or takes it out. The Sun-2/50 has no board.
        private void FitEthernetBoard(bool fitted)
        {
            if (_ethernet == null || _ethernetController == null || fitted == _ethernetFitted) return;
            _ethernetFitted = fitted;
            MemoryMapper multibusMemory = _cpu.State.PhysicalBus!.GetSpaceMapper(SpaceMbmem);
            if (fitted)
            {
                multibusMemory.InstallDevice(_ethernet, EthernetDeviceName);
                Ethernet.Register(_ethernetController);
                return;
            }

            multibusMemory.RemoveDevice(EthernetDeviceName);
            Ethernet.Unregister(_ethernetController);
            _ethernet.Reset();
        }

        private bool TryReadEthernetOption(string argument)
        {
            const string Prefix = "--" + EthernetOption + "=";
            if (argument == null || !argument.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return false;
            string value = argument.Substring(Prefix.Length);
            bool fitted = value.Equals(EthernetFitted, StringComparison.OrdinalIgnoreCase);
            if (!fitted && !value.Equals(EthernetNone, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException($"Unknown {EthernetOption} value '{value}': use {EthernetFitted} or {EthernetNone}.", nameof(argument));
            }

            FitEthernetBoard(fitted);
            return true;
        }

        /// <summary>
        /// Answer an access in on-board memory space that no device claims: a timeout, except for
        /// main memory that is not fitted in a Multibus Sun-2, which reads back as all ones.
        /// </summary>
        /// <param name="pa">Physical address that nothing claimed.</param>
        /// <param name="space">Memory space of the access.</param>
        /// <param name="isRead">True for a read, false for a write.</param>
        /// <remarks>
        /// A timeout comes only "on cycles that utilize a positive handshaking mechanism" (Sun-2
        /// Architecture Manual, 15 December 1983, section 4.4, page 6). That main memory has none
        /// is inferred from boot PROM revision R: it sizes the memory by writing and reading each
        /// page up to 7 MB, and has no bus error handler at that time. The value read is not
        /// documented; the PROM only needs it to differ from what it wrote. What the VMEbus
        /// Sun-2/50 does is unknown, so it keeps the timeout.
        /// </remarks>
        private void OnBoardMemoryUnanswered(uint pa, int space, bool isRead)
        {
            if (_config.BusType == Sun2BusType.Multibus && pa < _config.BwTwoBaseAddress) return;
            RaiseTimeout(pa, space, isRead);
        }

        /// <summary>Latch a bus timeout and fault the instruction in progress.</summary>
        /// <param name="pa">Physical address that nothing claimed.</param>
        /// <param name="space">Memory space of the access; not part of the latched cause.</param>
        /// <param name="isRead">True for a read, false for a write.</param>
        private void RaiseTimeout(uint pa, int space, bool isRead)
        {
            _busErrRegister.Value = BusErrValid | BusErrTimeout;
            throw new BusErrorException(pa, isRead);
        }

        /// <summary>True once the CPU has taken the level-7 request timer 1 is still holding.</summary>
        private bool _level7Taken;

        /// <summary>
        /// The CPU has taken an interrupt and cleared its pending level; present again whatever
        /// the lines still request.
        /// </summary>
        /// <param name="level">Level just taken.</param>
        /// <param name="vector">Vector used.</param>
        /// <remarks>
        /// <para>The interrupt lines are levels: a device keeps its request up until its driver
        /// clears it, and the CPU takes it again once its mask allows. The CPU core forgets the
        /// pending level when it takes an interrupt, and nothing here told it again, so a second
        /// line that was already up (the SCSI board at level 2 while the level-5 clock interrupt
        /// was taken, say) was lost until some source changed state. The legacy CPU cleared only
        /// the bit of the level it took and kept the others pending.</para>
        /// <para>Level 7 is the exception: the 68000 takes it on the edge, so a level-7 request
        /// still held after it was taken is not presented again (see
        /// <see cref="UpdatePendingInterruptLevel"/>).</para>
        /// </remarks>
        private void OnCpuInterruptAcknowledged(int level, int vector)
        {
            if (level == IrqLevelTimer1) _level7Taken = true;
            UpdatePendingInterruptLevel();
        }

        /// <summary>Route an AM9513 timer interrupt to its IPL.</summary>
        /// <param name="state">True while the timer is asserting.</param>
        /// <param name="timerId">Which counter fired; only 1 and 2 are wired on a Sun-2.</param>
        /// <remarks>
        /// Timer 1 is IPL 7, timer 2 is IPL 5, per the legacy
        /// <c>MachineSun2Memory._stc_OnInterruptTimer</c> (line 638). Counters 3 to 5 exist on
        /// the chip but the Sun-2 does not route them anywhere, so they are ignored rather than
        /// logged as errors — the PROM does program them.
        /// </remarks>
        private void OnStcInterrupt(bool state, byte timerId)
        {
            if (timerId == 1) _timer1Irq = state;
            else if (timerId == 2) _timer2Irq = state;
            else return;

            UpdatePendingInterruptLevel();
        }

        // ── Sun keyboard protocol responder ───────────────────────────────
        //
        // Subscribed to _sccKbdMouse.OnChannelATransmit (channel A is the keyboard, channel B
        // the mouse). Fires whenever the PROM or guest transmits a byte to the keyboard; we
        // synthesise the keyboard's reply straight back into the SCC receive FIFO.
        //
        // WHY THIS MATTERS FAR MORE THAN IT LOOKS. The boot PROM decides where the console goes
        // by probing for a keyboard here. With no reply it announces "Using RS232-A Input" and
        // sends the banner and every later character down the serial line, leaving the bwtwo
        // framebuffer untouched — an all-black screen on a machine whose POST passed perfectly.
        // That is exactly what this port did: POST ran to completion, boot state cleared, and
        // video memory still held not one non-zero byte.
        //
        // Ported from the legacy MachineSun2Memory.SccKbdMouse_OnTxData (line 1637), which had
        // the responder all along — it was simply missed in the move to the NuGet machine. The
        // Sun-3 equivalent is Sun3Machine.OnSccKeyboardChannelATransmit; note the type byte
        // differs between them and must not be copied across.

        /// <summary>Sun keyboard command: reset / identify.</summary>
        private const byte SunKbdCmdReset = 0x01;

        /// <summary>Sun keyboard reply: the keyboard has reset (ack).</summary>
        private const byte SunKbdReplyResetAck = 0xFF;

        /// <summary>
        /// Sun keyboard reply: the layout/identity byte. <b>0x02 for a Sun-2</b>, where the
        /// Sun-3's Type-4 keyboard answers 0x04 — a wrong value here fails the probe as surely
        /// as no answer at all.
        /// </summary>
        private const byte SunKbdReplyType2 = 0x02;

        /// <summary>Sun keyboard reply: IDLE marker, meaning no keys are held down.</summary>
        private const byte SunKbdReplyIdle = 0x7F;

        /// <summary>
        /// Answer the PROM's keyboard probe so it selects the framebuffer console.
        /// </summary>
        /// <param name="cmd">The byte the PROM transmitted to the keyboard on channel A.</param>
        /// <remarks>
        /// Only the reset command draws a reply, matching the legacy handler. The bell, click,
        /// LED and layout commands solicit nothing from a real keyboard, and answering them
        /// would push bytes the PROM never asked for into the receive FIFO.
        /// </remarks>
        private void OnSccKeyboardChannelATransmit(byte cmd)
        {
            if (cmd != SunKbdCmdReset) return;

            _keys.Send(SunKbdReplyResetAck);
            _keys.Send(SunKbdReplyType2);
            _keys.Send(SunKbdReplyIdle);
        }

        // ── IInputMachine: host keys to the Sun-2 keyboard line ──────────────
        //
        // What was missing: the keyboard SCC (channel A) and its reset responder were wired, but
        // the machine did not implement IInputMachine, so no host had anywhere to send a key.
        // The PROM came up on the framebuffer, answered by the reset responder above, and then
        // waited for keys that could never arrive.
        //
        // What a Sun-2 keyboard sends, and where each fact comes from:
        //  * one make code when a key goes down and the same code with bit 7 set when it comes
        //    up; the keyboard itself does not repeat;
        //  * the codes the PROM decodes: its own translation table (see
        //    SunKeyboardMapper.MapHostKeyToSun2 for the offsets), which matches the shared Sun
        //    table except for the arrow keys;
        //  * IDLE (0x7F) once the last held key is released. The PROM's reset handshake already
        //    ends with it (reset ack 0xFF, type 0x02, idle 0x7F), and the PROM translation table
        //    carries a special action at position 0x7F rather than a character, so it is a code
        //    the PROM expects on the line.
        //
        // Bytes are queued straight into the channel A receive FIFO, the same path the Sun-3
        // uses (Sun3Machine.KeyDown). Host auto-repeat is dropped: a key already down is not
        // sent again.

        /// <summary>
        /// The keys held on the Sun-2 keyboard, and the codes sent for them down channel A.
        /// </summary>
        private readonly SunKeyboardKeys _keys;

        /// <summary>
        /// Applies the machine's settings: <c>--ttyb=terminal</c> or <c>--ttyb=printer</c>, what
        /// serial port B is connected to, <c>--ethernet=3com</c> or <c>--ethernet=none</c>, whether
        /// the 3Com board is fitted, and <c>--net=</c>, <c>--net-device=</c> and
        /// <c>--net-forward=</c>, the network of the 3Com board. Arguments for anything else are left alone, so the same
        /// list can carry other machines' settings.
        /// </summary>
        /// <param name="args">The arguments, one setting each.</param>
        /// <exception cref="ArgumentException">Thrown when a value is not one the setting takes.</exception>
        public void ConfigureFromArgs(string[] args)
        {
            if (args == null) return;
            ModemPhoneBookOptions.Apply(CharacterDevices.ModemPhoneBook, args);
            string netMode = "";
            string netDevice = "";
            bool netSeen = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (TryReadEthernetOption(args[i])) continue;
                if (HostNetworkOptions.TryRead(args[i], ref netMode, ref netDevice)) netSeen = true;
                else _serialPrinters.TryConfigure(args[i]);
            }
            if (netSeen) Ethernet.ApplyHostNetworking(netMode, netDevice);
            PortForwardOptions.Apply(Ethernet, args);
        }

        /// <summary>Forward a host key press to the keyboard SCC as a Sun-2 make code.</summary>
        /// <param name="key">Host key from the SDL / Avalonia event pump.</param>
        public void KeyDown(HostKey key)
        {
            _keys.Press(SunKeyboardMapper.MapHostKeyToSun2(key));
        }

        /// <summary>Forward a host key release to the keyboard SCC as a Sun-2 break code.</summary>
        /// <param name="key">Host key from the SDL / Avalonia event pump.</param>
        public void KeyUp(HostKey key)
        {
            _keys.Release(SunKeyboardMapper.MapHostKeyToSun2(key));
        }

        /// <summary>
        /// Type one character as the key strokes a Sun-2 keyboard would send for it.
        /// </summary>
        /// <param name="c">Layout-resolved character from the host, or from paste.</param>
        /// <remarks>
        /// Uses <see cref="SunKeyboardMapper.MapCharToSun"/>; every letter, digit and punctuation
        /// key it can return decodes to that same character in the Sun-2 PROM's own unshifted
        /// and shifted tables. Shift is held exactly when the character needs it: a Shift the
        /// user holds (left or right) is used, never pressed twice, and is lifted for a character
        /// that is unshifted on the Sun (<see cref="SunKeyboardKeys.Type"/>).
        /// </remarks>
        public void TextInput(char c)
        {
            byte code = SunKeyboardMapper.MapCharToSun(c, out bool needsShift);
            _keys.Type(code, needsShift);
        }

        /// <summary>Forget every held key, as a keyboard does when the machine resets.</summary>
        private void ClearSunKeyState()
        {
            _keys.Clear();
        }

        // ── SCSI storage: one bus, targets 0-6, any device type on any target ──
        //
        // What the Sun-2/120 had, from its own boot PROMs (strings in all three images): "sd:
        // Adaptec SCSI disk" / "sd: SCSI 5-1/4 disk" and "st: SCSI tape", next to SMD (xy),
        // Interphase (ip), 9-track (mt, xt) and Archive (ar) controllers that are separate
        // boards not modelled here. No PROM knows a floppy device, and NetBSD's sun2 config has
        // none, so there is no floppy slot.
        //
        // The board is one SCSI bus. A slot unit is a SCSI target ID, 0-6 (7 is the board itself,
        // Sun2SCSIBoard's initiator ID), and every target can hold any kind of device, chosen per
        // target when media is mounted: a hard disk (the Adaptec ACB-4000 the PROM names), a QIC
        // tape drive (the Emulex MT-02 bridge) or a CD-ROM. This replaces the earlier pair of
        // slots, "hdd" and "tape", which modelled the device kind as a property of the slot and so
        // could not express a bus where any ID takes any device.
        //
        // Where the PROM looks, measured with Sun2KeyboardAndStorageTests: sd(0,0,0) selects
        // target 0 and st(0,0,0) selects target 4.

        /// <summary>Slot id of the SCSI bus in the host-facing storage registry.</summary>
        public const string ScsiSlotId = "scsi";

        /// <summary>Device type id: a hard disk (the Adaptec ACB-4000 preset by default, which SunOS needs here).</summary>
        public const string ScsiDeviceDisk = ScsiStorageSlot.DiskType;

        /// <summary>Device type id: a QIC tape drive (the Emulex MT-02 preset by default).</summary>
        public const string ScsiDeviceTape = ScsiStorageSlot.TapeType;

        /// <summary>Device type id: a CD-ROM drive (the generic CD-ROM preset by default).</summary>
        public const string ScsiDeviceCdrom = ScsiStorageSlot.CdromType;

        /// <summary>Controller id the SCSI board's targets use with the StorageManager.</summary>
        private const string ScsiControllerId = "scsi0";

        /// <summary>Number of SCSI targets a host can mount (IDs 0-6).</summary>
        private const int ScsiTargetCount = 7;

        /// <summary>
        /// The SCSI storage slot shared with the other Sun machines (see <c>Sun3Machine</c>), or
        /// <c>null</c> when this configuration has no SCSI board.
        /// </summary>
        private ScsiStorageSlot? _scsiSlot;

        /// <summary>
        /// Registers the "scsi" slot (targets 0-6, a device type and drive model per target) with the
        /// storage registry.
        /// </summary>
        private void RegisterScsiStorageSlots()
        {
            if (_scsi == null) return;
            _scsiSlot = new ScsiStorageSlot(
                _scsi,
                ScsiControllerId,
                ScsiTargetCount,
                -1,
                "Sun2",
                StorageManager.Mount,
                StorageManager.MountFromData,
                StorageManager.Unmount,
                defaultDiskModel: "AdaptecACB4000",
                defaultTapeModel: "EmulexMT02",
                defaultCdromModel: "GenericCDROM");
            Storage.RegisterSlot(
                _scsiSlot.Descriptor(
                    ScsiSlotId,
                    "Sun-2 SCSI bus on the Multibus SCSI board; unit = target ID 0-6 (7 is the board). "
                    + "The PROM boots sd(0,0,0) from target 0 and st(0,0,0) from target 4."),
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
        /// The device type id, or <c>null</c> for none or when there is no SCSI board.
        /// </returns>
        public string? GetScsiTargetDeviceType(int unit) => _scsiSlot?.TargetDeviceType(unit);

        /// <summary>
        /// SCSI board DMA read: translate the DVMA virtual address through the MMU in the system
        /// context and read the byte from wherever the page points.
        /// </summary>
        /// <param name="address">Virtual address the board supplies (its DMA address plus 0xF00000).</param>
        /// <param name="data">The byte read, zero-extended.</param>
        /// <param name="size">Transfer width; the board only issues byte transfers.</param>
        /// <returns><c>false</c> when the page is not mapped, so the transfer fails like an unmapped DVMA cycle.</returns>
        private bool ScsiDmaRead(uint address, out uint data, Sun2SCSIDmaSize size)
        {
            data = 0;
            if (size != Sun2SCSIDmaSize.Byte) return false;
            if (!_mmu.Translate(address & 0x00FF_FFFFu, AccessKind.Read, 5, out uint pa, out int space, out _))
            {
                return false;
            }

            // A DVMA cycle that nothing answers fails the transfer; it is not a CPU bus error,
            // so it must not unwind the instruction loop the way a CPU access would.
            try
            {
                data = _cpu.State.PhysicalBus!.ReadPhysical(pa, space);
            }
            catch (BusErrorException)
            {
                return false;
            }

            return true;
        }

        /// <summary>SCSI board DMA write: the mirror of <see cref="ScsiDmaRead"/>.</summary>
        /// <param name="address">Virtual address the board supplies (its DMA address plus 0xF00000).</param>
        /// <param name="data">Byte to store, in the low 8 bits.</param>
        /// <param name="size">Transfer width; the board only issues byte transfers.</param>
        /// <returns><c>false</c> when the page is not mapped or not writable.</returns>
        private bool ScsiDmaWrite(uint address, uint data, Sun2SCSIDmaSize size)
        {
            if (size != Sun2SCSIDmaSize.Byte) return false;
            if (!_mmu.Translate(address & 0x00FF_FFFFu, AccessKind.Write, 5, out uint pa, out int space, out _))
            {
                return false;
            }

            try
            {
                _cpu.State.PhysicalBus!.WritePhysical(pa, space, (byte)data);
            }
            catch (BusErrorException)
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// Recompute the highest pending interrupt level from all aggregated
        /// chip IRQ sources and write it into the CPU's
        /// <see cref="MC68KCpu.PendingInterruptLevel"/>. Sun-2 IRQ map (legacy
        /// <c>MachineSun2Memory.cs:1664-1700</c>):
        /// IPL 6 = SCC kbd/mouse + SCC serial + bwtwo VSYNC; IPL 3 = 3Com Ethernet board;
        /// IPL 2 = Sun-2 SCSI board.
        /// IPL 1-3 also come from the software interrupt bits of the system-enable register, and
        /// nothing reaches the CPU while that register's EN.INT bit is clear.
        /// </summary>
        private void UpdatePendingInterruptLevel()
        {
            // A level-7 request is taken once per rising edge; see OnCpuInterruptAcknowledged.
            if (!_timer1Irq) _level7Taken = false;

            // EN.INT gates every interrupt source, as in the legacy machine, which disabled the
            // CPU's interrupt input until a SYSENABLE write set EN.INT
            // (MachineSun2Memory.WriteMemory, CpuEnableInterrupts).
            if (!_sysEnable.InterruptsEnabled)
            {
                _cpu.PendingInterruptLevel = 0;
                return;
            }

            // While timer 1 holds level 7 the priority encoder shows 7, so no lower level can
            // be seen; once that request has been taken there is nothing new to present.
            if (_timer1Irq && _level7Taken)
            {
                _cpu.PendingInterruptLevel = 0;
                return;
            }

            bool anyScc = _sccKbdIrq || _sccSerialIrq || _bwtwoIrq;

            // Highest pending level wins. Timer 1 is IPL 7 and sits above the SCCs; timer 2 is
            // IPL 5 and sits below them but above SCSI. Both were unreachable until the AM9513
            // was wired, which is why this used to consider only two sources.
            int level = 0;
            if (_timer1Irq) level = IrqLevelTimer1;
            else if (anyScc) level = IrqLevelScc;
            else if (_timer2Irq) level = IrqLevelTimer2;
            else if (_ethernetIrq) level = IrqLevelEthernet;
            else if (_scsiIrq) level = IrqLevelScsi;

            // Software interrupts on levels 1-3 (EN.INT1-3). Level 2 is shared with the SCSI
            // board; either one asserts it.
            int soft = _sysEnable.SoftwareInterruptLevel;
            if (soft > level) level = soft;
            _cpu.PendingInterruptLevel = level;
        }
    }
}
