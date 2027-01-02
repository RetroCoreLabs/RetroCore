//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using RetroCore.Abstractions.Memory;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Cpu;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Printing;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;
using RetroCore.Devices.SCSI;
using RetroCore.Chips.Mostek;
using RetroCore.Common;
using RetroCore.Common.Format;
using RetroCore.Chips.Sun;
using RetroCore.Chips.Sun.Ethernet;
using RetroCore.Chips.Sun.SCSI;
using RetroCore.Chips.Sun.Sun4mBus;
using RetroCore.Chips.Zilog.SCC.Z8530;
using RetroCore.CPU.Base;
using RetroCore.CPU.SPARC;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Console;
using RetroCore.Machines.Base.Scheduler;
using RetroCore.Adapters.Console.Zilog;
using RetroCore.SystemBus;

namespace RetroCore.Machines.Sun4m
{
    /// <summary>
    /// The general Sun-4m board: base of the SPARCstation 10 and 20, and by itself the board OpenBIOS runs on.
    /// </summary>
    /// <remarks>
    /// The SPARCstation 5 and 4 are <see cref="Sun4mMicroSparc2Machine"/>, the LX and the SPARCclassic
    /// <see cref="Sun4mMicroSparcMachine"/>: they run their own Sun PROMs.
    /// <para>
    /// OpenBIOS cannot run on the SPARCstation 5's board. Its fifth instruction (offset 0x5EFC) stores
    /// to a fw_cfg device through ASI 0x2D and takes the memory size and the model from it; no Sun has
    /// one, and it maps that device at PA 0xD_00000510, which a 31-bit microSPARC-II address does not
    /// reach. So it keeps this board, with the parts at the SPARCstation 5's addresses, a cgthree
    /// (<see cref="SunCgThree"/>) at 0x50000000 and a fw_cfg device.
    /// </para>
    /// <para>
    /// The SPARCstation 10 and 20 have their own SuperSPARC map and parts, and no fw_cfg.
    /// </para>
    /// </remarks>
    [Machine(
        // The Sun abort key, shown in a host's window title (text kept beside the key mapping).
        KeyHints = new[] { RetroCore.Chips.Sun.SunKeyboardMapper.AbortKeyHint },
        // F11 is the Sun L1 (Stop) key: a host window gives it to the machine and keeps it off full screen.
        ClaimedHostKeys = new[] { RetroCore.Abstractions.Input.HostKey.F11 },
        CpuClockHz = 85_000_000,
        FolderName = "Sun4m",
        WindowTitle = "Sun-4m with OpenBIOS (WIP)",
        Description = "Sun-4m with OpenBIOS (openbios-sparc32), the free boot PROM, on a board with the SPARCstation 5's addresses. It is no real Sun; the Suns with their own PROMs have their own entries. Without the cgthree FCode ROM the console is ttya.",
        Id = "sun4m",
        DisplayName = "Sun-4m with OpenBIOS (WIP)",
        Family = "SPARC",
        Vendor = "Sun Microsystems",
        // OpenBIOS's own card driver maps 1024 x 768 bytes of video memory, so that is the size
        // it can draw. Sun's card is 1152x900 (see SunCgThree).
        ScreenWidth = 1024,
        ScreenHeight = 768,
        XFactor = 1,
        YFactor = 1,
        Tags = new[] { "sun", "sun-4m", "sparc", "v8", "workstation", "sparcstation", "wip" })]
    [MediaDirectory(MachineMediaType.HardDisks, "HardDisks", "Sun-4m SCSI disk images")]
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "Sun-4m OpenBIOS / OBP PROM images")]
    [MediaDirectory(MachineMediaType.BIOS, "Fcode", "Sun-4m SBus FCode device ROMs (the cgthree and TCX FCode ROMs)")]
    // The same file as the OpenBios row of Sun4mMachineConfig. No Sizes: OpenBIOS builds vary in length.
    [MachineRom("prom", Required = true,
        Description = "OpenBIOS for SPARC (openbios-sparc32).",
        Files = new[] { "openbios-sparc32" },
        TestedSize = 382_080,
        TestedMd5 = "8f04b918cf639ee150dae47a231bc4ce")]
    // The build QEMU 10.0.0 carries: the tested file. Measured on the file at this address, 2 January 2027.
    [MachineFreeRom("prom", "OpenBIOS for SPARC (from QEMU 10.0.0)",
        License = "GNU GPL version 2",
        ProjectUrl = "https://github.com/openbios/openbios",
        Url = "https://raw.githubusercontent.com/qemu/qemu/v10.0.0/pc-bios/openbios-sparc32",
        FileName = "openbios-sparc32",
        Size = 382080,
        Sha256 = "f623853eb59c276e42b1d74c020ae56904dd9cb02916cea9156daa7c42781ae7")]
    [MachineRom(CardSlot, Required = false, MediaType = MachineMediaType.BIOS,
        Description = "ROM of the cgthree graphics card. Without it the machine runs, but shows no picture.",
        Files = new[] { "QEMU,cgthree.bin", "cgthree-fcode.bin" },
        TestedSize = 850,
        TestedMd5 = "99133378a8a9e141e133773f6d2480b0")]
    // Built from OpenBIOS too (pc-bios/README of QEMU 10.0.0). Measured like the one above.
    [MachineFreeRom(CardSlot, "OpenBIOS for SPARC (from QEMU 10.0.0)",
        License = "GNU GPL version 2",
        ProjectUrl = "https://github.com/openbios/openbios",
        Url = "https://raw.githubusercontent.com/qemu/qemu/v10.0.0/pc-bios/QEMU,cgthree.bin",
        FileName = "QEMU,cgthree.bin",
        Size = 850,
        Sha256 = "a99f3a06fdac5cf5d72bd0fd24647d897302c3ff8e918add65168185f8cbdf4d")]
    // ── User-configurable runtime options (machine.start --args "k=v") ──
    // Surfaced by `machine.info sun4m` so users discover the knobs.
    // Each maps to a firmware-config (fw_cfg) or NVRAM key OpenBIOS reads;
    // knobs the PROM ignores aren't exposed here.
    // Note: validation + actual ConfigureFromArgs wiring lands in a
    // follow-up — these attributes are currently doc-only / discovery.
    // The exception is net / net-device below: ConfigureFromArgs applies those.
    [MachineOption(Name = "ram", Default = "32", Values = "16|32|64|128|256",
        Description = "Main memory size in megabytes (FW_CFG_RAM_SIZE).")]
    [MachineOption(Tab = MachineOptionTab.Media, Name = "boot", Default = "disk", Values = "disk|disk:a|net|cdrom",
        Description = "OBP boot device hint (FW_CFG_BOOT_DEVICE). Falls through to the OBP '0 >' prompt when nothing's mounted.")]
    [MachineOption(Name = "prom-env", Repeatable = true,
        Description = "Repeatable K=V (e.g. 'auto-boot?=false', 'boot-args=-s') written into the NVRAM CHRP system partition. OBP reads these as OpenBoot environment variables.")]
    // Host networking for the "le" LANCE, the same two options the Sun-3 and the RISC-V machine
    // offer, read and applied by the shared HostNetworkOptions / EthernetManager code so a value
    // means the same on every machine. In an .ini startup script the net.* commands do the same
    // at run time (net.devices, net.pcap NUMBER, net.off, net.status).
    [MachineOption(Tab = MachineOptionTab.Ports, Name = RetroCore.Machines.Base.Network.HostNetworkOptions.Net, Default = "none",
        Values = RetroCore.Machines.Base.Network.HostNetworkOptions.NetValues,
        ValueLabels = RetroCore.Machines.Base.Network.HostNetworkOptions.NetValueLabels,
        ValueDescriptions = RetroCore.Machines.Base.Network.HostNetworkOptions.NetValueDescriptions,
        ValueParameters = RetroCore.Machines.Base.Network.HostNetworkOptions.NetValueParameters,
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
    // Not sealed: each other Sun-4m model is a thin subclass with its own catalogue entry (Sun4mVariants.cs).
    // What serial port B (ttyb) is connected to: a terminal tab or a serial printer. SPARCclassic
    // Engine OEM Technical Manual (801-3137-10), Part Three, Appendix M.2, NCR89C105 (SLAVIO) Chip
    // Specification: the 89C105 holds two 85C30 serial controllers, one for the keyboard and mouse
    // and one for the general purpose tty ports (overview, p.6-25), with the TTYB control and data
    // ports in its chip-level address map (Table 6-7, p.6-24). The Sun-4m machines here all have
    // that SLAVIO serial controller.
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
    public class Sun4mMachine : MachineBase, IGraphicsMachine, IConsoleHost, IInputMachine, IConfigurableMachine, ISparcMemoryPath,
        IPrinterMachine, IPrinterPortMachine, IDisposable
    {
        // ── sun4m OBIO address map (per SunOS sys/sun4m/) ──
        private const uint Sun4mIommuBase = 0x10000000;
        private const uint Sun4mTcxBase = 0x50000000;
        private const uint Sun4mApcBase = 0x6A000000;   // SLAVIO APC (Aux Power Control)
        private const uint Sun4mSysCtrlBase = 0x70000000;   // SLAVIO SYSCTRL (4 bytes)
        private const uint Sun4mScc0Base = 0x71000000;   // keyboard / mouse
        private const uint Sun4mScc1Base = 0x71100000;   // serial console
        private const uint Sun4mNvramBase = 0x71200000;   // MK48T08 (8 KB)

        // Default OpenBIOS CHRP environment variables seeded into the NVRAM
        // system partition. "screen" + "keyboard" pick the framebuffer
        // (cgthree) + SCC0-keyboard input path that the SDL host already
        // wires through IGraphicsMachine.GetDisplayBuffer / IInputMachine
        // KeyDown/KeyUp. Without these, OpenBIOS falls through to fw_cfg
        // defaults — which select "ttya" when no screen is configured.
        private static readonly string[] DefaultNvramEnvVars =
        {
            "input-device=keyboard",
            "output-device=screen",
        };
        private const uint Sun4mAux1Base = 0x71800000;   // SLAVIO AUX1
        private const uint Sun4mAux2Base = 0x71900000;   // SLAVIO AUX2
        private const uint Sun4mLedBase = 0x71B00000;   // SLAVIO LED (2 bytes)
        private const uint Sun4mCfgBase = 0x71C00000;   // SLAVIO CFG
        private const uint Sun4mDiagBase = 0x71C80000;   // SLAVIO DIAG
        private const uint Sun4mMdmBase = 0x71D80000;   // SLAVIO MDM (modem control)
        private const uint Sun4mSlavioTimerCpu0Base = 0x71D00000; // CPU0 timer
        private const uint Sun4mSlavioTimerSysBase = 0x71D10000; // system counter
        private const uint Sun4mSlavioIntCpuBase = 0x71E00000; // per-CPU INTCTL block
        private const uint Sun4mSlavioIntMasterBase = 0x71E10000; // master INTCTL block
        private const uint Sun4mDmaBase = 0x78400000;
        private const uint Sun4mEspBase = 0x78800000;
        private const uint Sun4mLanceBase = 0x78C00000;
        private const uint Sun4mPromBase = 0xFFD00000;   // OpenBIOS / OBP 1 MiB

        /// <summary>
        /// Name of the machine option of the SPARCstation 10 and 20 that switches the CPU's generated
        /// code (<see cref="CpuOptions.Jit"/>) on or off (<c>--jit=auto|true|false</c>).
        /// </summary>
        public const string JitOption = "jit";

        // What the option says in the machine's list of options.
        internal const string JitDescription = "Run the CPU's instructions as generated x86-64 code, which is faster. The machine runs the same with it off. "
            + "It works on x86-64 Linux and Windows; elsewhere the setting changes nothing. Automatic is on for Linux and off for Windows, where it has not been tried yet.";

        internal const string JitValues = "auto|true|false";
        internal const string JitLabels = "auto=Automatic|true=On|false=Off";
        internal const string JitValueDescriptions = "auto=On for x86-64 Linux, off for every other system.";

        // ── SPARCstation 10 / 20 (SuperSPARC) physical map, PA bits 35:32 = bus space ──
        // No Sun document for the SS10 / SS20 board address map has been found. Each address
        // below is one the real Sun PROM (ss10_v2.25_rom / ss20_v2.25_rom, OBP 2.25) uses:
        //  - PROM at PA 0xF_F0000000: the Viking resets into boot mode and fetches its first
        //    instruction from PA 0xFF0000000 (Viking User Documentation, Sun 800-4510-02 rev 2.00,
        //    4.3.1 page 54); the PROM reads its own strings at that address through ASI 0x2F
        //    (the routine at PROM offset 0x26D3C reads "Available Memory 0x" at 0xF0027640).
        //  - ttya: the PROM's console output routine at PROM offset 0x26CF0 polls RR0 bit 2 at
        //    0xF1100004 (ASI 0x2F) and writes the character to 0xF1100006: channel A of the
        //    serial SCC, control at +4 and data at +6, as on the other Sun-4m machines.
        //  - NVRAM: the routine at PROM offset 0x26D3C reads byte 1 at 0xF1200001.
        //  - AUX1: the PROM sets bit 0 (LED) of 0xF1800000 at PROM offset 0x26354.
        //  - the system control register: the PROM reads 0xF1F00000 at PROM offset 0x263CC
        //    ("at physical address 1F0 0000" of the chip, NCR89C105 manual page 6-35).
        // The SLAVIO addresses, with the prtconf and boot log sources for each, are in
        // Sun4mSlavioAddresses.Ss10Ss20Obio; the DMA2 ones in Sun4mDma2Addresses.Ss10Ss20SlotF.
        private const int SuperSparcObioSpace = 0xF;
        private const uint SuperSparcPromBase = 0xF000_0000u;

        // The MBus-to-SBus bridge registers: the PROM's first load (PROM offset 0x26228) reads
        // 0xE0001008 through ASI 0x2F, and NetBSD attaches iommu0 at "ioaddr 0xe0000000" on a
        // real SPARCstation 20 (see MbusSbusBridge).
        private const uint SuperSparcBridgeBase = 0xE000_0000u;

        // PA[35:32] of the SBus slots on the SS10 / SS20: the sbus node's ranges in the SS20
        // prtconf (kernel.org prtconfs tree) map slot n to PA 0xE_(n * 0x10000000).
        private const int SuperSparcSbusSpace = 0xE;
        // Slots 0 to 3 take the SBus cards (the "ranges" of the real machines' sbus node).
        private const int SuperSparcCardSlotCount = 4;

        // SS10 / SS20: where the on-board DBRI is (the "SUNW,DBRIe" node of the real machines'
        // prtconfs): SBus slot 14 on the SS20; slot 15 on the SS10, REG0 at 0x08010000 and the ID
        // code at 0x08000000 (the SS10 PROM's probe reads its first byte there; measured).
        private const int SuperSparcDbriSlotSs20 = 14;
        private const int SuperSparcDbriSlotSs10 = 15;
        private const uint SuperSparcDbriRegistersSs10 = 0x0801_0000u;
        private const uint SuperSparcDbriIdCodeSs10 = 0x0800_0000u;

        // SS10 / SS20: the standard screen, a TurboGX+ card (Sun 501-2253). The real boards have a
        // cgfourteen, which is not built; the card stands in until it is (Ronny, 2026-12-29). Which
        // of the four card slots it is in is a choice, not a fact.
        private static readonly SunSbusScreenCard[] s_standardCards =
            { SunSbusScreenCard.TurboGxPlus, SunSbusScreenCard.Empty, SunSbusScreenCard.Empty, SunSbusScreenCard.Empty };
        private static readonly SunSbusScreenCard[] s_noCards = new SunSbusScreenCard[4];

        // SS10 / SS20: the ECC memory controller registers at PA 0xF_00000000 (the reg property
        // of the eccmemctl node in the real machines' prtconfs).
        private const uint SuperSparcEccBase = 0x0000_0000u;

        // SS20: the SX registers at PA 0xF_80000000 (the SUNW,sx node of the real SS20 prtconf).
        private const uint SuperSparcSxBase = 0x8000_0000u;

        // SS10 / SS20: the eight 64 MB SIMM slots fill PA 0 to 0x1FFFFFFF; each slot's second
        // window is at 0x80000000 + the slot address (the PROM's probe at PROM offset 0x55E94).
        private const uint SuperSparcSlotSize = 0x0400_0000u;
        private const uint SuperSparcSlotSpaceSize = 8u * SuperSparcSlotSize;
        private const uint SuperSparcSlotSecondWindow = 0x8000_0000u;

        // The ESP's input clock on the SS10 and SS20: clock-frequency 0x02625A00 (40 MHz) on the
        // esp node of the SS20 prtconf (kernel.org prtconfs tree); real SS10 and SS20 boot logs
        // print "ESP200 40Mhz" / "ESP200, 40MHz".
        private const int SuperSparcEspClockHz = 40_000_000;
        private const int NvramIdpromOffset = 0x1FD8;

        // SLAVIO master interrupt sources (NCR89C105 Figure 6-11), with the level each
        // one reaches the CPU at (Table 6-24).
        private const int IrqKeyboardMouse = 14;  // K  - level 12
        private const int IrqSerial = 15;         // S  - level 12
        private const int IrqEthernet = 16;       // E  - level 6
        private const int IrqScsi = 18;           // SC - level 4
        private const int IrqSystemTimer = 19;    // T  - level 10
        // The MBus module ID of the first processor, which the memory controller records: the PROM's
        // ECC tests expect 8 (OBP 2.25, offsets 0x881C and 0x89D4).
        private const int SuperSparcModuleId = 8;

        private readonly Sun4mMachineConfig _config;
        private readonly SPARCCpu _cpu;
        private readonly Srmmu _srmmu;

        // The SuperSPARC MMU of the SS10 / SS20, over _srmmu; null on the other variants.
        private readonly SuperSparcMmu? _superSparcMmu;

        // SS10 / SS20: which alternate spaces the log has already named as not built, by ASI and load or store.
        private readonly bool[] _notBuiltLogged = new bool[512];

        // The SuperSPARC on-chip caches and store buffer of the SS10 / SS20 (Viking manual 4.7,
        // 4.8, 4.12); null on the other variants.
        private readonly SuperSparcCaches? _superSparcCaches;
        private readonly SuperSparcStoreBuffer? _superSparcStoreBuffer;
        private readonly SuperSparcInterruptInput? _superSparcInterruptInput;

        // The SS10 / SS20 cached load, store and fetch path over those caches (Viking manual 4.7,
        // 4.8, chapter 8); the CPU's memory path on those variants, null on the others.
        private readonly SuperSparcCachePath? _superSparcCachePath;

        // True while the CPU reads or writes the bus (ReadPhysicalSized, WritePhysicalSized): only
        // then can an access end in an error answer (OnSuperSparcUnmapped).
        private bool _superSparcCpuAccess;

        // SS10 / SS20: set while a DVMA access of an SBus master is on the bus, which can happen
        // inside a CPU store that starts the master, and whether nothing answered it.
        private bool _superSparcDvmaAccess;
        private bool _superSparcDvmaUnanswered;
        private bool _dvmaErrorLogged;

        // SS10 / SS20: set while the bus has answered a buffered store with an error, until the store
        // buffer has taken the store back (KeepFailedStore).
        private bool _bufferedStoreFailed;
        private bool _selfTestResetPending;
        private bool _unknownSpaceLogged;
        private bool _storeErrorLogged;

        // The SS10 / SS20 MBus-to-SBus bridge registers; null on the other variants.
        private readonly MbusSbusBridge? _bridge;

        // SS10 / SS20: the ECC memory controller (EMC / SMC) at PA 0xF_00000000.
        private readonly SunEccMemoryController? _eccMemoryController;

        // SS20: the SX pixel processor of the SMC at PA 0xF_80000000; null on the other boards.
        private readonly SunSx? _sx;

        // The SS10 / SS20 on-board I/O: the SLAVIO part at the obio addresses and the DMA2 part in
        // SBus slot 15, the same parts the LX and SS5 build at their own addresses. Null on the
        // other variants of this class, which build their chips one by one.
        private readonly Sun4mSlavio? _slavio;
        private readonly Sun4mDma2? _dma2;
        private readonly Sun4mSbus? _sbus;

        // SS10 / SS20: set by a write of SR to the system control register, done after the
        // instruction that wrote it.
        private bool _softwareResetPending;
        private readonly Sun4mIommu _iommu;
        private readonly SlavioIntCtl _intCtl;
        private readonly SlavioTimer _slavioTimer;
        private readonly SlavioMisc _slavioMisc;
        private readonly Sun4mFwCfg _fwCfg;
        private readonly Mostek48T08 _nvram;          // MK48T08 placeholder; covers first 2 KB only
        private readonly Z8530SCC _sccConsole;
        private readonly Z8530SCC _sccKeyboard;

        /// <summary>
        /// The keys held on the Sun keyboard, and the codes sent for them down SCC0 channel A.
        /// </summary>
        private readonly SunKeyboardKeys _keys;
        // The raw chip-port adapters bridge the SCC channels to IMachineConsole.
        // TX-history retention for late-attaching renderers (typical for
        // dual-surface machines via `console.show` after `machine.start`) is NOT
        // wired here — MachineBase applies it centrally for every IConsoleHost
        // machine, so the history ring stays a host concern and Chips.Zilog stays
        // pure silicon emulation.
        private readonly IMachineConsole _ttya;
        private readonly IMachineConsole _ttyb;
        private readonly IMachineConsole[] _consoles;

        // The ttyb setting (terminal or serial printer) and the printer on it.
        private readonly Z8530PrinterPorts _serialPrinters;

        // SS10 / SS20: SBus clocks of one counter/timer register read, and of the time from its
        // start to the moment the count is sampled. NCR89C105 Figure 6-37 as drawn, with the same
        // assumptions as on the SS5 (Sun4mMicroSparc2Machine). The time the read needs on the MBus and
        // in the bridge is not known and not counted, nor is that of any other SBus access but the
        // boot PROM's.
        private const int CounterReadSbusClocks = 19;
        private const int CounterSampleSbusClocks = 17;

        // SS10 / SS20: SBus clocks of one byte cycle of the boot PROM, which is on the 8-bit bus of the
        // SLAVIO as on the SS5: NCR89C105 Figure 6-27 as drawn, with the same assumptions
        // (Sun4mMicroSparc2Machine). A fetch from it is four, one that the instruction cache holds
        // none. The PROM's processor counter test (OBP 2.25, offset 0x106A0) waits 2.1 s for an
        // interrupt in a loop of 0x80000 passes run from the PROM.
        private const int EpromByteCycleSbusClocks = 11;

        // The boot PROM of the SS10 / SS20; null on the other models.
        private readonly BytewideEprom? _eprom;

        // Counter/timer reads of the instruction now running (SuperSparcCounterSampleTime).
        private int _counterReads;

        // The parallel port (SS10 / SS20, on the DMA2) and ttyb, as the printer lists hand them out.
        private readonly Sun4mPrinterPorts _printers;
        private readonly SunESPBoard? _espBoard;

        private const string Sun4mScsiControllerId = "scsi0";
        private readonly SunLance? _lance;
        // The picture OpenBIOS's card driver maps: 0xC0000 bytes of video memory.
        private const int OpenBiosWidth = 1024;
        private const int OpenBiosHeight = 768;

        private const string NoCardDriver = "The cgthree card has no ROM: QEMU,cgthree.bin is not in the Fcode folder.";
        private readonly string? _missingScreenRom;

        // The ROM slot of the cgthree card on the board for OpenBIOS.
        private const string CardSlot = "cgthree";

        private readonly IChip? _displayChip;

        private readonly byte[] _promData;

        /// <summary>Strongly-typed accessor for the SPARC CPU.</summary>
        public SPARCCpu Sparc => _cpu;

        /// <summary>The Mostek MK48T08 NVRAM + TOD chip. 8 KB battery-backed; IDPROM blob in bytes 0..31, PROM EEPROM partition in the upper region, clock at 0x1FF8..0x1FFF.</summary>
        public Mostek48T08 Nvram => _nvram;

        /// <summary>SPARC Reference MMU (v8, 3-level walk). Wired into <see cref="SPARCCpu.State"/>.Translator at construction; PROM controls it via ASI 0x04 (mmuregs).</summary>
        public Srmmu Mmu => _srmmu;

        /// <summary>SBus IOMMU. ESP / LANCE DMA goes through here when bit 0 of its control register is set.</summary>
        public Sun4mIommu Iommu => _iommu;

        /// <summary>SLAVIO interrupt controller. Chip IRQ events route through here to the CPU's PIL via <c>SPARCCpu.RaiseInterrupt</c>.</summary>
        public SlavioIntCtl InterruptController => _intCtl;

        /// <summary>SLAVIO timer (system counter + CPU0 counter). Drives the IPL-14 system tick when the OS programs its limit.</summary>
        public SlavioTimer Timer => _slavioTimer;

        /// <summary>SLAVIO misc / aux register block (APC, AUX1, AUX2, CFG, DIAG, MDM, LED, SYSCTRL). Power-fail IRQ routed to IntCtl source 30 (IPL 15 NMI).</summary>
        public SlavioMisc Misc => _slavioMisc;

        /// <summary>Firmware-config (fw_cfg) virtual device. Lives at PA 0x510/0x512 via ASI 0x2D. OpenBIOS-sparc32's entry.S reads RAM size / machine ID / boot params here.</summary>
        public Sun4mFwCfg FwCfg => _fwCfg;

        /// <summary>Console SCC at 0x71100000 — channel A = ttya, channel B = ttyb.</summary>
        public Z8530SCC SccConsole => _sccConsole;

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
        /// The DMA2 parallel port (SS10 / SS20), or null on a model without the DMA2 part.
        /// </summary>
        public RetroCore.Chips.Sun.Dma2ParallelPort? ParallelPort => _dma2?.Parallel;

        /// <summary>Raw chip-side view of <c>ttya</c> (SCC1 channel A) — the primary serial console. PROM banner + OpenBIOS prompt land here. For the history-buffered port a host should attach to, use <see cref="MachineBase.PrimaryConsolePort"/>.</summary>
        public IMachineConsole Ttya => _ttya;

        /// <summary>Raw chip-side view of <c>ttyb</c> (SCC1 channel B) — secondary serial port (modem on real Sun-4m). For the history-buffered port, use <see cref="MachineBase.ConsolePorts"/>.</summary>
        public IMachineConsole Ttyb => _ttyb;

        /// <inheritdoc/>
        /// <remarks>
        /// The printer on the parallel port, then the printer on ttyb while the <c>ttyb</c>
        /// setting is <c>printer</c>.
        /// </remarks>
        public System.Collections.Generic.IReadOnlyList<IPrinterDevice> Printers => _printers.Printers;

        /// <inheritdoc/>
        /// <remarks>
        /// The parallel port on the DMA2, port id <c>parallel</c>, then the printer on ttyb, port id
        /// <c>ttyb</c>, while the <c>ttyb</c> setting is <c>printer</c>.
        /// </remarks>
        public System.Collections.Generic.IReadOnlyList<PortPrinter> PrinterPorts => _printers.PrinterPorts;

        /// <inheritdoc/>
        public event PrinterListChangedHandler PrintersChanged
        {
            add => _printers.PrintersChanged += value;
            remove => _printers.PrintersChanged -= value;
        }

        /// <inheritdoc/>
        IMachineConsole IConsoleHost.PrimaryConsole => _ttya;

        /// <inheritdoc/>
        System.Collections.Generic.IReadOnlyList<IMachineConsole> IConsoleHost.Consoles => _consoles;

        /// <summary>Keyboard / mouse SCC at 0x71000000 — channel A = kbd, channel B = mouse.</summary>
        public Z8530SCC SccKeyboard => _sccKeyboard;

        // ── IInputMachine ─────────────────────────────────────────────────
        // Host-key events from the SDL window are translated to UI-neutral
        // HostKey values by Sdl3KeyTranslation, then dispatched here when
        // boot.Session.Current is IInputMachine (retrocore-cli/Program.cs).
        // We map to a Sun Type-2/5 scan code via SunKeyboardMapper and
        // queue into SCC0 channel A — which is exactly where OpenBIOS
        // reads when input-device=keyboard (NVRAM env var seeded at boot).
        // No-op for unmapped HostKey values (mapper returns 0).

        /// <inheritdoc/>
        /// <remarks>
        /// A key already down sends nothing, so host auto-repeat of a held Shift does not reach
        /// the guest as more presses (see <see cref="SunKeyboardKeys"/>).
        /// </remarks>
        public void KeyDown(HostKey key)
        {
            if (_slavio != null)
            {
                _slavio.KeyDown(key);
                return;
            }
            _keys.Press(SunKeyboardMapper.MapHostKeyToSun(key));
        }

        /// <inheritdoc/>
        public void KeyUp(HostKey key)
        {
            if (_slavio != null)
            {
                _slavio.KeyUp(key);
                return;
            }
            _keys.Release(SunKeyboardMapper.MapHostKeyToSun(key));
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Types the Sun key for the character, with Shift held only when the Sun keyboard needs
        /// it and never pressed a second time while the user holds it (see
        /// <see cref="SunKeyboardKeys"/>). Receives live window text and <c>kb.queue</c> /
        /// <c>kb.paste</c> bytes.
        /// </remarks>
        public void TextInput(char c)
        {
            if (_slavio != null)
            {
                _slavio.TextInput(c);
                return;
            }
            byte code = SunKeyboardMapper.MapCharToSun(c, out bool needsShift);
            _keys.Type(code, needsShift);
        }

        /// <summary>
        /// Host mouse movement and buttons into the Sun mouse of the SPARCstation 10 and 20, on SCC0
        /// channel B. The OpenBIOS board has no mouse and does not offer this
        /// (<see cref="IPointerInputMachine"/> is on the two models).
        /// </summary>
        /// <param name="deltaX">
        /// Horizontal movement in host pixels; positive is right.
        /// </param>
        /// <param name="deltaY">
        /// Vertical movement in host pixels; positive is down.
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
            _slavio?.MoveThreeButtonPointer(deltaX, deltaY, button1, button2, button3);
        }

        /// <summary>
        /// Host mouse movement with two buttons; see <see cref="MoveThreeButtonPointer"/>.
        /// </summary>
        /// <param name="deltaX">
        /// Horizontal movement in host pixels; positive is right.
        /// </param>
        /// <param name="deltaY">
        /// Vertical movement in host pixels; positive is down.
        /// </param>
        /// <param name="button1">
        /// Left button held.
        /// </param>
        /// <param name="button2">
        /// Right button held.
        /// </param>
        public void MovePointer(int deltaX, int deltaY, bool button1, bool button2)
        {
            MoveThreeButtonPointer(deltaX, deltaY, button1, button2, false);
        }

        /// <summary>NCR 53C90 ESP board, or null on netboot/diskless construction.</summary>
        public SunESPBoard? EspBoard => _espBoard;

        /// <summary>AMD Am7990 LANCE Ethernet, or null when networking is disabled.</summary>
        public SunLance? Lance => _lance;

        /// <summary>Framebuffer chip (cgthree placeholder until SunTcx lands).</summary>
        public IChip? DisplayChip => _displayChip;

        /// <inheritdoc/>
        /// <remarks>
        /// The screen with the boot PROM's text. Null on an SS10 or SS20 with every slot empty: the host then
        /// shows no picture, and the text is on ttya.
        /// </remarks>
        public IDisplayChip Display => _sbus?.Screens!.First ?? (IDisplayChip)_displayChip!;

        /// <summary>
        /// The missing card ROM, without which the boot PROM uses ttya: the cgthree's on the OpenBIOS
        /// board, a screen card's on the SS10 and SS20.
        /// </summary>
        public override string? MissingScreenRom => _sbus?.Screens!.MissingProm ?? _missingScreenRom;

        /// <summary>Resolved variant configuration.</summary>
        public Sun4mMachineConfig Config => _config;

        /// <summary>
        /// Default ctor: builds the OpenBIOS board and loads OpenBIOS and the FCode ROM from
        /// <c>&lt;RetroCore home&gt;\Machines\Sun4m\</c>. This is the path
        /// the retrocore-cli host takes via <c>Activator.CreateInstance</c>.
        /// Tests that need explicit no-image construction use the
        /// <c>Sun4mMachine(string)</c> overload instead.
        /// </summary>
        public Sun4mMachine() : this(AutoResolveFromMyDocuments("openbios")) { }

        /// <summary>
        /// Builds the Sun-4m model <paramref name="variant"/> and loads its PROM and FCode ROMs from
        /// <c>&lt;RetroCore home&gt;\Machines\Sun4m\</c>, the same way the default constructor does for
        /// OpenBIOS. The per-model catalogue entries in Sun4mVariants.cs use it.
        /// </summary>
        /// <param name="variant">
        /// The model to build. Its PROM is the first file of its <see cref="Sun4mMachineConfig.PromFileNames"/> that exists.
        /// </param>
        /// <param name="mediaFolder">
        /// The machine's media folder, which holds the ROMs folder; null for the user's own.
        /// </param>
        protected Sun4mMachine(Sun4mMachineVariant variant, string? mediaFolder = null)
            : this(AutoResolveFromMyDocuments(Sun4mMachineConfig.ForVariant(variant).ConfigId, mediaFolder))
        {
            if (_sbus != null)
            {
                ReportCardProms(mediaFolder);
            }
        }

        // The screens of an SS10 or SS20, for the two models (IMultiDisplayMachine).
        private protected SunSbusScreenSlots Screens => _sbus!.Screens!;

        /// <summary>
        /// The DBRI and codec of a SPARCstation 10 or 20.
        /// </summary>
        private protected Sun4mDbriCard Sound => _sbus!.Dbri!;

        /// <summary>
        /// The DBRI on the board of a SPARCstation 10 or 20; null on the board for OpenBIOS.
        /// </summary>
        public SunDbri? Dbri => _sbus?.Dbri?.Dbri;

        /// <summary>
        /// Construct a Sun-4m machine for <c>openbios</c>, <c>ss10</c> or <c>ss20</c> with a
        /// 0xFF placeholder PROM and no FCode ROM. Tests + the
        /// <see cref="FromRomDirectory"/> fallback path use this overload —
        /// it does NOT auto-resolve from <c>MyDocuments</c>.
        /// </summary>
        public Sun4mMachine(string configId)
            : this(ConfigOf(configId), promImage: null)
        {
        }

        // Container threaded through the ctor chain when the caller wants
        // auto-resolution from the host's MyDocuments media root. PROM
        // image goes into the 1 MiB PROM window; cgthree FCode ROM lands
        // at PA 0x50000000 so SBus slot 3 probe gets a valid FCode start
        // byte (0xF1). Either may be empty -- the machine still
        // constructs, just without that image.
        // RomsRoot is the folder the PROM was looked for in when the machine found it by itself
        // (AutoResolveFromMyDocuments), and null when the caller handed the PROM in; only the
        // first kind gets a ROM report (PromSlotReport), so a missing required PROM shows the
        // host's missing-ROM notice.
        private readonly struct AutoResolved
        {
            public readonly Sun4mMachineConfig Config;
            public readonly byte[]? Prom;
            public readonly byte[]? Cg3Fcode;
            public readonly string? RomsRoot;
            public readonly string PromPath;

            public AutoResolved(Sun4mMachineConfig config, byte[]? prom, byte[]? cg3Fcode)
                : this(config, prom, cg3Fcode, null, string.Empty)
            {
            }

            public AutoResolved(Sun4mMachineConfig config, byte[]? prom, byte[]? cg3Fcode, string? romsRoot, string promPath)
            {
                Config = config; Prom = prom; Cg3Fcode = cg3Fcode; RomsRoot = romsRoot; PromPath = promPath;
            }

            // The model as the user starts it has the standard screen card (SS10 / SS20).
            public bool WithScreenCard => RomsRoot != null;
        }

        private Sun4mMachine(AutoResolved resolved)
            : this(resolved.Config, BuildBundle(resolved.Config, resolved.Prom, resolved.Cg3Fcode, resolved.WithScreenCard))
        {
            if (resolved.RomsRoot != null)
            {
                RomSlotResult prom = PromSlotReport(GetType(), resolved.Prom, resolved.PromPath, resolved.RomsRoot);
                SetRomReport(resolved.Config.Variant == Sun4mMachineVariant.OpenBios
                    ? new[] { prom, CardSlotReport(resolved.Cg3Fcode) }
                    : new[] { prom });
                _sbus?.FindCardProms(resolved.RomsRoot);
                if (resolved.Config.Variant == Sun4mMachineVariant.OpenBios && resolved.Cg3Fcode == null)
                {
                    _missingScreenRom = NoCardDriver;
                }
            }
        }

        /// <summary>
        /// Says how the PROM of a Sun-4m model was found, in the shape the host's ROM report takes:
        /// found, or missing with the files that were looked for and where.
        /// </summary>
        /// <remarks>
        /// Whether a missing PROM stops the machine comes from the model's <c>[MachineRom("prom")]</c>
        /// slot. The SPARCstation 10 and 20 have <c>Required = true</c> and no OpenBIOS in their
        /// file list (Ronny's decision of 2026-11-17: without the real Sun PROM they show the
        /// missing-ROM notice, never OpenBIOS). The OpenBIOS entry needs OpenBIOS.
        /// </remarks>
        /// <param name="machineType">
        /// The model's class, for its <c>[MachineRom("prom")]</c> slot.
        /// </param>
        /// <param name="prom">
        /// The PROM bytes that were found, or null when none were.
        /// </param>
        /// <param name="promPath">
        /// The file the PROM came from; empty when none was found.
        /// </param>
        /// <param name="romsRoot">
        /// The machine folder whose <c>ROMs</c> folder was searched.
        /// </param>
        /// <returns>
        /// The slot's result; critical (<see cref="RomSlotResult.IsCritical"/>) when the PROM is
        /// missing and the model's slot is required.
        /// </returns>
        public static RomSlotResult PromSlotReport(Type machineType, byte[]? prom, string promPath, string romsRoot)
        {
            if (machineType == null) throw new ArgumentNullException(nameof(machineType));
            MachineRomAttribute? slot = null;
            object[] attributes = machineType.GetCustomAttributes(typeof(MachineRomAttribute), inherit: false);
            for (int i = 0; i < attributes.Length; i++)
            {
                if (attributes[i] is MachineRomAttribute rom && string.Equals(rom.Slot, "prom", StringComparison.OrdinalIgnoreCase))
                {
                    slot = rom;
                    break;
                }
            }
            bool required = slot != null && slot.Required;
            string description = slot?.Description ?? "Sun-4m boot PROM.";
            if (prom != null && prom.Length > 0)
            {
                return new RomSlotResult("prom", RomSlotState.Resolved, required, description, promPath, prom, null, "loaded from " + promPath);
            }
            string files = slot == null ? string.Empty : string.Join(", ", slot.Files);
            return new RomSlotResult("prom", RomSlotState.Missing, required, description, null, Array.Empty<byte>(), null,
                "not found: looked for " + files + " in " + System.IO.Path.Combine(romsRoot ?? string.Empty, "ROMs") + ".");
        }

        // Says whether the ROM of the cgthree card was found.
        private static RomSlotResult CardSlotReport(byte[]? rom)
        {
            string description = MachineRomAttribute.Find(typeof(Sun4mMachine), CardSlot)!.Description;
            return rom != null
                ? new RomSlotResult(CardSlot, RomSlotState.Resolved, required: false, description, null, rom, null, "loaded")
                : new RomSlotResult(CardSlot, RomSlotState.Missing, required: false, description, null, Array.Empty<byte>(), null, NoCardDriver);
        }

        // The set-up of a configId this class builds; the other Sun-4m models have boards of their own.
        private static Sun4mMachineConfig ConfigOf(string configId)
        {
            Sun4mMachineConfig config = Sun4mMachineConfig.ForVariant(Sun4mMachineConfig.ParseConfigId(configId));
            string? board = config.Variant switch
            {
                Sun4mMachineVariant.SS5 => nameof(Sun4mSs5Machine),
                Sun4mMachineVariant.SS4 => nameof(Sun4mSS4Machine),
                Sun4mMachineVariant.LX => nameof(Sun4mLxMachine),
                Sun4mMachineVariant.Classic => nameof(Sun4mClassicMachine),
                _ => null,
            };
            if (board != null)
            {
                throw new ArgumentException($"The {config.DisplayName} is {board}, not {nameof(Sun4mMachine)}.", nameof(configId));
            }
            return config;
        }

        private static AutoResolved AutoResolveFromMyDocuments(string configId, string? mediaFolder = null)
        {
            Sun4mMachineConfig cfg = ConfigOf(configId);
            string root = mediaFolder ?? RetroCore.Abstractions.Paths.RetroCorePaths.GetMachineHome("Sun4m");

            byte[]? prom = null;
            string promPath = string.Empty;
            if (TryLoadPromImage(root, cfg, out byte[] img, out string foundPath) && img != null && img.Length > 0)
            {
                prom = img;
                promPath = foundPath;
            }

            byte[]? cg3 = null;
            if (MachineBase.TryLoadFirmwareByFilename(
                    typeof(Sun4mMachine),
                    root,
                    MachineRomAttribute.Find(typeof(Sun4mMachine), CardSlot)!.Files,
                    out byte[] cg3Bytes,
                    out _,
                    MachineMediaType.BIOS)
                && cg3Bytes != null && cg3Bytes.Length > 0)
            {
                cg3 = cg3Bytes;
            }
            return new AutoResolved(cfg, prom, cg3, root, promPath);
        }

        /// <summary>
        /// Construct a Sun-4m machine with a pre-loaded PROM image. Bytes
        /// from <paramref name="promImage"/> are copied into the PROM region
        /// at <c>0xFFD00000</c>; any tail beyond the supplied bytes stays
        /// at the silicon-default <c>0xFF</c>. Length-clipped to
        /// <see cref="Sun4mMachineConfig.PromSize"/> — supplying a small
        /// OpenBIOS for the 1 MiB region works (the remaining bytes stay
        /// 0xFF).
        /// </summary>
        /// <param name="configId">One of <c>openbios</c>, <c>ss10</c>, <c>ss20</c>.</param>
        /// <param name="promImage">PROM byte array. Pass an empty array to keep the placeholder.</param>
        public Sun4mMachine(string configId, byte[] promImage)
            : this(ConfigOf(configId), promImage)
        {
        }

        /// <summary>
        /// Construct a Sun-4m machine with a pre-loaded PROM image AND the cgthree FCode ROM, the
        /// same pair the default ctor finds on its own, but with the caller choosing the files.
        /// </summary>
        /// <param name="configId">One of <c>openbios</c>, <c>ss10</c>, <c>ss20</c>.</param>
        /// <param name="promImage">PROM byte array (raw image or ELF, as for the two-argument ctor).</param>
        /// <param name="cg3Fcode">The cgthree FCode ROM, or <c>null</c> for no framebuffer ROM (serial console only).</param>
        /// <remarks>
        /// For the OpenBIOS graphics tests, which say themselves which files they need.
        /// </remarks>
        public Sun4mMachine(string configId, byte[] promImage, byte[]? cg3Fcode)
            : this(new AutoResolved(
                ConfigOf(configId), promImage, cg3Fcode))
        {
        }

        private Sun4mMachine(Sun4mMachineConfig config, byte[]? promImage)
            : this(config, BuildBundle(config, promImage, cg3Fcode: null, withScreenCard: false))
        {
        }

        /// <summary>
        /// Try to load this variant's PROM image from <paramref name="romsRoot"/>.
        /// Walks <see cref="Sun4mMachineConfig.PromFileNames"/> in order;
        /// returns the first one that exists on disk. Delegates to the
        /// shared <see cref="MachineBase.TryLoadFirmwareByFilename"/>
        /// loader so the standard <c>[MediaDirectory(Firmware, "ROMs")]</c>
        /// subdir convention is honoured.
        /// </summary>
        /// <param name="romsRoot">Filesystem root the host has populated. Helper looks under <c>romsRoot/ROMs/</c>.</param>
        /// <param name="config">Variant config whose <see cref="Sun4mMachineConfig.PromFileNames"/> chain is probed.</param>
        /// <param name="image">Loaded bytes on success; empty array on failure.</param>
        /// <param name="resolvedPath">Full path of the file that was found; empty string on failure.</param>
        /// <returns><c>true</c> if a PROM file was found and read.</returns>
        public static bool TryLoadPromImage(
            string romsRoot,
            Sun4mMachineConfig config,
            out byte[] image,
            out string resolvedPath)
        {
            return MachineBase.TryLoadFirmwareByFilename(
                typeof(Sun4mMachine),
                romsRoot,
                config.PromFileNames,
                out image,
                out resolvedPath);
        }

        /// <summary>
        /// Construct a Sun-4m machine for <paramref name="configId"/>, looking
        /// up the PROM image in <paramref name="romsRoot"/> via the
        /// per-variant <see cref="Sun4mMachineConfig.PromFileNames"/> chain.
        /// If no PROM is found the machine still constructs with the
        /// <c>0xFF</c> placeholder; <paramref name="loadedPromPath"/>
        /// reports which file was used (empty when none).
        /// </summary>
        public static Sun4mMachine FromRomDirectory(string configId, string romsRoot, out string loadedPromPath)
        {
            Sun4mMachineConfig cfg = ConfigOf(configId);
            if (TryLoadPromImage(romsRoot, cfg, out byte[] image, out string path))
            {
                loadedPromPath = path;
                return new Sun4mMachine(configId, image);
            }
            loadedPromPath = string.Empty;
            return new Sun4mMachine(configId);
        }

        private Sun4mMachine(Sun4mMachineConfig config, Sun4mBootBundle bundle)
            : base(bundle.Bus, bundle.Cpu)
        {
            _config = config;
            _cpu = bundle.Cpu;
            _promData = bundle.PromData;
            _sccConsole = bundle.SccConsole;
            _sccKeyboard = bundle.SccKeyboard;
            _keys = new SunKeyboardKeys(_sccKeyboard);

            // Layer-2 console ports for the user-facing serial channels on
            // SCC1 (the kbd/mouse channels on SCC0 stay internal — they
            // carry binary scancodes, not human-readable text). PROM
            // banner + OpenBIOS prompt land on ttya; ttyb is the optional
            // modem port.
            //
            // Architecture: the Z8530ChannelConsole is the chip-side
            // adapter (pure bridge between Z8530 events and
            // IMachineConsole — no buffering). The TX history ring that lets
            // late-attaching renderers (typical for `console.show` after
            // `machine.start` on dual-surface machines) replay the boot log is
            // applied by MachineBase.WireConsoleActivity — ONE central place for
            // every IConsoleHost machine. History retention is a host concern;
            // it lives in Machines.Base, not in the machine and not in Chips.Zilog.
            _slavio = bundle.Slavio;
            _dma2 = bundle.Dma2;
            if (_slavio != null)
            {
                // SS10 / SS20: the SLAVIO part already has its ttya / ttyb on this SCC.
                _ttya = _slavio.Consoles[0];
                _ttyb = _slavio.Consoles[1];
            }
            else
            {
                _ttya = new Z8530ChannelConsole(_sccConsole, channelA: true, "ttya", ConsoleKind.Serial);
                _ttyb = new Z8530ChannelConsole(_sccConsole, channelA: false, "ttyb", ConsoleKind.Serial);
            }
            _consoles = new IMachineConsole[] { _ttya, _ttyb };
            // Both branches above make ttyb a Z8530ChannelConsole (the SLAVIO part builds one too).
            // A terminal on shared ttyb drives CTS and DCD: the SPARCstation 10 install manual,
            // Appendix E, joins pins 6 and 8 to the terminal's pin 20 and pin 5 to its pin 4. Taken
            // from the SPARCstation 10; NOT VERIFIED for the SPARCstation 4, 5, 20, LX and
            // SPARCclassic, whose own terminal cable documents were not found (2026-11-22).
            // A modem on ttyb: its carrier reaches CTS and DCD, the lines this machine wires (Nuget/TODO.md
            // item 18). PCLK is 4.9152 MHz: the 89C105's serial ports take PCLK as SERIAL_CLK / 4,
            // and SERIAL_CLK is 19.66 MHz (SPARCclassic Engine OEM Technical Manual Part Three, I/O
            // Chipset, 801-3137-10, April 1993, NCR89C105 chapter 6, "Serial Controller", by Table 6-17).
            _serialPrinters = new Z8530PrinterPorts(CharacterDevices, RetroCore.Adapters.Console.Zilog.Z8530PrinterHandshake.CtsAndDcd,
                new RetroCore.Adapters.Console.Zilog.Z8530ModemCable(
                    RetroCore.Adapters.Console.Zilog.Z8530ModemSignal.CarrierDetect, RetroCore.Adapters.Console.Zilog.Z8530ModemSignal.CarrierDetect,
                    4_915_200.0, 0, () => (DeviceScheduler ?? throw new InvalidOperationException("The machine has no scheduler yet, so the modem has no time.")).CurrentTime.Nanoseconds) { Network = base.Ethernet },
                (Z8530ChannelConsole)_ttyb);
            _printers = new Sun4mPrinterPorts(_serialPrinters, _dma2?.ParallelPrinter);
            _espBoard = bundle.Esp;
            if (_dma2 != null)
            {
                // SS10 / SS20: the DMA2 part registers the ESP as scsi0 with the shared slot.
                _dma2.RegisterScsiStorageSlot(this, _config.DisplayName,
                    "NCR 53C90 ESP SCSI controller (SBus slot 15); unit = target ID 0-6, 7 is the ESP");
                DebugBuses.Register("SCSI", BusKind.Scsi, _dma2.Esp.Bus);
            }
            else if (_espBoard != null)
            {
                _espBoard.ControllerId = Sun4mScsiControllerId;
                // Register the ESP board as a block-device controller — wires its
                // IStorageCallbackReceiver to MachineStorageManager (one backing
                // store), distributed to each SCSI target by (ControllerId, unit).
                AddController(Sun4mScsiControllerId, _espBoard);
                RegisterScsiStorageSlot();
                DebugBuses.Register("SCSI", BusKind.Scsi, _espBoard.Bus);   // discoverable by the bus-debug UI / tests
            }
            _lance = bundle.Lance;
            _displayChip = bundle.DisplayChip;
            _srmmu = bundle.Mmu;
            // SS10 / SS20 module: SuperSPARC without an external cache controller, so MCNTL.MB
            // reads 1 (MBus mode, Viking manual page 97). The MXCC of a SuperCache module is not
            // built: no MXCC document has been found.
            _superSparcMmu = IsSuperSparc(config) ? new SuperSparcMmu(_srmmu, mbusMode: true) : null;
            _superSparcCaches = IsSuperSparc(config) ? new SuperSparcCaches() : null;
            _superSparcStoreBuffer = IsSuperSparc(config) ? new SuperSparcStoreBuffer() : null;
            _superSparcCachePath = IsSuperSparc(config)
                ? new SuperSparcCachePath(_superSparcMmu!, _superSparcCaches!, ReadPhysicalSized, WritePhysicalSized)
                : null;
            if (_superSparcCachePath != null) MoveCacheLinesOverTheBus();
            _bridge = bundle.Bridge;
            _eccMemoryController = bundle.EccMemoryController;
            _eprom = bundle.Eprom;
            if (_eccMemoryController != null)
            {
                _eccMemoryController.InterruptChanged += _slavio!.SetMemoryError;
                bundle.Bridge!.InterruptChanged += _slavio.SetBridgeError;
            }
            _sx = bundle.Sx;
            _iommu = bundle.Iommu;
            _intCtl = bundle.IntCtl;
            _slavioTimer = bundle.SlavioTimer;
            _slavioMisc = bundle.SlavioMisc;
            // Bus-installed NVRAM came from BuildBundle (chip object + bus
            // mapping are the same singleton — installing here separately
            // would put the chip on the bus without seeding our blob, or
            // seed without installing, both of which mask the boot failure
            // mode we just fixed).
            _nvram = bundle.Nvram;

            // ── Chip event wiring (chips themselves were constructed in BuildBundle) ──

            // SLAVIO interrupt controller drives the SPARC IPL.
            if (IsSuperSparc(config))
            {
                _cpu.Fpu = SparcFpuModel.SuperSparc;
                _superSparcInterruptInput = new SuperSparcInterruptInput();
                _superSparcInterruptInput.LevelPresented += SetCpuInterruptLevel;
                _intCtl.OnIplChanged += ApplySuperSparcInterruptLevel;
            }
            else
            {
                _intCtl.OnIplChanged += SetCpuInterruptLevel;
            }

            if (_slavio == null)
            {
                // SLAVIO counter/timers. The processor counter is a per-CPU input
                // (level 14); the system counter is master source T, bit 19 (level 10).
                _slavioTimer.OnCpuTimerIrq += asserted => _intCtl.SetTimerIrq(asserted);
                _slavioTimer.OnSystemTimerIrq += asserted => _intCtl.SetIrq(IrqSystemTimer, asserted);
            }

            // Device interrupt lines into the SLAVIO master register. Bit numbers from
            // the NCR89C105 data sheet, Figure 6-11 (System Interrupt Pending Register).
            // On the SS10 / SS20 the SLAVIO and DMA2 parts wire their own (Sun4mDma2.Connect).
            if (bundle.Esp != null && _dma2 == null)
            {
                bundle.Esp.OnInterrupt += asserted => _intCtl.SetIrq(IrqScsi, asserted);
            }
            if (bundle.Lance != null)
            {
                if (_dma2 == null)
                {
                    bundle.Lance.OnInterrupt += asserted => _intCtl.SetIrq(IrqEthernet, asserted);
                }

                // Register the "le" LANCE with the machine's EthernetManager so its frames go over
                // whatever host network is attached (default: none, transmits dropped), the same as
                // the Sun-3. The adapter turns the chip's transmit event and receive queue into the
                // standard controller shape; the chip itself is untouched.
                Ethernet.Register(new RetroCore.Chips.Amd.Am7990EthernetController("le", bundle.Lance.Chip));
            }
            if (_slavio == null)
            {
                _sccKeyboard.OnInterruptChanged += asserted => _intCtl.SetIrq(IrqKeyboardMouse, asserted);
                _sccConsole.OnInterruptChanged += asserted => _intCtl.SetIrq(IrqSerial, asserted);

                // SLAVIO misc power-fail → IntCtl IRQ source 30 (IPL 15 NMI).
                _slavioMisc.OnPowerFailIrq += asserted => _intCtl.SetIrq(30, asserted);
            }
            else
            {
                // The SBus interrupt levels reach the SLAVIO interrupt controller as source bits 7
                // to 13 (NetBSD intreg.h SINTR_SBUS); the DMA2 parallel port pulls level 2, the
                // on-board DBRI level 5. The DBRI reads and writes memory as an SBus master through
                // the bridge's IOMMU.
                _sbus = bundle.Sbus!;
                _dma2!.Connect(_slavio, _sbus);
                _sbus.Connect(SuperSparcDvmaReadWord, SuperSparcDvmaWriteWord, ReadEmulatedNanoseconds);
                _dma2.ConnectDvma(SuperSparcDvmaReadByte, SuperSparcDvmaWriteByte, SuperSparcDvmaReadByte, SuperSparcDvmaWriteByte, SuperSparcDvmaReadByte);
                _bridge!.PhysicalRead = ReadPhysicalWordForIommu;
            }
            _slavioMisc.OnTerminalCountPulse += OnFloppyTerminalCount;
            if (IsSuperSparc(config))
            {
                _slavioMisc.OnSoftwareReset += OnSuperSparcSoftwareReset;
            }

            // ── fw_cfg firmware-config virtual device ───────────────────
            // OpenBIOS-sparc32 reads boot parameters here at startup (signature
            // probe + RAM size + machine ID). Without it OpenBIOS halts at
            // bad_conf (entry.S line 93). The values are the ones
            // the PROM expects for each variant.
            // fw_cfg machine_id is a SEPARATE enum from the IDPROM byte.
            // Machine ids the PROM dispatches on:
            //   ss5_id=32, vger_id=33, lx_id=34, ss4_id=35, scls_id=36, sbook_id=37
            //   ss10_id=64, ss20_id=65, ss600mp_id=66
            // OpenBIOS entry.S dispatches on these (>= 96 = ss1000, >= 64 = ss10,
            // < 32 = ss2). Sending the IDPROM byte (0x80) lands in the ss1000
            // arm and halts at bad_conf — fixed by sending the per-variant
            // small enum below.
            byte fwCfgMachineId = config.Variant switch
            {
                Sun4mMachineVariant.OpenBios => (byte)32,
                Sun4mMachineVariant.SS10 => (byte)64,
                Sun4mMachineVariant.SS20 => (byte)65,
                _ => (byte)32,
            };

            // BuildBundle already constructed the fw_cfg with base settings
            // (RamSize, MaxCpus, BootDevice) and wired it into the bus as
            // a Space(0xD) device. We only need to fill in the per-variant
            // MachineId here, since fwCfgMachineId depends on the variant
            // switch above.
            _fwCfg = bundle.FwCfg;
            _fwCfg.MachineId = fwCfgMachineId;

            // ── PSR IMPL / VERS field (parity-gap #2) ───────────────────
            // Each variant has a specific
            // iu_version that gets OR'd into the PSR's bits 31:24 on
            // every 'rd %psr'. OpenBIOS setup_cpu (openbios.c line 918)
            // reads PSR and dispatches to per-CPU init based on IMPL/VERS.
            // Wrong/zero value → unknown CPU → init loop.
            //
            //   Sun-4m variant    CPU type             iu_version    IMPL VERS
            //   ──────────────    ─────────────────    ──────────    ──── ────
            //   SS-5 / SS-4       Fujitsu-MB86904      0x04000000    0    4
            //   LX / Classic      TI-MicroSparc-I      0x41000000    4    1
            //   SS-10 / SS-20     TI SuperSPARC        0x40000000    4    0
            //
            // SuperSPARC: the Viking User Documentation (Sun 800-4510-02 rev 2.00) says in 4.4.3,
            // page 58: "The PSR.IMPL (implementation number) field of the PSR is always set to 0x4.
            // The PSR.VER (version number) field is set to 0x0." Its Table 4-1 (page 53) gives
            // "Ver=4, Impl=0" for the PSR after reset, the other way round. The real machines
            // agree with 4.4.3: the SS20 prtconf in the kernel.org prtconfs tree has
            // psr-implementation 4 and psr-version 0 on its TI,TMS390Z55 node, and a real SS10
            // under NetBSD 6.1.5 prints "TMS390Z50 v0 or TMS390Z55", the NetBSD cpu.c table entry
            // for PSR IMPL 4, VER 0. Pinned by Sun4mSs20SuperSparcBoardTests.Psr_IsImpl4Ver0.
            uint iuVersion = config.Variant switch
            {
                Sun4mMachineVariant.OpenBios => 0x04000000u,
                Sun4mMachineVariant.SS10 => 0x40000000u,
                Sun4mMachineVariant.SS20 => 0x40000000u,
                _ => 0x04000000u,
            };
            // CLEAR IMPL+VERS bits before applying — SPARCCpu's ctor seeds
            // PSR = 0x10000000 for CY7C601 (IMPL=1) but Sun-4m variants use
            // different IU versions. A bare |= would leave bit 28 set,
            // giving e.g. SS-5 a PSR of 0x14000000 instead of 0x04000000,
            // and OpenBIOS's id_cpu() halts with 'Unknown cpu (psr 14000000)'
            // because 0x14 isn't in sparc_defs[].
            _cpu.State.PSR = (_cpu.State.PSR & ~(CpuState.PSR_IMPL | CpuState.PSR_VER)) | iuVersion;

            // IOMMU page-table reader.
            _iommu.PhysicalReadUInt32 = pa => bundle.Bus.ReadMemory32(pa);

            // ESP DMA rerouted through the IOMMU. A failed translation is an SBus
            // error acknowledge to the DMA master (microSPARC Reference Guide
            // 4.0.6.1), so the board sets ERR_PEND and stops (NCR89C100 DMA2).
            if (bundle.Esp != null && _dma2 == null)
            {
                bundle.Esp.DmaRead = (uint pa, out byte value) =>
                {
                    if (_iommu.Translate(pa, isWrite: false, out uint translated))
                    {
                        value = bundle.Bus.ReadMemory(translated);
                        return true;
                    }
                    value = 0;
                    return false;
                };
                bundle.Esp.DmaWrite = (uint pa, byte value) =>
                {
                    if (!_iommu.Translate(pa, isWrite: true, out uint translated))
                    {
                        return false;
                    }
                    bundle.Bus.WriteMemory(translated, value);
                    return true;
                };
            }

            // SRMMU page-table reader + writer; plug into the CPU's Translator slot.
            _srmmu.PhysicalReadUInt32 = pa => bundle.Bus.ReadMemory32(pa);
            _srmmu.PhysicalPeekUInt32 = pa => bundle.Bus.ReadMemory32(pa, ReadFlags.Debugger);
            _srmmu.PhysicalWriteUInt32 = (pa, value) => bundle.Bus.WriteMemory32(pa, value);
            // PT-region snoop: every bus write that lands in a page our
            // SRMMU walker has read PT entries from invalidates the TLB.
            // Without this, OpenBIOS writes a new PTE to RAM and the
            // software TLB serves the stale translation, because real
            // SPARC silicon has hardware coherency between PT-page RAM
            // writes and the TLB. This is the fix that lets TlbEnabled=true
            // pass the boot-correctness test.
            // Not on the SS10 / SS20: the SuperSPARC's TLB does not hear of stores to the tables, and
            // software demaps the page (Viking manual 4.5.5, 4.11.4). A listener here would also
            // count as somebody who watches the bus, for as long as the machine runs.
            if (_superSparcMmu == null) bundle.Bus.MemoryAccessed += _srmmu.OnBusWrite;
            _cpu.State.Translator = _superSparcMmu != null ? _superSparcMmu : _srmmu;
            // The CPU's own MMU, on the chip list for the debugger.
            if (_superSparcMmu != null) bundle.Bus.RegisterChip(_superSparcMmu, _superSparcMmu.Name);
            else bundle.Bus.RegisterChip(_srmmu, _srmmu.Name);
            _cpu.State.PhysicalBus = bundle.Bus;

            if (_superSparcMmu != null)
            {
                // SS10 / SS20: the SuperSPARC alternate spaces (Viking manual Table 4-19), and a
                // loud stop on any physical address nothing is built at.
                _cpu.State.AsiRead = SuperSparcAsiRead;
                _cpu.State.AsiWrite = SuperSparcAsiWrite;
                // Every fetch, load and store in ASIs 8 to 0xB goes through the on-chip caches
                // (Viking manual Tables 4-6 and 4-7 decide whether it is cached).
                _cpu.State.MemoryPath = this;
                _cpu.State.FetchWindow = _superSparcCachePath!.FetchWindow;
                _cpu.State.DataWindow = _superSparcCachePath.DataWindow;
                // The CPU has what its JIT needs only now, so it looks at its options again.
                _cpu.Use(_cpu.Options);
                // Every one of the 16 spaces PA[35:32] can name: a space with nothing built in it
                // must not answer 0xFF either.
                for (int space = 0; space < 16; space++)
                {
                    bundle.Bus.GetSpace(space)!.UnmappedSizedHandler = OnSuperSparcUnmapped;
                    bundle.Bus.GetSpace(space)!.WrongWidthHandler = OnSuperSparcWrongWidth;
                }
            }
            else
            {
                // ── ASI control-space dispatcher ──────────────────────────────
                // SPARC v8 alt-space loads (LDA / LDUBA / STA / STBA...) consult
                // CpuState.AsiRead / AsiWrite. The dispatcher routes the MMU-
                // related ASIs to the SRMMU's control-register accessors and
                // bypass/data ASIs to the flat bus. Mirrors the Sun-4c pattern
                // in Sun4cMachine.
                _cpu.State.AsiRead = (uint addr, int asi, int sizeBytes) =>
                {
                    switch (asi)
                    {
                        case 0x04:                          // ASI_M_MMUREGS — MMU control registers
                            return _srmmu.ReadControlRegister(addr);
                        case 0x03:                          // ASI_M_FLUSH_PROBE — read = MMU probe
                                                            // Returns the page-table entry SPARC V8 Table H-4
                                                            // selects for the probe type in addr bits 11:8, or 0.
                            return _srmmu.Probe(addr);
                        case 0x20:                          // ASI_M_BYPASS — physical access
                            return sizeBytes switch
                            {
                                1 => bundle.Bus.ReadMemory(addr),
                                2 => bundle.Bus.ReadMemory16(addr),
                                4 => bundle.Bus.ReadMemory32(addr),
                                _ => 0u
                            };
                        case 0x2D:                          // fw_cfg virtual device
                                                            // PA 0x510 = selector register (write-only); reads return 0
                                                            // PA 0x512 = data register; sequential byte reads stream selected field
                            if (addr == 0x512) return _fwCfg.ReadDataByte();
                            return 0;
                        case 0x10:                          // ASI_M_FLUSH_PAGE — D-cache flush, read = no data
                        case 0x11:                          // ASI_M_FLUSH_SEG
                        case 0x12:                          // ASI_M_FLUSH_REGION
                        case 0x13:                          // ASI_M_FLUSH_CTX
                        case 0x14:                          // ASI_M_FLUSH_USER
                        case 0x18:                          // ASI_M_IFLUSH_PAGE
                            return 0;
                        default:
                            // Default supervisor / user data + instruction ASIs go
                            // through the bus. With Translator set, MemoryAccess
                            // already translates VA -> PA via the SRMMU walk.
                            return sizeBytes switch
                            {
                                1 => bundle.Bus.ReadMemory(addr),
                                2 => bundle.Bus.ReadMemory16(addr),
                                4 => bundle.Bus.ReadMemory32(addr),
                                _ => 0u
                            };
                    }
                };
                _cpu.State.AsiWrite = (uint addr, int asi, int sizeBytes, uint value) =>
                {
                    switch (asi)
                    {
                        case 0x04:                          // ASI_M_MMUREGS — MMU control registers
                            _srmmu.WriteControlRegister(addr, value);
                            return;
                        case 0x03:                          // ASI_M_FLUSH_PROBE — write = TLB flush
                                                            // Per pgtsrmmu.h srmmu_flush_*: the flush scope is
                                                            // encoded in bits 10:8 of the address argument:
                                                            //   0x400 (100) = whole TLB
                                                            //   0x300 (011) = context
                                                            //   0x200 (010) = region   (PGDIR-aligned VA in low bits)
                                                            //   0x100 (001) = segment  (PMD-aligned VA in low bits)
                                                            //   0x000 (000) = page     (PAGE-aligned VA in low bits)
                                                            // OpenBIOS issues these after every PTE modification
                                                            // in ofmem_arch_unmap_pages — without honouring them
                                                            // a software TLB returns stale translations.
                        {
                            uint flushType = (addr >> 8) & 0x7u;
                            switch (flushType)
                            {
                                case 0: _srmmu.Flush(FlushScope.ByVirtualAddress, 0, addr & 0xFFFFF000u); break;
                                case 1: _srmmu.Flush(FlushScope.ByVirtualAddress, 0, addr & 0xFFFC0000u); break;
                                case 2: _srmmu.Flush(FlushScope.ByVirtualAddress, 0, addr & 0xFF000000u); break;
                                case 3: _srmmu.Flush(FlushScope.All, 0, 0); break;
                                case 4: _srmmu.Flush(FlushScope.All, 0, 0); break;
                                default: _srmmu.Flush(FlushScope.All, 0, 0); break;
                            }
                        }
                        return;
                        case 0x20:                          // ASI_M_BYPASS — physical write
                            switch (sizeBytes)
                            {
                                case 1: bundle.Bus.WriteMemory(addr, (byte)value); break;
                                case 2: bundle.Bus.WriteMemory16(addr, (ushort)value); break;
                                case 4: bundle.Bus.WriteMemory32(addr, value); break;
                            }
                            return;
                        case 0x2D:                          // fw_cfg virtual device
                                                            // Halfword write to PA 0x510 sets the active selector.
                            if (addr == 0x510 && sizeBytes == 2) _fwCfg.WriteSelector((ushort)value);
                            return;
                        case 0x10:                          // ASI_M_FLUSH_PAGE — D-cache flush (no TLB effect)
                        case 0x11:                          // ASI_M_FLUSH_SEG
                        case 0x12:                          // ASI_M_FLUSH_REGION
                        case 0x13:                          // ASI_M_FLUSH_CTX
                        case 0x14:                          // ASI_M_FLUSH_USER
                        case 0x18:                          // ASI_M_IFLUSH_PAGE
                                                            // No D/I cache modelled — these are no-ops.
                            return;
                        default:
                            switch (sizeBytes)
                            {
                                case 1: bundle.Bus.WriteMemory(addr, (byte)value); break;
                                case 2: bundle.Bus.WriteMemory16(addr, (ushort)value); break;
                                case 4: bundle.Bus.WriteMemory32(addr, value); break;
                            }
                            return;
                    }
                };
            }

            // NVRAM seeding now lives in BuildBundle so the bus-installed
            // chip and the seeded blob are wired together at construction.
            // Reset() re-seeds via the same helper.

            // ── DeviceScheduler ─────────────────────────────────────────────
            // Time-driven chips (ESP SCSI state machine, SLAVIO timer, LANCE
            // ring-DMA) advance state on every Tick. Without scheduling them,
            // OpenBIOS's ESP SELECT spins forever waiting for the disconnect
            // timeout that the state machine never reaches.
            //
            // Pattern follows Sun3Machine.WireSchedulerAndInterrupts —
            // EnableDeviceScheduler at CPU clock, RegisterDeviceByFrequency
            // for each ticking chip, then ProcessTicks with the clocks of each
            // instruction from the Run loop (and from any external driver, e.g. the
            // histogram diagnostic test).
            // The host paces the machine by this clock; the [Machine] line gives one model's only.
            CpuClockHz = config.CpuClockHz;
            EnableDeviceScheduler(config.CpuClockHz);
            // Each chip ticks at its own clock: the Z8530s and the LANCE at the clock their
            // [Chip] attribute declares (the Sun wrapper declares none; it clocks the Am7990
            // inside it), the ESP board at the input clock it was built with. An earlier note
            // here said a drop from the CPU clock stopped OpenBIOS's console at PC=0x65E4 about
            // 600 M instructions in; that is checked by the OpenBIOS banner tests, and a failure
            // there is a timing defect to find, not a reason to tick at the CPU clock.
            if (_slavio != null)
            {
                // SS10 / SS20: each part schedules its own chips at their own clocks.
                RegisterDeviceByFrequency(_superSparcInterruptInput!, config.CpuClockHz, "SuperSPARC interrupt pins");
                _slavio.Schedule(this);
                _slavio.SetCounterReadSampleTime(SuperSparcCounterSampleTime);
                _dma2!.Schedule(this, config.SbusClockHz);
                _sbus!.FitScreenCards((SystemBus.SystemBus)Bus, SuperSparcSbusSpace);
                _sbus.Schedule(this);
            }
            else
            {
                if (bundle.Esp != null) RegisterDeviceByFrequency(bundle.Esp, bundle.Esp.ClockHz, "ESP SCSI board");
                if (bundle.Lance != null) RegisterDeviceByFrequency(bundle.Lance, ((IChip)bundle.Lance.Chip).GetChipMetadata()!.Frequency, "LANCE Ethernet");
                RegisterDeviceByFrequency(_sccConsole, ((IChip)_sccConsole).GetChipMetadata()!.Frequency, "Z8530 SCC1 console");
                RegisterDeviceByFrequency(_sccKeyboard, ((IChip)_sccKeyboard).GetChipMetadata()!.Frequency, "Z8530 SCC0 keyboard/mouse");
            }

            // cgthree ticks at its 66 Hz refresh rate — once per Tick() the
            // chip increments FrameCount, sets HasNewFrame, and signals
            // VSync. The Sdl3 host gates display updates on HasNewFrame, so
            // without this registration the SDL3 window never sees the
            // banner OpenBIOS paints into VRAM — even though the pixels are
            // there. Discovered via Sun4mDisplayDiagnosticTests.
            if (_displayChip is RetroCore.Abstractions.Scheduling.ISchedulableDevice fbSched)
            {
                RegisterDeviceByFrequency(fbSched, 66.0, "cgthree framebuffer (66 Hz refresh)");
            }
            // SLAVIO counter/timers count in 500 ns steps. Each Clock works out the
            // whole periods from the scheduler's emulated nanoseconds, so the call rate
            // only sets how promptly a limit match shows up, not how fast time runs.
            // One call per period (SlavioTimer.CountRateHz).
            if (_slavio == null)
            {
                RegisterDeviceByFrequency(_slavioTimer, SlavioTimer.CountRateHz, "SLAVIO counter/timers");
                // The MK48T08's counter chain moves once a second of emulated time.
                RegisterDeviceByFrequency(_nvram, Mostek48T02.UpdateRateHz, "MK48T08 time-of-day clock");
            }

            // ── Hard reset on construct ─────────────────────────────────
            // MachineSession.Attach calls Activator.CreateInstance but
            // does NOT call Reset() afterwards. Without an explicit Reset
            // call here, the SPARC starts at PC=0 (uninitialised) and
            // the retrocore-cli runs the CPU through RAM-full-of-zeros
            // forever — no PROM, no boot, no graphics. Calling Reset at
            // the end of construction is idempotent: each caller (tests,
            // session-attach, manual ctor users) gets a CPU pointed at
            // the PROM with PSR_ET=1 and TBR set, ready to fetch.
            //
            // SS10 / SS20: the MK48T08 is battery backed, so what the Sun PROM keeps in it (its
            // configuration area, from offset 0) is still there at the next power-on. Without
            // this every power-on started from an empty area, as a machine with a new battery
            // does, and the PROM said "Incorrect configuration checksum; Setting NVRAM parameters
            // to default values" every time; measured 2026-11-17 (Prom_NvramAcrossTwoBoots): a
            // second boot on the area the PROM wrote passes its check. One file per model, as the
            // models share the Sun4m folder. The OpenBIOS models get their layout seeded at every
            // reset (SeedNvram) and keep no file.
            if (IsSuperSparc(config))
            {
                _nvram.NvramId = config.ConfigId + "-mk48t08";
                RegisterNonVolatileMemory(_nvram);
                LoadNonVolatileMemory();
            }
            Reset();
        }

        private readonly struct Sun4mBootBundle
        {
            public readonly SystemBus.SystemBus Bus;
            public readonly SPARCCpu Cpu;
            public readonly byte[] PromData;
            public readonly Z8530SCC SccConsole;
            public readonly Z8530SCC SccKeyboard;
            public readonly SunESPBoard? Esp;
            public readonly SunLance? Lance;
            public readonly IChip? DisplayChip;
            public readonly Sun4mIommu Iommu;
            public readonly SlavioIntCtl IntCtl;
            public readonly SlavioTimer SlavioTimer;
            public readonly SlavioMisc SlavioMisc;
            public readonly Srmmu Mmu;
            public readonly Sun4mFwCfg FwCfg;
            public readonly Mostek48T08 Nvram;
            public readonly MbusSbusBridge? Bridge;
            public readonly Sun4mSlavio? Slavio;
            public readonly Sun4mDma2? Dma2;
            public readonly SunEccMemoryController? EccMemoryController;
            public readonly BytewideEprom? Eprom;
            public readonly SunSx? Sx;
            public readonly Sun4mSbus? Sbus;

            public Sun4mBootBundle(SystemBus.SystemBus bus, SPARCCpu cpu,
                                   byte[] promData,
                                   Z8530SCC sccConsole, Z8530SCC sccKeyboard,
                                   SunESPBoard? esp, SunLance? lance, IChip? displayChip,
                                   Sun4mIommu iommu, SlavioIntCtl intCtl,
                                   SlavioTimer slavioTimer, SlavioMisc slavioMisc, Srmmu mmu,
                                   Sun4mFwCfg fwCfg, Mostek48T08 nvram, MbusSbusBridge? bridge,
                                   Sun4mSlavio? slavio, Sun4mDma2? dma2,
                                   SunEccMemoryController? eccMemoryController, BytewideEprom? eprom, SunSx? sx, Sun4mSbus? sbus)
            {
                Sx = sx;
                Sbus = sbus;
                Bridge = bridge;
                EccMemoryController = eccMemoryController;
                Eprom = eprom;
                Slavio = slavio;
                Dma2 = dma2;
                Bus = bus;
                Cpu = cpu;
                PromData = promData;
                SccConsole = sccConsole;
                SccKeyboard = sccKeyboard;
                Esp = esp;
                Lance = lance;
                DisplayChip = displayChip;
                Iommu = iommu;
                IntCtl = intCtl;
                SlavioTimer = slavioTimer;
                SlavioMisc = slavioMisc;
                Mmu = mmu;
                FwCfg = fwCfg;
                Nvram = nvram;
            }
        }

        /// <summary>
        /// Compose the bus, CPU, RAM, PROM, and the chips we currently have
        /// ported. SLAVIO / IOMMU / SRMMU / TCX gaps are left as flat-bus RAM
        /// regions so the address map is reserved without rerouting needed
        /// later — only the device class changes when the chips land.
        /// </summary>
        // ── SCSI storage-slot registration ────────────────────────────────
        // The shared ScsiStorageSlot (Devices.SCSI) owns the per-target device type and drive
        // model (Sun3Disk by default), creates the SCSI device from the preset the model names,
        // and mounts media through the StorageManager. AutoMount discovery sees this slot through
        // [MediaDirectory(MachineMediaType.HardDisks, "HardDisks", ...)].
        private ScsiStorageSlot? _scsiSlot;

        private void RegisterScsiStorageSlot()
        {
            if (_espBoard == null) return;

            // Slot id matches the legacy Emulated.HW controller-id convention
            // (MachineSun3.cs:314 -- AddController("scsi0", ScsiBoard)) and
            // the NuGet storage.md convention "use scsi0 for the first SCSI
            // controller". The descriptor also carries the actual ESP chip
            // as Controller so machine.slots / GetController("scsi0") can
            // introspect the hardware behind the slot -- direct legacy
            // parity with MachineBase.GetController(controllerId).
            _scsiSlot = new ScsiStorageSlot(
                _espBoard,
                Sun4mScsiControllerId,
                _espBoard.MaxSCSIDevices,
                -1,
                "Sun4m",
                StorageManager.Mount,
                StorageManager.MountFromData,
                StorageManager.Unmount,
                defaultDiskModel: "Sun3Disk",
                defaultTapeModel: null,
                defaultCdromModel: null);
            Storage.RegisterSlot(
                _scsiSlot.Descriptor(
                    Sun4mScsiControllerId,
                    "NCR 53C90 ESP SCSI controller (sun4m); unit = target ID 0-6, 7 is the ESP"),
                mountHandler: _scsiSlot.MountStream,
                unmountHandler: _scsiSlot.Unmount,
                isMountedHandler: _scsiSlot.IsMounted,
                mountTypedFileHandler: _scsiSlot.MountFile,
                suggestDeviceTypeHandler: _scsiSlot.SuggestDeviceType,
                describeUnitHandler: _scsiSlot.Describe);
        }

        private static Sun4mBootBundle BuildBundle(Sun4mMachineConfig config, byte[]? promImage, byte[]? cg3Fcode, bool withScreenCard)
        {
            byte[] ramData = new byte[config.RamSizeBytes];
            bool superSparc = IsSuperSparc(config);

            byte[] promData = new byte[config.PromSize];
            for (int i = 0; i < promData.Length; i++) promData[i] = 0xFF;

            // Copy the supplied PROM bytes over the placeholder. Two paths:
            //
            //  1. If the bytes look like ELF (magic 0x7F 'E' 'L' 'F'), parse
            //     the program-header table and place each PT_LOAD segment at
            //     its physical address (paddr). The openbios-sparc32 image
            //     ships as an ELF32-BE-SPARC executable with a single PT_LOAD
            //     at paddr 0xFFD00000 — the loader skips the 0x78-byte ELF
            //     header and drops 0x5D2AC bytes of real PROM code at the
            //     expected address. BSS gap (memsz > filesz) is left at the
            //     0xFF placeholder fill, which the real chip would zero —
            //     close enough for boot; OS code zeroes its own BSS anyway.
            //
            //  2. Otherwise treat the bytes as a raw PROM image — length-
            //     clipped to the 1 MiB PROM window. This is the path real
            //     silicon dumps take (Sun-4c SS1+ PROM is raw 128 KB), and
            //     the path used in unit tests with hand-crafted byte arrays.
            //
            if (promImage != null && promImage.Length > 0)
            {
                if (ElfReader.IsElf(promImage))
                {
                    ElfReader.ElfInfo info = ElfReader.Parse(promImage);
                    for (int s = 0; s < info.LoadSegments.Count; s++)
                    {
                        ElfReader.LoadSegment seg = info.LoadSegments[s];
                        // PROM window starts at Sun4mPromBase (0xFFD00000) and
                        // covers config.PromSize bytes. Clip segments that
                        // land outside the window.
                        if (seg.PhysicalAddress < Sun4mPromBase) continue;
                        long offset = (long)seg.PhysicalAddress - Sun4mPromBase;
                        if (offset >= promData.Length) continue;
                        int copyLen = seg.Bytes.Length;
                        if (offset + copyLen > promData.Length)
                            copyLen = (int)(promData.Length - offset);
                        for (int i = 0; i < copyLen; i++)
                            promData[offset + i] = seg.Bytes[i];

                        // Zero-fill the BSS gap between filesz and memsz.
                        // Real silicon's PROM image would have BSS at 0x00
                        // because the linker / mkrom tooling pads with zero;
                        // OpenBIOS expects to find zeros there. We
                        // initialised promData to 0xFF (silicon erased-flash
                        // convention) which is wrong for BSS. Overwrite the
                        // gap with 0x00 so the OpenBIOS init code reads
                        // uninitialised globals as 0.
                        long bssStart = offset + copyLen;
                        long bssEnd = offset + (long)seg.MemorySize;
                        if (bssEnd > promData.Length) bssEnd = promData.Length;
                        for (long i = bssStart; i < bssEnd; i++)
                            promData[i] = 0x00;
                    }
                }
                else
                {
                    int copyLen = promImage.Length < promData.Length ? promImage.Length : promData.Length;
                    for (int i = 0; i < copyLen; i++) promData[i] = promImage[i];
                }
            }

            // SS10 / SS20: the SLAVIO part at the obio addresses and the DMA2 part in SBus slot
            // 15 (Sun4mSlavioAddresses.Ss10Ss20Obio, Sun4mDma2Addresses.Ss10Ss20SlotF). Their
            // chips are the ones this machine's fields hold.
            Sun4mSlavio? slavio = null;
            Sun4mDma2? dma2 = null;
            Sun4mSbus? sbus = null;
            if (superSparc)
            {
                slavio = new Sun4mSlavio(config.IdpromMachineType, Sun4mSlavioAddresses.Ss10Ss20Obio);
                dma2 = new Sun4mDma2(SuperSparcEspClockHz, Sun4mDma2Addresses.Ss10Ss20SlotF);

                // The SBus in PA space 0xE (Sun4mSbusLayout.SuperSparc) and the on-board DBRI, the
                // "SUNW,DBRIe" node of the real machines' prtconfs (kernel.org davem/prtconfs.git):
                // SS20 reg 0xE.00010000, slot 14 with its registers at slot + 0x10000; SS10 reg
                // 0xF.08010000, slot 15 at 0x08000000 + 0x10000. Both nodes say intr 0x39; the
                // DBRI pulls SBus level 5, as on the LX (Sun4mDbriCard). The SS20 PROM reads the DBRI's ID code
                // at slot 14 + 0x1000 (measured: its probe reads PA 0xE_E0001000), where the LX
                // has it too. The SS10 PROM's probe of the DBRI reads its first byte at slot 15 +
                // 0x08000000 (measured: PA 0xE_F8000000); that the ID code answers there is read
                // from the PROM, not from a board document.
                sbus = new Sun4mSbus(slavio, Sun4mSbusLayout.SuperSparc);
                sbus.DeclareScreenSlots(0, withScreenCard ? s_standardCards : s_noCards);
                if (config.Variant == Sun4mMachineVariant.SS20)
                {
                    sbus.Slot(SuperSparcDbriSlotSs20).Plug(new Sun4mDbriCard(sbus.Layout.SlotBase(SuperSparcDbriSlotSs20), "On-board DBRI"));
                }
                else
                {
                    sbus.Slot(SuperSparcDbriSlotSs10).Plug(new Sun4mDbriCard(sbus.Layout.SlotBase(SuperSparcDbriSlotSs10), SuperSparcDbriRegistersSs10, SuperSparcDbriIdCodeSs10, "On-board DBRI"));
                }
            }

            // ── SCCs ────────────────────────────────────────────────────
            Z8530SCC sccKeyboard;
            Z8530SCC sccConsole;
            if (slavio != null)
            {
                sccKeyboard = slavio.SccKeyboard;
                sccConsole = slavio.SccSerial;
            }
            else
            {
                sccKeyboard = new Z8530SCC("scc-keyboard", channelPin: 2, dataCommandPin: 1);
                sccKeyboard.SetAddressRange(Sun4mScc0Base, Sun4mScc0Base + 0x0F);
                sccConsole = new Z8530SCC("scc-console", channelPin: 2, dataCommandPin: 1);
                sccConsole.SetAddressRange(Sun4mScc1Base, Sun4mScc1Base + 0x0F);
            }

            // ── ESP SCSI ────────────────────────────────────────────────
            SunESPBoard esp = dma2 != null ? dma2.Esp : new SunESPBoard(Sun4mEspBase, 0x40, "esp", Sun4mDmaBase);

            // ── LANCE Ethernet ──────────────────────────────────────────
            // SunLance's flat-bus install pattern matches SunESP: register
            // window + DMA callbacks. The DMA path is the flat bus today
            // (IOMMU comes in Phase 3).
            SunLance lance = dma2 != null ? dma2.Lance : new SunLance(startAddress: Sun4mLanceBase, length: 0x20, name: "lance");

            // ── MK48T08 NVRAM + TOD clock (8 KB battery-backed) ─────────
            // Bus-installed BELOW alongside the other chips so OpenBIOS's
            // arch_nvram_get() at PA 0x71200000..0x71201FFF actually hits
            // our seeded blob. Without the install, OpenBIOS reads the
            // unmapped-region default — partition headers come back as
            // zeros, nvconf_init fails its checksum walk and prints
            // "nvram error detected, zapping pram", and the IDPROM hostid
            // bytes at +0x1FD8 read as 000.
            Mostek48T08 nvram = slavio != null ? slavio.Nvram : new Mostek48T08(startAddress: Sun4mNvramBase);
            // Default CHRP env vars seed OpenBIOS to use the SDL framebuffer
            // for output and the Sun Type-5 keyboard (SCC0 ch A) for input —
            // matching the real "graphics" Sun config. The host-side wiring
            // for both lives in this class: KeyDown/KeyUp queues scan codes
            // into _sccKeyboard, and IGraphicsMachine.GetDisplayBuffer feeds
            // the framebuffer surface. Override via 'machine.start sun4m
            // --args "input=ttya"' to switch to serial-console input
            // (handy for paste / scripted boots / headless).
            SeedNvram(nvram, config);

            // ── Framebuffer (TCX placeholder = cgthree) ─────────────────
            SunCgThree fb = new SunCgThree("cgthree-tcx-placeholder", OpenBiosWidth, OpenBiosHeight);
            // The cgthree board lays out as:
            //   addr + 0x000000   FCode ROM    (sysbus_mmio 0)
            //   addr + 0x400000   DAC / Bt458  (sysbus_mmio 1)
            //   addr + 0x800000   8-bit plane  (sysbus_mmio 2)
            // OpenBIOS's SBus probe reads the first byte at addr+0 to look
            // for an FCode start byte (0xF1). The layout has to match so
            // the cgthree FCode ROM works unchanged.
            fb.SetRegisterBaseAddress(Sun4mTcxBase + 0x00400000);
            fb.SetVramBaseAddress(Sun4mTcxBase + 0x00800000);

            // ── Chips that need bus-side adapters ───────────────────────
            // Constructed BEFORE the bus so their IMemoryDevice adapters
            // can install at their canonical OBIO addresses.
            Sun4mIommu iommu = new Sun4mIommu();
            SlavioIntCtl intCtl = slavio != null ? slavio.IntCtl : new SlavioIntCtl();
            SlavioTimer slavioTimer = slavio != null ? slavio.Timer : new SlavioTimer();
            SlavioMisc slavioMisc = slavio != null ? slavio.Misc : new SlavioMisc();
            Srmmu mmu = new Srmmu();

            // SLAVIO Misc has eight scattered single-byte/word register windows.
            // Each gets a tiny generic adapter bound to the matching accessor pair.
            SlavioMiscBusAdapter apcDev = new SlavioMiscBusAdapter("SLAVIO APC",
                Sun4mApcBase, 1, _ => slavioMisc.ReadApc(), (_, v) => slavioMisc.WriteApc(v),
                SlavioMiscBusAdapter.PowerDownRegion);
            SlavioMiscBusAdapter aux1Dev = new SlavioMiscBusAdapter("SLAVIO AUX1",
                Sun4mAux1Base, 1, _ => slavioMisc.ReadAux1(), (_, v) => slavioMisc.WriteAux1(v),
                SlavioMiscBusAdapter.Auxiliary1Region);
            SlavioMiscBusAdapter aux2Dev = new SlavioMiscBusAdapter("SLAVIO AUX2",
                Sun4mAux2Base, 1, _ => slavioMisc.ReadAux2(), (_, v) => slavioMisc.WriteAux2(v),
                SlavioMiscBusAdapter.Auxiliary2Region);
            SlavioMiscBusAdapter cfgDev = new SlavioMiscBusAdapter("SLAVIO CFG",
                Sun4mCfgBase, 1, _ => slavioMisc.ReadCfg(), (_, v) => slavioMisc.WriteCfg(v),
                SlavioMiscBusAdapter.ConfigurationRegion);
            SlavioMiscBusAdapter diagDev = new SlavioMiscBusAdapter("SLAVIO DIAG",
                Sun4mDiagBase, 1, _ => slavioMisc.ReadDiag(), (_, v) => slavioMisc.WriteDiag(v),
                SlavioMiscBusAdapter.DiagnosticMessageRegion);
            SlavioMiscBusAdapter mdmDev = new SlavioMiscBusAdapter("SLAVIO MDM",
                Sun4mMdmBase, 1, _ => slavioMisc.ReadMdm(), (_, v) => slavioMisc.WriteMdm(v),
                SlavioMiscBusAdapter.ModemRegion);
            // LED is 2 bytes — pass through both bytes as upper/lower halves.
            SlavioMiscBusAdapter ledDev = new SlavioMiscBusAdapter("SLAVIO LED",
                Sun4mLedBase, 2,
                off => (byte)((slavioMisc.ReadLed() >> (off == 0 ? 8 : 0)) & 0xFF),
                (off, v) =>
                {
                    ushort cur = slavioMisc.ReadLed();
                    slavioMisc.WriteLed(off == 0
                        ? (ushort)((v << 8) | (cur & 0xFF))
                        : (ushort)((cur & 0xFF00) | v));
                },
                SlavioMiscBusAdapter.DiagnosticLedsRegion);
            // SYSCTRL uses the buffered adapter because of clear-on-read.
            SlavioMiscSysCtrlBusAdapter sysCtrlDev = new SlavioMiscSysCtrlBusAdapter(slavioMisc, Sun4mSysCtrlBase);

            // SRMMU does NOT need a bus-mapped window — its registers are
            // reached via SPARC ASI 0x04 from the AsiRead/AsiWrite dispatcher
            // wired in the ctor.

            // ── Bus construction ────────────────────────────────────────
            uint ramEnd = config.RamSizeBytes - 1;
            uint promEnd = Sun4mPromBase + config.PromSize - 1;

            // Chip-device adapter instances. Cached as locals so both the
            // flat-bus surface (DMA + SRMMU page-walk path) and the space-
            // aware surface (post-MMU CPU access path) install the same
            // singletons — not duplicate state.
            Sun4mIommuBusAdapter iommuDev = new Sun4mIommuBusAdapter(iommu, Sun4mIommuBase);
            SlavioIntCtlCpuBusAdapter intCpuDev = new SlavioIntCtlCpuBusAdapter(intCtl, Sun4mSlavioIntCpuBase);
            SlavioIntCtlMasterBusAdapter intMasterDev = new SlavioIntCtlMasterBusAdapter(intCtl, Sun4mSlavioIntMasterBase);
            SlavioTimerBusAdapter timerCpu0Dev = new SlavioTimerBusAdapter(slavioTimer, channel: 1, Sun4mSlavioTimerCpu0Base);
            SlavioTimerBusAdapter timerSysDev = new SlavioTimerBusAdapter(slavioTimer, channel: 0, Sun4mSlavioTimerSysBase);

            MemoryBuilder mb = new MachineBuilder()
                .WithCpuType(CpuArchitecture.SPARC)
                .Memory()
                    .Ram(0x0000_0000, ramEnd, ramData, "Main RAM");
            // The flat surface is what the SRMMU table walk reads. On the SS10 / SS20 that is main
            // memory only; the SS5-map devices below are not on those boards.
            if (!superSparc)
            {
                mb
                    .ROM(Sun4mPromBase, promEnd, "Boot PROM").LoadArray(promData)
                    .Device(iommuDev, "IOMMU regs")
                    .Device(intCpuDev, "SLAVIO INTCTL CPU regs")
                    .Device(intMasterDev, "SLAVIO INTCTL master regs")
                    .Device(timerCpu0Dev, "SLAVIO Timer (CPU0)")
                    .Device(timerSysDev, "SLAVIO Timer (system)")
                    .Device(apcDev, "SLAVIO APC")
                    .Device(aux1Dev, "SLAVIO AUX1")
                    .Device(aux2Dev, "SLAVIO AUX2")
                    .Device(cfgDev, "SLAVIO CFG")
                    .Device(diagDev, "SLAVIO DIAG")
                    .Device(mdmDev, "SLAVIO MDM")
                    .Device(ledDev, "SLAVIO LED")
                    .Device(sysCtrlDev, "SLAVIO SYSCTRL")
                    .Chip(sccKeyboard, "SCC0 (keyboard/mouse)")
                    .Memory()
                    .Chip(sccConsole, "SCC1 (console)")
                    .Memory()
                    .Chip(esp, "ESP SCSI")
                    .Memory()
                    .Device(esp.DmaRegisters, "ESP DMA registers")
                    .Chip(fb, "cgthree (TCX placeholder)")
                    .Memory()
                    .Device(fb.Vram, "Framebuffer VRAM")
                    .Chip(nvram, "MK48T08 NVRAM + TOD")
                    .Memory();
            }

            // ── Space-aware surface (post-MMU PhysicalBus.ReadPhysical path) ────
            // Once SRMMU is enabled (entry.S line ~240), every CPU access
            // is routed through ReadPhysical(pa, space). The SRMMU walker
            // outputs space = PA bits 35:32 — 0 for OBMEM/OBIO, 0xD for
            // fw_cfg. The OBMEM bucket therefore needs every chip the
            // CPU touches AFTER the MMU is on — not just RAM/PROM. Without
            // this, e.g. arch_putchar writes to PA 0x71100000 (SCC) get
            // routed to space 0, find no device, and silently drop.
            //
            // DMA + SRMMU page-walk continue to use the flat-bus surface
            // above — they call bundle.Bus.ReadMemory32(pa) directly,
            // bypassing the space-aware path.
            uint topRamAddr = config.RamSizeBytes - 1;
            uint topPromAddr = Sun4mPromBase + config.PromSize - 1;
            MbusSbusBridge? bridge = null;
            SunEccMemoryController? eccMemoryController = null;
            BytewideEprom? eprom = null;
            SunSx? sx = null;
            if (superSparc)
            {
                // The IMPL and VER of the IOMMU control register (NetBSD iommu.c prints them as
                // "version VER/IMPL"; the OpenBoot iommu node holds them as "implementation" and
                // "version"):
                //  - SS10: IMPL 0, VER 3. The SS10 prtconf in the kernel.org prtconfs tree
                //    (git.kernel.org davem/prtconfs.git, file ss10, "SPARCstation 10 MP (4 X
                //    390Z55)": iommu implementation 0, version 3), and two real SS10 boot logs:
                //    NetBSD 1.2 on port-sparc, 31 January 1997 ("iommu0 at mainbus0 ioaddr
                //    0xe0000000: version 3/0"), and NetBSD 6.1.5 with OBP 2.12
                //    (vintagesoftwarefun.wordpress.com, 27 January 2015, "version 0x3/0x0").
                //  - SS20: IMPL 1, VER 1. The SS20 prtconf in the same tree (file ss20,
                //    "SPARCstation 20 (1 X 390Z55)": implementation 1, version 1), and a real SS20
                //    boot log with OBP 2.25 (NYC*BUG dmesgd entry 6966, NetBSD 9.3, "version
                //    0x1/0x1"). An earlier note here gave VER 3 from a 2010 log that could not be
                //    found again; both sources above say VER 1.
                // The PROM only branches on IMPL (PROM offset 0x26410: IMPL 0 takes the SS10 path).
                // Module ID 8: "cpu0 at mainbus0: mid 8" in the SS20 log, mid 8 in the prtconf.
                bridge = config.Variant == Sun4mMachineVariant.SS20
                    ? new MbusSbusBridge(iommuImplementation: 1, iommuVersion: 1, moduleId: 8)
                    : new MbusSbusBridge(iommuImplementation: 0, iommuVersion: 3, moduleId: 8);
                // SS10 / SS20: main memory from PA 0 (PA[35:32] = 0), and the boot PROM and the
                // SLAVIO devices in PA[35:32] = 0xF (addresses: see the SuperSparc* constants).
                // The SS5 OBIO map and the fw_cfg device are not on this board.
                //
                // Main memory is eight SIMM slots of 64 MB, slot n at n * 0x4000000, decoded by
                // the ECC memory controller (the PROM's probe at PROM offset 0x55E94 walks them
                // from 0x1C000000 down in 64 MB steps). Only 64 MB SIMMs are built, filled from
                // slot 0 up (CheckSuperSparcMemorySize); the slots above them are empty, and
                // so is the second window of every slot (0x80000000 + slot address, where a
                // VSIMM has its registers): no VSIMM is built. SunEccMemoryEmptySlots says what
                // an empty slot answers and where that comes from.
                CheckSuperSparcMemorySize(config);
                SpaceMemoryBuilder mainMemory = mb.Space(0, "Main memory")
                    .Ram(0x0000_0000u, topRamAddr, ramData, "Main RAM (space 0)");
                if (config.RamSizeBytes < SuperSparcSlotSpaceSize)
                {
                    mainMemory.Device(
                        new SunEccMemoryEmptySlots(config.RamSizeBytes, SuperSparcSlotSpaceSize - 1, "Empty SIMM slots"),
                        "Empty SIMM slots (space 0)");
                }
                mainMemory.Device(
                    new SunEccMemoryEmptySlots(SuperSparcSlotSecondWindow, SuperSparcSlotSecondWindow + SuperSparcSlotSpaceSize - 1, "SIMM slot second windows (no VSIMM)"),
                    "SIMM slot second windows, no VSIMM (space 0)");

                // The ECC memory controller: EMC on the SS10, SMC on the SS20 (the mc-type
                // property of the eccmemctl node in the real machines' prtconfs). IMPL 1 / 2,
                // VER 0 are NOT confirmed by a Sun document (SunEccMemoryController).
                eccMemoryController = config.Variant == Sun4mMachineVariant.SS20
                    ? new SunEccMemoryController(implementation: 2, version: 0)
                    : new SunEccMemoryController(implementation: 1, version: 0);
                SpaceMemoryBuilder obio = mb.Space(SuperSparcObioSpace, "OBIO (PA 0xF_xxxxxxxx)")
                    .Device(eprom = new BytewideEprom(SuperSparcPromBase, promData), "Boot PROM (PA 0xF_F0000000)")
                    .Device(new MbusSbusBridgeBusAdapter(bridge, SuperSparcBridgeBase), "MBus-to-SBus bridge (PA 0xF_E0000000)")
                    .Device(new SunEccMemoryControllerBusAdapter(eccMemoryController, SuperSparcEccBase), "ECC memory controller (PA 0xF_00000000)");
                // SS20: the SX pixel processor in the SMC, "SUNW,sx" at PA 0xF_80000000 in the real
                // SS20 prtconf. The SS10 prtconf has no SX node (its memory controller is the EMC).
                if (config.Variant == Sun4mMachineVariant.SS20)
                {
                    sx = new SunSx();
                    obio.Device(new SunSxBusAdapter(sx, SuperSparcSxBase), "SX (PA 0xF_80000000)");
                }
                // The SLAVIO part's registers and devices (Sun4mSlavioAddresses.Ss10Ss20Obio).
                slavio!.Install(obio, null);
                // The DMA2 part in SBus slot 15, PA 0xE_F0000000 (Sun4mDma2Addresses.Ss10Ss20SlotF),
                // and the slots' cards (the on-board DBRI).
                SpaceMemoryBuilder sbusSpace = mb.Space(SuperSparcSbusSpace, "SBus (PA 0xE_xxxxxxxx)");
                dma2!.Install(sbusSpace, null);
                sbus!.Install(sbusSpace);
            }
            else
            {
                mb.Space(0, "OBMEM")
                    .Ram(0x0000_0000u, topRamAddr, ramData, "Main RAM (space 0)")
                    .Rom(Sun4mPromBase, topPromAddr, promData, "PROM (space 0)")
                    .Device(iommuDev, "IOMMU regs (space 0)")
                    .Device(intCpuDev, "SLAVIO INTCTL CPU regs (space 0)")
                    .Device(intMasterDev, "SLAVIO INTCTL master regs (space 0)")
                    .Device(timerCpu0Dev, "SLAVIO Timer CPU0 (space 0)")
                    .Device(timerSysDev, "SLAVIO Timer system (space 0)")
                    .Device(apcDev, "SLAVIO APC (space 0)")
                    .Device(aux1Dev, "SLAVIO AUX1 (space 0)")
                    .Device(aux2Dev, "SLAVIO AUX2 (space 0)")
                    .Device(cfgDev, "SLAVIO CFG (space 0)")
                    .Device(diagDev, "SLAVIO DIAG (space 0)")
                    .Device(mdmDev, "SLAVIO MDM (space 0)")
                    .Device(ledDev, "SLAVIO LED (space 0)")
                    .Device(sysCtrlDev, "SLAVIO SYSCTRL (space 0)")
                    .Chip(sccKeyboard, "SCC0 keyboard/mouse (space 0)")
                    .Chip(sccConsole, "SCC1 console (space 0)")
                    .Chip(esp, "ESP SCSI (space 0)")
                    .Device(esp.DmaRegisters, "ESP DMA registers (space 0)")
                    .Chip(fb, "cgthree (space 0)")
                    .Device(fb.Vram, "Framebuffer VRAM (space 0)")
                    .Chip(nvram, "MK48T08 NVRAM + TOD (space 0)");
            }

            // ── fw_cfg at PA 0xD0000_0510 ─────────────────────────────────
            // SRMMU's 36-bit PA upper nibble (bits 35:32) = 0xD, encoded
            // into `space` by Srmmu.Translate. OpenBIOS arch_init reaches
            // here via ofmem_map_io(0xD00000510) which sets up an SRMMU
            // PTE whose page-frame number carries the 0xD prefix. Without
            // this Space(0xD) bucket, the C-side fw_cfg accesses miss the
            // device and arch_init freezes on FW_CFG_ID != 1.
            // (entry.S uses explicit ASI 0x2D and is handled by the
            // AsiRead / AsiWrite dispatcher above, not by this adapter.)
            // Construct fw_cfg here so the bus adapter can be installed
            // BEFORE the bus is built. Per-variant machine_id field is set
            // in the ctor body after BuildBundle returns.
            // The size in fw_cfg MUST be the size of the SunCgThree built above: OpenBIOS reads
            // it and draws lines of that length. With a different one every line wraps in the
            // middle of the screen.
            Sun4mFwCfg fwCfg = new Sun4mFwCfg
            {
                RamSize = config.RamSizeBytes,
                NumCpus = 1,
                MaxCpus = (ushort)config.MaxCpus,
                BootDevice = (byte)'c',
                // FCode-compatible dimensions. The shipped cgthree FCode ROM
                // hard-codes /cg3-off-fb = 0xC0000 (= 1024*768) in
                // openbios/drivers/cgthree.fs:82 — meaning it only
                // `map-in`s 0xC0000 bytes of VRAM regardless of what we
                // tell it via fw_cfg. setup_video later overrides
                // video.w/h/rb from FW_CFG_SUN4M_*. If we feed a width/
                // height whose product exceeds 0xC0000, video_fill_rect
                // walks PAST the mapped VRAM window into unmapped VAs
                // -> SRMMU L3-PTE-invalid fault -> handle_dfault -> bug
                // -> halt at PC 0xFFD0C5B8 / FAV 0xFFEC4000 (which is
                // exactly the 'first row past 0xC0000' offset). Must
                // stay 1024x768x8 = 0xC0000 to fit inside the FCode-
                // sized mapping.
                GraphicWidth = OpenBiosWidth,    // FCode-mapped VRAM = 1024*768*1B = 0xC0000
                GraphicHeight = OpenBiosHeight,
                GraphicDepth = 8,       // 8-bit indexed colour (Bt458 CMAP)
            };
            if (!superSparc)
            {
                Sun4mFwCfgBusAdapter fwCfgAdapter = new Sun4mFwCfgBusAdapter(fwCfg);
                mb.Space(0xD, "FW_CFG").Device(fwCfgAdapter, "fw_cfg @ PA 0xD0000_0510");
            }

            // ── cgthree FCode ROM at PA 0x50000000 (= SBus slot 3 base) ────
            // OpenBIOS's SBus probe reads byte 0 here looking for an FCode
            // start byte (0xF1). If our caller supplied the cgthree FCode ROM
            // we install it as ROM in BOTH the flat-bus surface (so any
            // ALT-space read sees it) and Space(0) (so the post-MMU CPU
            // path resolves it). Without the file, no FCode is installed
            // and OpenBIOS falls back to nographic mode -> ttya, which is
            // the boot path the serial-mode unit tests rely on.
            //
            // The ROM region is padded out to a full 16 KB so even FCode
            // programs that walk past the binary's actual length see a
            // well-defined 0xFF tail.
            if (!superSparc && cg3Fcode != null && cg3Fcode.Length > 0)
            {
                const int FcodeRegionSize = 0x4000;   // 16 KB — comfortably larger than the cgthree FCode ROM (850 B)
                byte[] fcodeRom = new byte[FcodeRegionSize];
                for (int i = 0; i < fcodeRom.Length; i++) fcodeRom[i] = 0xFF;
                int copyLen = cg3Fcode.Length < FcodeRegionSize ? cg3Fcode.Length : FcodeRegionSize;
                Array.Copy(cg3Fcode, 0, fcodeRom, 0, copyLen);

                mb.ROM(Sun4mTcxBase, Sun4mTcxBase + FcodeRegionSize - 1, "cgthree FCode ROM (flat-bus)")
                  .LoadArray(fcodeRom);
                mb.Space(0, "OBMEM")
                  .Rom(Sun4mTcxBase, Sun4mTcxBase + FcodeRegionSize - 1, fcodeRom, "cgthree FCode ROM (space 0)");
            }

            SystemBus.SystemBus bus = mb.Build();
            dma2?.RegisterForDiscovery(bus);

            // ESP DMA is rerouted through the IOMMU in the ctor (after the
            // CPU is constructed); BuildBundle leaves DmaRead/Write null
            // for the ctor to populate.

            // microSPARC II / SuperSPARC are SPARC v8 → CY7C601 dispatch level
            // for now; a SuperSPARC-specific CpuLevel can land later if the
            // perf / instruction set diverge enough to matter.
            SPARCCpu cpu = new SPARCCpu(bus, CpuLevel.CY7C601);

            return new Sun4mBootBundle(bus, cpu, promData, sccConsole, sccKeyboard,
                                       esp, lance, fb, iommu, intCtl, slavioTimer, slavioMisc, mmu, fwCfg, nvram, bridge,
                                       slavio, dma2, eccMemoryController, eprom, sx, sbus);
        }

        // Resets every chip but the CPU and the MMU, seeds the NVRAM and stops the machine.
        private void ResetChips()
        {
            ResetChipState();
            EnterStopped();
        }

        // Resets every chip but the CPU and the MMU and seeds the NVRAM.
        private void ResetChipState()
        {
            _iommu.Reset();
            _fwCfg.Reset();
            _keys.Clear();
            if (_slavio != null)
            {
                // SS10 / SS20: each part resets its own chips.
                _slavio.Reset();
                _dma2!.Reset();
                _sbus!.Reset();
                _superSparcInterruptInput!.Reset();
            }
            else
            {
                _intCtl.Reset();
                _slavioTimer.Reset();
                _slavioMisc.Reset();
                _nvram.Reset();
                _sccConsole.Reset();
                _sccKeyboard.Reset();
                _espBoard?.Reset();
                _lance?.Reset();
            }
            _displayChip?.Reset();
            if (_displayChip is SunCgThree cgThree)
            {
                // After a reset the picture is off. Sun's own card ROM turns it on; the card driver
                // of OpenBIOS writes only the colours, so this board starts with the picture on.
                const SunS4VideoControlBits PictureOn = SunS4VideoControlBits.VideoEnable | SunS4VideoControlBits.TimingEnable;
                cgThree.WriteByte(cgThree.StartAddress + (uint)SunCgThreeRegister.MasterControl, (byte)PictureOn);
            }

            SeedNvram(_nvram, _config);
        }

        // True for the SuperSPARC models, the SPARCstation 10 and 20.
        // SS10 / SS20: only 64 MB SIMMs are built, so the memory size must be 1 to 8 of them. The
        // PROM's sizing code (PROM offset 0x55F90) also tells 16 MB SIMMs (repeating every 16 MB
        // in the slot) and 32 MB SIMMs (16 MB at the slot address and 16 MB at +32 MB, as the
        // 32 MB SS20 in the kernel.org prtconfs shows) apart; those are not built.
        private static void CheckSuperSparcMemorySize(Sun4mMachineConfig config)
        {
            uint size = config.RamSizeBytes;
            if (size == 0 || size > SuperSparcSlotSpaceSize || (size % SuperSparcSlotSize) != 0)
            {
                throw new NotSupportedException(
                    $"{config.ConfigId}: {size / (1024 * 1024)} MB of memory; only 64 MB SIMMs are built, so the size must be 64 to 512 MB in 64 MB steps (16 MB and 32 MB SIMMs are not built).");
            }
        }

        private static bool IsSuperSparc(Sun4mMachineConfig config)
        {
            return config.Variant == Sun4mMachineVariant.SS10 || config.Variant == Sun4mMachineVariant.SS20;
        }

        // OpenBIOS gets its CHRP layout; a real Sun PROM (SS10 / SS20) gets an empty NVRAM with
        // only the IDPROM at 0x1FD8, as on the LX and the SS5 (Sun4mSlavio.IdpromOffset).
        private static void SeedNvram(Mostek48T08 nvram, Sun4mMachineConfig config)
        {
            if (!IsSuperSparc(config))
            {
                Sun4mNvramLayout.Seed(nvram.NvramData, config.IdpromMachineType, envVars: DefaultNvramEnvVars);
                return;
            }
            byte[] idprom = SunIdpromBlob.Format(config.IdpromMachineType);
            Array.Copy(idprom, 0, nvram.NvramData, NvramIdpromOffset, idprom.Length);
        }

        // SS10 / SS20 alternate space loads, Viking manual Table 4-19 (page 134). An access the table
        // does not allow traps, as on the processor. A space the processor has and this model does
        // not, or has only in part, never stops the machine: the load gives 0 and the log says so.
        private uint SuperSparcAsiRead(uint address, int asi, int sizeBytes)
        {
            if (IsSuperSparcMemoryAsi(asi))
            {
                return SuperSparcAsiReadCore(address, asi, sizeBytes);
            }
            if (!IsSuperSparcAsiAccessAllowed(asi, sizeBytes, isStore: false))
            {
                TakeControlSpaceError(address, asi, isStore: false);
                return 0;
            }
            try
            {
                return SuperSparcAsiReadCore(address, asi, sizeBytes);
            }
            catch (NotSupportedException e)
            {
                LogNotBuilt(asi, isStore: false, e.Message + " The load gives 0.");
                return 0;
            }
        }

        private uint SuperSparcAsiReadCore(uint address, int asi, int sizeBytes)
        {
            SuperSparcMmu mmu = _superSparcMmu!;
            if (asi >= 0x20 && asi <= 0x2F)
            {
                // MMU bypass (4.11.8, page 94): PA[35:32] = ASI[3:0], PA[31:0] = VA[31:0]; a
                // normal load otherwise, cached when MCNTL.AC and DE say so (4.5.3, page 62).
                if (!_superSparcCachePath!.TryReadPhysical(address, asi & 0xF, sizeBytes, out uint data))
                {
                    _cpu.SignalAccessError();
                }
                return data;
            }
            switch (asi)
            {
                case 0x03:
                    // Reference MMU probe (4.11.7); types 5 to 7 trap (page 92).
                    if (!mmu.TryProbe(address, out uint entry))
                    {
                        _cpu.SignalAccessError();
                    }
                    return entry;
                case 0x04:
                    return mmu.ReadRegister(address);
                case 0x06:
                    // TLB diagnostics (4.11.12, pages 106-109).
                    if (!mmu.TryReadTlb(address, out uint field))
                    {
                        TakeControlSpaceError(address, asi, isStore: false);
                    }
                    return field;
                case 0x08:
                case 0x09:
                case 0x0A:
                case 0x0B:
                    return ReadTranslated(address, asi, sizeBytes);
                case 0x0C:
                    // Instruction cache tags (4.7.6.2, pages 72-73).
                    return _superSparcCaches!.ReadInstructionTag(address);
                case 0x0D:
                    // Instruction cache data (4.7.6.3, pages 73-74).
                    return _superSparcCaches!.ReadInstructionData(address);
                case 0x0E:
                    // Data cache tags (4.8.6.2, pages 78-79).
                    return _superSparcCaches!.ReadDataTag(address);
                case 0x0F:
                    // Data cache data (4.8.6.3, page 79).
                    return _superSparcCaches!.ReadDataData(address);
                case 0x30:
                    // Store buffer tags (4.12.7, pages 111-112).
                    return _superSparcStoreBuffer!.ReadTag(address);
                case 0x31:
                    // Store buffer data (4.12.8, page 112).
                    return _superSparcStoreBuffer!.ReadData(address);
                case 0x32:
                    // Store buffer control (4.12.9, page 113); SE shows MCNTL.SB.
                    return _superSparcStoreBuffer!.ReadControl(mmu.StoreBufferEnabled, _cpu.DataStoreErrorPending);
                case 0x38:
                    return mmu.ReadBreakpointRegister(address);
                case 0x39:
                    // Built-in self test (4.3.5.5, page 56).
                    if (!mmu.TryReadSelfTest(address, out uint selfTest))
                    {
                        TakeControlSpaceError(address, asi, isStore: false);
                        return 0;
                    }
                    return selfTest;
                case 0x4C:
                    // ACTION register (4.14.4.5, page 129).
                    return mmu.ReadActionRegister();
                default:
                    throw new NotSupportedException(
                        $"SuperSPARC: a {sizeBytes}-byte load from ASI 0x{asi:X2} address 0x{address:X8} at PC 0x{_cpu.State.PC:X8}; that ASI is not built (Viking manual Table 4-19).");
            }
        }

        // SS10 / SS20 alternate space stores, by the same rules as the loads.
        private void SuperSparcAsiWrite(uint address, int asi, int sizeBytes, uint value)
        {
            if (IsSuperSparcMemoryAsi(asi))
            {
                SuperSparcAsiWriteCore(address, asi, sizeBytes, value);
                return;
            }
            if (!IsSuperSparcAsiAccessAllowed(asi, sizeBytes, isStore: true))
            {
                TakeControlSpaceError(address, asi, isStore: true);
                return;
            }
            try
            {
                SuperSparcAsiWriteCore(address, asi, sizeBytes, value);
            }
            catch (NotSupportedException e)
            {
                LogNotBuilt(asi, isStore: true, e.Message + " The store does nothing.");
            }
        }

        private void SuperSparcAsiWriteCore(uint address, int asi, int sizeBytes, uint value)
        {
            SuperSparcMmu mmu = _superSparcMmu!;
            if (asi >= 0x20 && asi <= 0x2F)
            {
                if (!_superSparcCachePath!.TryWritePhysical(address, asi & 0xF, sizeBytes, value))
                {
                    _cpu.SignalAccessError();
                }
                return;
            }
            switch (asi)
            {
                case 0x03:
                    // MMU demap (4.11.7.2, pages 92-93), the store's data ignored. The manual gives no
                    // behaviour for the reserved types 5 to 7.
                    if (!mmu.Demap(address))
                    {
                        throw new NotSupportedException(
                            $"SuperSPARC: a demap of a reserved type (ASI 3 address 0x{address:X8}) at PC 0x{_cpu.State.PC:X8}; the manual (4.11.7.2) gives no behaviour for it.");
                    }
                    return;
                case 0x04:
                    mmu.WriteRegister(address, value);
                    if (((address >> 8) & 0x1F) == 0)
                    {
                        OnSuperSparcControlWritten(mmu);
                    }
                    return;
                case 0x06:
                    // TLB diagnostics (4.11.12, pages 106-109).
                    if (!mmu.TryWriteTlb(address, value))
                    {
                        TakeControlSpaceError(address, asi, isStore: true);
                    }
                    return;
                case 0x08:
                case 0x09:
                case 0x0A:
                case 0x0B:
                    WriteTranslated(address, asi, sizeBytes, value);
                    return;
                case 0x0C:
                    // Instruction cache tags (4.7.6.2, pages 72-73).
                    _superSparcCaches!.WriteInstructionTag(address, value);
                    return;
                case 0x0D:
                    // Instruction cache data (4.7.6.3, pages 73-74).
                    _superSparcCaches!.WriteInstructionData(address, value);
                    return;
                case 0x0E:
                    // Data cache tags (4.8.6.2, pages 78-79).
                    _superSparcCaches!.WriteDataTag(address, value);
                    return;
                case 0x0F:
                    // Data cache data (4.8.6.3, page 79).
                    _superSparcCaches!.WriteDataData(address, value);
                    return;
                case 0x30:
                    // Store buffer tags (4.12.7, pages 111-112).
                    _superSparcStoreBuffer!.WriteTag(address, value);
                    return;
                case 0x31:
                    // Store buffer data (4.12.8, page 112).
                    _superSparcStoreBuffer!.WriteData(address, value);
                    return;
                case 0x32:
                    // Store buffer control (4.12.9, page 113).
                    _superSparcStoreBuffer!.WriteControl(value);
                    return;
                case 0x36:
                    // Instruction cache flash clear (4.7.6.1, page 72): a word store, its data
                    // ignored; address bit 31 = 0 clears every valid and MRU bit, 1 every lock bit.
                    _superSparcCaches!.FlashClearInstruction(address);
                    return;
                case 0x37:
                    // Data cache flash clear (4.8.6.1, pages 77-78), the same two types.
                    _superSparcCaches!.FlashClearData(address);
                    return;
                case 0x38:
                    mmu.WriteBreakpointRegister(address, value);
                    return;
                case 0x39:
                    // Built-in self test (4.3.5.4, page 56). It ends with an internal reset of the
                    // processor, done once this store has finished (Step). How long the test takes
                    // is not known; it takes no time here.
                    if (!mmu.TryRunSelfTest(address))
                    {
                        TakeControlSpaceError(address, asi, isStore: true);
                        return;
                    }
                    _selfTestResetPending = true;
                    _softwareResetPending = true;
                    return;
                case 0x4C:
                    // ACTION register (4.14.4.5, page 129).
                    mmu.WriteActionRegister(value);
                    return;
                default:
                    throw new NotSupportedException(
                        $"SuperSPARC: a {sizeBytes}-byte store of 0x{value:X8} to ASI 0x{asi:X2} address 0x{address:X8} at PC 0x{_cpu.State.PC:X8}; that ASI is not built (Viking manual Table 4-19).");
            }
        }

        // ASIs 8 to 0xB and 0x20 to 0x2F: ordinary memory accesses (4.5.3, page 62).
        private static bool IsSuperSparcMemoryAsi(int asi)
        {
            return (asi >= 0x08 && asi <= 0x0B) || (asi >= 0x20 && asi <= 0x2F);
        }

        // Table 4-19 (page 134): which spaces exist, whether they take loads and stores, and of what
        // size. An atomic instruction is allowed on memory only (page 135). The processor hands an
        // LDDA or STDA over as two words, so the size of a doubleword is read from the instruction:
        // op3 0x13 (LDDA), 0x17 (STDA), 0x1D (LDSTUBA), 0x1F (SWAPA).
        // ASI 2 goes to the external cache controller. These boards have none, so nothing answers it,
        // and a bus error on ASI 2 is a control space error (page 102).
        private bool IsSuperSparcAsiAccessAllowed(int asi, int sizeBytes, bool isStore)
        {
            uint op3 = (_cpu.State.IR >> 19) & 0x3F;
            if (op3 == 0x1D || op3 == 0x1F)
            {
                return false;
            }
            bool isDouble = op3 == 0x13 || op3 == 0x17;
            bool isWord = sizeBytes == 4 && !isDouble;
            switch (asi)
            {
                case 0x03:
                case 0x04:
                case 0x06:
                case 0x32:
                case 0x39:
                case 0x40:
                case 0x41:
                case 0x46:
                case 0x47:
                case 0x48:
                case 0x49:
                case 0x4A:
                case 0x4B:
                case 0x4C:
                    return isWord;
                case 0x36:
                case 0x37:
                case 0x44:
                    return isWord && isStore;
                case 0x0C:
                case 0x0D:
                case 0x0E:
                case 0x0F:
                case 0x30:
                case 0x31:
                case 0x38:
                    return isDouble;
                default:
                    return false;
            }
        }

        // An access the processor does not allow: data_access_exception with MFSR.CS set (4.11.11.3,
        // page 100).
        private void TakeControlSpaceError(uint address, int asi, bool isStore)
        {
            _superSparcMmu!.RecordControlSpaceError(address, asi, isStore);
            _cpu.SignalAccessError();
        }

        // Once for each space and direction: a self test can come here thousands of times.
        private void LogNotBuilt(int asi, bool isStore, string message)
        {
            int index = (asi * 2) + (isStore ? 1 : 0);
            if (_notBuiltLogged[index])
            {
                return;
            }
            _notBuiltLogged[index] = true;
            Logger.Log("[" + _config.ConfigId + "] " + message, Logger.LogLevel.Warning);
        }

        // After a store to MCNTL: the store buffer learns SB. IE and DE turn the caches on
        // (Viking manual 4.7 page 68 and 4.8 page 74); the cache path reads them on every access.
        private void OnSuperSparcControlWritten(SuperSparcMmu mmu)
        {
            _superSparcStoreBuffer!.OnStoreBufferEnable(mmu.StoreBufferEnabled);
        }

        // A load with ASI 8 to 0xB is "treated as a normal load" (4.5.3, page 62): translated by
        // the MMU (4.11.9, page 94) and looked up in the data cache. One that faults is a
        // data_access_exception as well; the cache path has recorded it.
        private uint ReadTranslated(uint address, int asi, int sizeBytes)
        {
            if (!_superSparcCachePath!.Read(address, AccessKind.Read, asi, sizeBytes, out uint value, out _))
            {
                _cpu.SignalAccessError();
            }
            return value;
        }

        // A store with ASI 8 to 0xB is "treated as a normal store" (4.5.3, page 62).
        private void WriteTranslated(uint address, int asi, int sizeBytes, uint value)
        {
            if (!_superSparcCachePath!.Write(address, asi, sizeBytes, value, out _))
            {
                _cpu.SignalAccessError();
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// SS10 / SS20 only: the SuperSPARC cache path (<see cref="SuperSparcCachePath"/>).
        /// </remarks>
        bool ISparcMemoryPath.Read(uint virtualAddress, AccessKind kind, int asi, int sizeBytes, out uint value, out TranslationFault fault)
        {
            return _superSparcCachePath!.Read(virtualAddress, kind, asi, sizeBytes, out value, out fault);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// SS10 / SS20 only: the SuperSPARC cache path (<see cref="SuperSparcCachePath"/>).
        /// </remarks>
        bool ISparcMemoryPath.Write(uint virtualAddress, int asi, int sizeBytes, uint value, out TranslationFault fault)
        {
            return _superSparcCachePath!.Write(virtualAddress, asi, sizeBytes, value, out fault);
        }

        /// <inheritdoc/>
        bool ISparcMemoryPath.TryOpenFetchWindow(uint virtualAddress, int asi)
        {
            return _superSparcCachePath!.TryOpenFetchWindow(virtualAddress, asi);
        }

        /// <inheritdoc/>
        void ISparcMemoryPath.UpdateCachesForDebugger(uint virtualAddress, uint physicalAddress, int space, byte value)
        {
            _superSparcCachePath!.UpdateByteForDebugger(physicalAddress, space, value);
        }

        /// <inheritdoc/>
        bool ISparcMemoryPath.TryReadStoredForDebugger(uint physicalAddress, int space, out byte value)
        {
            return _superSparcCachePath!.TryReadStoredForDebugger(physicalAddress, space, out value);
        }

        // Whole cache lines over the bus. While the check bits of some doubleword of main memory are wrong, the memory
        // controller has to see each word (ReadPhysicalSized, WritePhysicalSized).
        private void MoveCacheLinesOverTheBus()
        {
            SystemBus.SystemBus bus = (SystemBus.SystemBus)Bus;
            _superSparcCachePath!.UseWholeLines(
                (uint pa, int space, Span<uint> words) => !_eccMemoryController!.WatchesMemory && bus.TryReadPhysicalLine(pa, space, words),
                (uint pa, int space, ReadOnlySpan<uint> words) => !_eccMemoryController!.WatchesMemory && bus.TryWritePhysicalLine(pa, space, words));
        }

        // A 1-, 2- or 4-byte read of PA space:pa on the space-aware bus.
        private uint ReadPhysicalSized(uint pa, int space, int sizeBytes)
        {
            SystemBus.SystemBus bus = (SystemBus.SystemBus)Bus;
            _superSparcCpuAccess = true;
            uint value = sizeBytes switch
            {
                1 => bus.ReadPhysical(pa, space),
                2 => bus.ReadPhysical16(pa, space),
                4 => bus.ReadPhysical32(pa, space),
                _ => throw new NotSupportedException($"SuperSPARC: a {sizeBytes}-byte physical load at PA 0x{space:X}_{pa:X8}."),
            };
            _superSparcCpuAccess = false;
            return space == 0 && _eccMemoryController!.WatchesMemory ? CheckMemoryRead(pa, sizeBytes, value) : value;
        }

        private void ApplySuperSparcInterruptLevel(int level)
        {
            _superSparcInterruptInput!.Apply(level, SbusToCpuClocks(SbusClocksOfThisInstruction()));
        }

        private void SetCpuInterruptLevel(int level)
        {
            if (level > 0)
            {
                _cpu.RaiseInterrupt(level);
            }
            else
            {
                _cpu.ClearInterrupt();
            }
        }

        // The memory controller sees a read of a doubleword whose check bits may be wrong.
        private uint CheckMemoryRead(uint pa, int sizeBytes, uint value)
        {
            int transaction = MemoryTransactionBytes(pa, sizeBytes, out bool isSecondHalf);
            ulong data = ReadMemoryDoubleword(pa);
            if (!_eccMemoryController!.Check(pa, ref data, transaction, SuperSparcModuleId, isStore: false, record: !isSecondHalf))
            {
                _superSparcCachePath!.SignalUncorrectableRead();
                return value;
            }
            int shift = (8 - sizeBytes - (int)(pa & 7)) * 8;
            return (uint)(data >> shift) & (uint.MaxValue >> ((4 - sizeBytes) * 8));
        }

        // A store smaller than a doubleword reads the doubleword first, so it finds a memory error too.
        private bool CheckMemoryStore(uint pa, int sizeBytes)
        {
            int transaction = MemoryTransactionBytes(pa, sizeBytes, out _);
            if (transaction >= 8)
            {
                return false;
            }
            ulong data = ReadMemoryDoubleword(pa);
            return !_eccMemoryController!.Check(pa, ref data, transaction, SuperSparcModuleId, isStore: true, record: true);
        }

        private ulong ReadMemoryDoubleword(uint pa)
        {
            SystemBus.SystemBus bus = (SystemBus.SystemBus)Bus;
            return ((ulong)bus.ReadPhysical32(pa & ~7u, 0) << 32) | bus.ReadPhysical32((pa & ~7u) | 4u, 0);
        }

        // The size of the MBus transaction a word belongs to: a cache line, the doubleword of an
        // LDD, STD or a like instruction (op3 with 3 or 7 in its low four bits), or the access itself.
        private int MemoryTransactionBytes(uint pa, int sizeBytes, out bool isSecondHalf)
        {
            isSecondHalf = false;
            if (_superSparcCachePath!.InLineTransfer)
            {
                return 32;
            }
            uint instruction = _cpu.State.IR;
            uint low = (instruction >> 19) & 0xF;
            if (_cpu.State.Fetching != 0 || (instruction >> 30) != 3 || (low != 3 && low != 7))
            {
                return sizeBytes;
            }
            isSecondHalf = (pa & 4) != 0;
            return 8;
        }

        // A 1-, 2- or 4-byte write of PA space:pa on the space-aware bus.
        private void WritePhysicalSized(uint pa, int space, int sizeBytes, uint value)
        {
            SystemBus.SystemBus bus = (SystemBus.SystemBus)Bus;
            if (space == 0 && _eccMemoryController!.WatchesMemory)
            {
                bool stillWrong = CheckMemoryStore(pa, sizeBytes);
                WriteSized(bus, pa, space, sizeBytes, value);
                _eccMemoryController.Stored(pa, ReadMemoryDoubleword(pa), stillWrong);
                return;
            }
            _superSparcCpuAccess = true;
            WriteSized(bus, pa, space, sizeBytes, value);
            _superSparcCpuAccess = false;
            if (_bufferedStoreFailed)
            {
                KeepFailedStore(pa, space, sizeBytes, value);
            }
        }

        // 4.12.5 (pages 110-111): the failed store stays in the store buffer, which switches itself
        // off, MFSR.SB is set, and the processor takes a data_store_error (trap 0x2B) after the
        // instruction, or when traps are enabled again.
        private void KeepFailedStore(uint pa, int space, int sizeBytes, uint value)
        {
            _bufferedStoreFailed = false;
            if (_superSparcStoreBuffer!.TryKeepLowHalf(pa, value))
            {
                return;
            }
            int transaction = MemoryTransactionBytes(pa, sizeBytes, out _);
            _superSparcStoreBuffer.KeepFailedStore(pa, space, transaction, value, (_cpu.State.PSR & CpuState.PSR_S) != 0);
            if (_superSparcMmu!.RecordStoreBufferTimeout())
            {
                _cpu.SignalDataStoreError();
            }
        }

        // Whether the store in progress is one the store buffer takes. A store with an ASI and an
        // atomic instruction are not (4.12.4, page 110): they wait for the bus, as every store does
        // with the buffer off. The page says so of CC mode; READ as true in MBus mode too. The second
        // word of an STD whose first word failed has switched the buffer off still belongs to it.
        private bool IsBufferedStore(uint pa)
        {
            uint instruction = _cpu.State.IR;
            uint op3 = (instruction >> 19) & 0x3F;
            if ((instruction >> 30) != 3 || (op3 >= 0x10 && op3 < 0x20) || op3 == 0x0D || op3 == 0x0F)
            {
                return false;
            }
            return _superSparcMmu!.StoreBufferEnabled || _superSparcStoreBuffer!.WaitsForLowHalf(pa);
        }

        private static void WriteSized(SystemBus.SystemBus bus, uint pa, int space, int sizeBytes, uint value)
        {
            switch (sizeBytes)
            {
                case 1: bus.WritePhysical(pa, space, (byte)value); return;
                case 2: bus.WritePhysical16(pa, space, (ushort)value); return;
                case 4: bus.WritePhysical32(pa, space, value); return;
                default: throw new NotSupportedException($"SuperSPARC: a {sizeBytes}-byte physical store at PA 0x{space:X}_{pa:X8}.");
            }
        }

        // SS10 / SS20: an SBus master puts a DVMA address on the bus; the bridge's IOMMU translates
        // it. False: the bridge refused it, and the master gets an SBus error.
        private bool BeginSuperSparcDvma(uint dvma, bool isWrite, out uint pa, out int space)
        {
            _superSparcDvmaAccess = true;
            _superSparcDvmaUnanswered = false;
            DvmaRefusal refusal = _bridge!.TranslateDvma(dvma, isWrite, out pa, out space);
            if (refusal == DvmaRefusal.None && !_superSparcDvmaUnanswered)
            {
                if (isWrite)
                {
                    _superSparcCachePath!.SnoopDvmaWrite(pa, space);
                }
                return true;
            }
            _superSparcDvmaAccess = false;
            LogOnce(ref _dvmaErrorLogged,
                $"a DVMA {(isWrite ? "write" : "read")} of 0x{dvma:X8} was not translated ({refusal}); what the bridge answers is not known, the SBus device gets an error.");
            return false;
        }

        // The end of that access. False: no memory or device answered at the physical address. The
        // SBus then ends the master's cycle with an error acknowledgment (SBus Specification B.0,
        // page 74); that the bridge passes an MBus time-out on that way is an ASSUMPTION.
        private bool EndSuperSparcDvma(uint dvma, bool isWrite, uint pa, int space)
        {
            _superSparcDvmaAccess = false;
            if (!_superSparcDvmaUnanswered)
            {
                return true;
            }
            LogOnce(ref _dvmaErrorLogged,
                $"a DVMA {(isWrite ? "write" : "read")} of 0x{dvma:X8} went to PA 0x{space:X}_{pa:X8}, where nothing answers; the SBus device gets an error.");
            return false;
        }

        // SS10 / SS20: a DVMA byte read by the ESP, the Ethernet channel or the parallel port.
        private bool SuperSparcDvmaReadByte(uint dvma, out byte value)
        {
            value = 0;
            if (!BeginSuperSparcDvma(dvma, isWrite: false, out uint pa, out int space))
            {
                return false;
            }
            value = _superSparcCachePath!.TrySnoopDvmaRead(pa, space, out uint word)
                ? (byte)(word >> (int)((3 - (pa & 3)) * 8))
                : ((SystemBus.SystemBus)Bus).ReadPhysical(pa, space);
            return EndSuperSparcDvma(dvma, isWrite: false, pa, space);
        }

        // SS10 / SS20: a DVMA byte write, through the bridge's IOMMU.
        private bool SuperSparcDvmaWriteByte(uint dvma, byte value)
        {
            if (!BeginSuperSparcDvma(dvma, isWrite: true, out uint pa, out int space))
            {
                return false;
            }
            ((SystemBus.SystemBus)Bus).WritePhysical(pa, space, value);
            return EndSuperSparcDvma(dvma, isWrite: true, pa, space);
        }

        // SS10 / SS20: a DVMA word read by an SBus master (the DBRI), through the bridge's IOMMU.
        // The DBRI's commands and descriptors are big endian words.
        private bool SuperSparcDvmaReadWord(uint dvma, out uint value)
        {
            value = 0;
            if (!BeginSuperSparcDvma(dvma, isWrite: false, out uint pa, out int space))
            {
                return false;
            }
            if (!_superSparcCachePath!.TrySnoopDvmaRead(pa, space, out value))
            {
                value = ((SystemBus.SystemBus)Bus).ReadPhysical32(pa, space);
            }
            return EndSuperSparcDvma(dvma, isWrite: false, pa, space);
        }

        // SS10 / SS20: a DVMA word write by an SBus master (the DBRI), through the bridge's IOMMU.
        private bool SuperSparcDvmaWriteWord(uint dvma, uint value)
        {
            if (!BeginSuperSparcDvma(dvma, isWrite: true, out uint pa, out int space))
            {
                return false;
            }
            ((SystemBus.SystemBus)Bus).WritePhysical32(pa, space, value);
            return EndSuperSparcDvma(dvma, isWrite: true, pa, space);
        }

        // The emulated time an SBus card counts in; it never goes backwards.
        private long ReadEmulatedNanoseconds()
        {
            DeviceScheduler? scheduler = DeviceScheduler;
            return scheduler == null ? 0 : scheduler.CurrentTime.Nanoseconds;
        }

        // SS10 / SS20: a word of the IOMMU table, read by the bridge from physical memory.
        private uint ReadPhysicalWordForIommu(uint address, int space)
        {
            return _superSparcCachePath!.TrySnoopDvmaRead(address, space, out uint word)
                ? word
                : ((SystemBus.SystemBus)Bus).ReadPhysical32(address, space);
        }

        // SR written to the system control register is "the equivalent of a power-on reset"
        // (NCR89C105 manual page 6-35). It comes in the middle of the store that wrote it, so the
        // reset is done once that instruction has finished (Step, Run), as on the LX and SS5.
        private void OnSuperSparcSoftwareReset()
        {
            _softwareResetPending = true;
        }

        // The internal reset that ends the built-in self test (4.3.5.4, page 56, "see the hardware
        // reset description"): the processor alone, the board does not see it (page 56, 4.3.5.6).
        // The MMU has done its part (TryRunSelfTest). An interrupt level still on the pins stays.
        private void DoSuperSparcSelfTestReset()
        {
            _softwareResetPending = false;
            _selfTestResetPending = false;
            int level = _cpu.PendingInterruptLevel;
            _cpu.Reset();
            SetCpuInterruptLevel(level);
            _superSparcStoreBuffer!.HardwareReset();
        }

        // The software reset itself: the whole board as at power-on (the CPU takes the hardware
        // reset of Viking manual Table 4-1), then RS set, which the manual says reads 1 after a
        // software reset (page 6-35). RAM and the NVRAM keep their contents.
        private void DoSuperSparcSoftwareReset()
        {
            if (_selfTestResetPending)
            {
                DoSuperSparcSelfTestReset();
                return;
            }
            ResetSuperSparcBoard(powerOn: false);
            _slavioMisc.MarkSoftwareReset();
        }

        // SS10 / SS20 reset of the CPU, its MMU, the bridge and every chip. powerOn = true is the
        // power coming on (Reset); false is the reset line pulsed with the power on (the software
        // reset): the CPU then takes the hardware reset of Table 4-1, which leaves the cache tag
        // and data arrays as they were (Viking manual pages 54, 72, 78), while at power-on they
        // are undefined (pages 68, 74).
        private void ResetSuperSparcBoard(bool powerOn)
        {
            _softwareResetPending = false;
            _selfTestResetPending = false;
            _cpu.Reset();
            // SuperSPARC hardware reset (Viking manual Table 4-1, page 53): PC 0, nPC 4,
            // S = 1, ET = 0, which SPARCCpu.Reset already did; MCNTL.BT = 1, so the first
            // fetch goes to PA 0xFF0000000, the boot PROM (page 54).
            _superSparcMmu!.Reset();
            if (powerOn)
            {
                _superSparcCaches!.PowerOn();
                _superSparcStoreBuffer!.PowerOn();
            }
            else
            {
                _superSparcStoreBuffer!.HardwareReset();
            }
            _bridge!.Reset();
            if (powerOn)
            {
                // What the software reset does to the memory controller is not known; at power-on
                // nothing has been written to it (SunEccMemoryController.PowerOn).
                _eccMemoryController!.PowerOn();
                _sx?.PowerOn();
            }
            ResetChipState();
        }

        // SS10 / SS20: an access to a physical address nothing is built at. The answers are those the
        // boot PROM's timeout tests expect (OBP 2.25, offsets 0xF9B0, 0xFAD8 and 0xFCD8):
        //  - memory (space 0): time-out (ERROR2) for a read and for a store;
        //  - the EBus (space 0xF): a read gets a bus error (ERROR1); a store is taken by the bridge,
        //    which records it and interrupts;
        //  - the SBus (space 0xE): a read times out, as the SBus controller ends the cycle after 256
        //    clocks (SBus Specification B.0, page 74; the wait is not counted here); a store as on
        //    the EBus.
        // What the other spaces do is not known: they are taken as the SBus, and the log says so.
        // An SBus master's access is told apart first: its error goes to the master (EndSuperSparcDvma).
        private void OnSuperSparcUnmapped(uint physicalAddress, int space, int widthBytes, bool isRead)
        {
            // The debugger's write is lost here: the program made no store that could fail.
            if (_cpu.IsDebuggerWriting) return;
            if (_superSparcDvmaAccess)
            {
                _superSparcDvmaUnanswered = true;
                return;
            }
            if (!_superSparcCpuAccess)
            {
                throw new NotSupportedException(
                    $"{_config.ConfigId}: a {widthBytes}-byte {(isRead ? "read of" : "write to")} PA 0x{space:X}_{physicalAddress:X8} at PC 0x{_cpu.State.PC:X8}; nothing is built at that address yet.");
            }
            if (space != 0 && space != SuperSparcSbusSpace && space != SuperSparcObioSpace)
            {
                LogOnce(ref _unknownSpaceLogged,
                    $"a {(isRead ? "read of" : "store to")} PA 0x{space:X}_{physicalAddress:X8} at PC 0x{_cpu.State.PC:X8}; what this space answers is not known, a time-out is given.");
            }
            if (isRead)
            {
                if (space == SuperSparcObioSpace)
                {
                    _superSparcCachePath!.SignalReadBusError();
                }
                else
                {
                    _superSparcCachePath!.SignalReadTimeout();
                }
            }
            else if (space != 0)
            {
                _bridge!.RecordFailedStore(physicalAddress, space, timedOut: space != SuperSparcObioSpace, widthBytes, (_cpu.State.PSR & CpuState.PSR_S) != 0);
            }
            else if (_superSparcCachePath!.InLineTransfer)
            {
                LogOnce(ref _storeErrorLogged,
                    $"a cache line written back to PA 0x0_{physicalAddress:X8} at PC 0x{_cpu.State.PC:X8}, where there is no memory; the error of a copy-back is not built, the line is dropped.");
            }
            else if (IsBufferedStore(physicalAddress))
            {
                _bufferedStoreFailed = true;
            }
            else
            {
                _superSparcCachePath!.SignalStoreTimeout();
            }
        }

        // SS10 / SS20: a device refused an access for its width; the SBus gets an error
        // acknowledgment (NCR89C100, page 3-11). A store is recorded by the bridge (PROM test at
        // offset 0x7374). ASSUMPTION: for a read the MBus answer is a bus error, ERROR1.
        private void OnSuperSparcWrongWidth(uint physicalAddress, int space, int widthBytes, bool isRead)
        {
            if (_cpu.IsDebuggerWriting) return;   // lost, see OnSuperSparcUnmapped
            if (_superSparcDvmaAccess)
            {
                _superSparcDvmaUnanswered = true;
                return;
            }
            if (!_superSparcCpuAccess)
            {
                throw new NotSupportedException(
                    $"{_config.ConfigId}: a {widthBytes}-byte {(isRead ? "read of" : "write to")} PA 0x{space:X}_{physicalAddress:X8} that the device refuses for its width, not by the processor.");
            }
            if (isRead)
            {
                _superSparcCachePath!.SignalReadBusError();
            }
            else
            {
                _bridge!.RecordFailedStore(physicalAddress, space, timedOut: false, widthBytes, (_cpu.State.PSR & CpuState.PSR_S) != 0);
            }
        }

        private void LogOnce(ref bool logged, string message)
        {
            if (!logged)
            {
                logged = true;
                Logger.Log("[" + _config.ConfigId + "] " + message, Logger.LogLevel.Warning);
            }
        }

        // AUX1 bit T sends a terminal count pulse to the 82077 (NCR89C105 manual page 6-47). The
        // floppy controller model has no terminal count input yet, so the pulse cannot be
        // delivered; fail loudly instead of dropping it.
        private static void OnFloppyTerminalCount()
        {
            throw new NotSupportedException(
                "SLAVIO AUX1 wrote T = 1 (floppy terminal count pulse); the floppy controller model has no terminal count input");
        }

        /// <summary>
        /// Applies the machine options this machine reads: <c>--net=</c> and <c>--net-device=</c>
        /// attach the "le" LANCE to a host network.
        /// </summary>
        /// <remarks>
        /// They go through the shared
        /// <see cref="RetroCore.Machines.Base.Network.EthernetManager.ApplyHostNetworking"/>,
        /// so an unknown value is refused here exactly as on the Sun-3 and the RISC-V machine; a list
        /// that names neither leaves the network as it is.
        /// </remarks>
        /// <param name="args">
        /// The <c>--name=value</c> tokens.
        /// </param>
        /// <exception cref="ArgumentException">
        /// A <c>--net</c> value that is not known.
        /// </exception>
        /// <remarks>
        /// Applies <c>net</c> / <c>net-device</c> and <c>--ttyb=terminal</c> or <c>--ttyb=printer</c>.
        /// </remarks>
        public void ConfigureFromArgs(string[] args)
        {
            if (args == null) return;
            ModemPhoneBookOptions.Apply(CharacterDevices.ModemPhoneBook, args);
            if (RetroCore.Machines.Base.Network.HostNetworkOptions.TryReadAll(args, out string netMode, out string netDevice))
            {
                Ethernet.ApplyHostNetworking(netMode, netDevice);
            }

            // The port forwards saved with the setup (net-forward), on the backend just chosen.
            RetroCore.Machines.Base.Network.PortForwardOptions.Apply(Ethernet, args);
            for (int i = 0; i < args.Length; i++)
            {
                _serialPrinters.TryConfigure(args[i]);
            }
            if (_sbus == null) return;
            ConfigureJit(args);

            // Last, because a refused card ends this method.
            bool cardsChanged = Screens.ApplyOptions(args, out string? refused);
            if (cardsChanged)
            {
                Reset();
            }
            if (refused != null)
            {
                throw new ArgumentException(refused);
            }
        }

        // SS10 / SS20: the option --jit=auto|true|false. Where the computer cannot run generated code, "true"
        // changes nothing: the machine is the same, only slower, and CpuBase.RunsAs says why.
        private void ConfigureJit(string[] args)
        {
            const string Prefix = "--" + JitOption + "=";
            for (int i = 0; i < args.Length; i++)
            {
                if (!args[i].StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) continue;
                string value = args[i].Substring(Prefix.Length).Trim();
                if (string.Equals(value, "auto", StringComparison.OrdinalIgnoreCase)) _cpu.Use(_cpu.Options with { Jit = CpuJit.Automatic });
                else if (string.Equals(value, "true", StringComparison.OrdinalIgnoreCase)) _cpu.Use(_cpu.Options with { Jit = CpuJit.On });
                else if (string.Equals(value, "false", StringComparison.OrdinalIgnoreCase)) _cpu.Use(_cpu.Options with { Jit = CpuJit.Off });
                else throw new ArgumentException("sun4m: " + JitOption + " must be auto, true or false, not '" + value + "'.");
            }
        }

        // Adds the card PROMs to the ROM report, for the host's list of ROMs.
        private void ReportCardProms(string? mediaFolder)
        {
            IReadOnlyList<RomSlotResult> found = RomManager.Resolve(GetType(), overrides: null, romsRootOverride: mediaFolder);
            List<RomSlotResult> report = new List<RomSlotResult>(RomReport);
            for (int i = 0; i < found.Count; i++)
            {
                if (found[i].Slot is Sun4mSbus.CgThreePromSlot or Sun4mSbus.TurboGxPlusPromSlot) report.Add(found[i]);
            }
            SetRomReport(report);
        }

        /// <summary>Hardware-reset the machine.</summary>
        public override void Reset()
        {
            if (_superSparcMmu != null)
            {
                ResetSuperSparcBoard(powerOn: true);
                EnterStopped();
                return;
            }

            _cpu.Reset();

            // Real Sun-4m silicon starts execution at PA 0x00000000 — but a
            // boot-mode latch in SLAVIO mirrors the PROM there until the OS
            // clears the latch. We don't model that mirror, so jump the CPU
            // directly to the PROM base. Same pragmatic shortcut as Sun-4c.
            //
            // After SPARCCpu.Reset, PSR has IMPL/VERS preserved and S=1 but
            // ET=0. OpenBIOS enables traps itself, but TBR must point at
            // the PROM so the SPARC trap-table at offset 0 lines up with
            // the trap_table label at the start of the PROM ELF.
            _cpu.State.PC = Sun4mPromBase;
            _cpu.State.NPC = Sun4mPromBase + 4;
            _cpu.State.TBR = Sun4mPromBase;
            _cpu.State.PSR |= CpuState.PSR_ET;

            _srmmu.Reset();
            ResetChips();
        }

        /// <summary>
        /// Retire up to <paramref name="maxInstructions"/> SPARC instructions.
        /// Cooperative stop via <see cref="MachineBase.StopRequested"/>. The
        /// CPU runs but without SRMMU + SLAVIO it cannot complete PROM POST
        /// — this entry point exists so debugger / smoke harnesses can step
        /// the CPU and inspect state.
        /// </summary>
        public override long Run(int maxInstructions)
        {
            long executed = _cpu.CanRunAhead
                ? RunScheduledAhead(new BoardStep(this), maxInstructions)
                : RunScheduled(new BoardStep(this), maxInstructions);
            // Saves the MK48T08 a while after the PROM changed it (SS10 / SS20 only).
            ServiceNonVolatileMemory(executed);
            return executed;
        }

        /// <summary>
        /// Execute one CPU instruction and advance the device scheduler by the
        /// clocks it took. Exposed for diagnostic harnesses (PC histograms, boot tracers)
        /// that need per-instruction observability without the batch-loop of
        /// <see cref="Run"/>. Equivalent to one iteration of <see cref="Run"/>'s
        /// inner loop.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Step()
        {
            int cycles = _cpu.ExecuteOne();
            if (_cpu.StopMode != StopMode.NONE && cycles == 0)
            {
                // Stopped in front of an instruction by the debugger: nothing ran, time stands still. At a data
                // breakpoint the instruction has run, and the chips get its clocks below.
                return;
            }
            // A reset would clear the stop of the debugger, so it waits until the CPU goes on.
            if (_softwareResetPending && _cpu.StopMode == StopMode.NONE)
            {
                DoSuperSparcSoftwareReset();
            }
            if (_eprom != null && (_counterReads | _eprom.PendingByteCycles) != 0)
            {
                int waits = SbusToCpuClocks(SbusClocksOfThisInstruction());
                _counterReads = 0;
                _eprom.TakeByteCycles();
                _cpu.AddWaitClocks(waits);
                cycles += waits;
            }
            DeviceScheduler?.ProcessTicks(cycles);
        }

        // SS10 / SS20: the emulated time at which the counter/timer read now being made samples the
        // count (SlavioTimer.ReadSampleTime): after its fetch from the boot PROM, the reads it has
        // already made (an LDD makes two) and the clocks to this one's sample.
        private long SuperSparcCounterSampleTime()
        {
            int clocks = SbusToCpuClocks(SbusClocksOfThisInstruction() + CounterSampleSbusClocks);
            _counterReads++;
            RetroCore.Machines.Base.Scheduler.DeviceScheduler scheduler = DeviceScheduler!;
            return scheduler.NanosecondsAtTick(scheduler.CurrentTick + clocks);
        }

        // SS10 / SS20: SBus clocks the instruction now running has waited, not yet given to the scheduler.
        private int SbusClocksOfThisInstruction()
        {
            return (_counterReads * CounterReadSbusClocks) + (_eprom!.PendingByteCycles * EpromByteCycleSbusClocks);
        }

        private int SbusToCpuClocks(int sbusClocks)
        {
            return (int)(((long)sbusClocks * _config.CpuClockHz + _config.SbusClockHz - 1) / _config.SbusClockHz);
        }

        // One turn of the shared run loop (MachineBase.RunScheduled).
        private readonly struct BoardStep : IScheduledCpuRunAhead
        {
            private readonly Sun4mMachine _machine;

            public BoardStep(Sun4mMachine machine) => _machine = machine;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Execute() => _machine.Step();

            // As generated code, SS10 / SS20 only. It takes one clock for each instruction and reaches
            // only the CPU's caches, so no chip sees anything of it until the next one is due. The last
            // instruction may end on that very clock: the chip then runs behind it, as in Step.
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public int RunAhead(int most)
            {
                RetroCore.Machines.Base.Scheduler.DeviceScheduler scheduler = _machine.DeviceScheduler!;
                long free = scheduler.NextDueTick - scheduler.CurrentTick;
                // A reset that waited for the debugger to let the CPU go comes with the next Step.
                if (free <= 0 || _machine._softwareResetPending) return 0;
                int ran = _machine._cpu.RunAhead((int)Math.Min(most, free));
                if (ran != 0) scheduler.ProcessTicks(ran);
                return ran;
            }
        }
    }
}
