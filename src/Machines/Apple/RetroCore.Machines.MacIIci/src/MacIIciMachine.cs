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
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Printing;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Abstractions.Storage;
using RetroCore.Adapters.Console.Zilog;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Apple.ADB;
using RetroCore.Chips.Apple.FDD.SWIM;
using RetroCore.Chips.Apple.Keyboard;
using RetroCore.Chips.Apple.RTC;
using RetroCore.Chips.Apple.SCSI;
using RetroCore.Chips.Apple.Sound;
using RetroCore.Chips.Apple.Video;
using RetroCore.Chips.Base;
using RetroCore.Chips.MOS.VIA.MOS6522;
using RetroCore.Chips.Ncr.SCSI.Legacy.NCR5380;
using RetroCore.Chips.Ncr.SCSI.NCR5380;
using RetroCore.Chips.Zilog.SCC.Z8530;
using RetroCore.Common;
using RetroCore.CPU.Base;
using RetroCore.CPU.MC68K;
using RetroCore.Devices.SCSI;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Apple;
using RetroCore.Machines.Base.Console;
using RetroCore.Machines.Base.Scheduler;
using RetroCore.Machines.MacIIci.BootPatches;
using RetroCore.SystemBus;

namespace RetroCore.Machines.MacIIci
{
    /// <summary>
    /// Macintosh IIci — 68030 @ 25 MHz, RBV built-in video, NCR5380 SCSI,
    /// ASC audio, IWM floppy (not yet wired — TODO), ADB/CUDA keyboard +
    /// mouse, optional 68882 FPU. 8 MB RAM default.
    /// </summary>
    /// <remarks>
    /// <para>Built on the canonical <see cref="RetroCore.SystemBus.SystemBus"/>
    /// + <see cref="MachineBuilder"/>. ROM must be provided externally — call
    /// <see cref="LoadRom(byte[])"/> after construction to install it.</para>
    ///
    /// <para>Memory map (from legacy <c>MacIIciMemory.cs</c>):</para>
    /// <list type="bullet">
    ///   <item><description>RAM 0x00000000–RamBytes-1 (default 8 MB)</description></item>
    ///   <item><description>ROM 0x40000000–0x4007FFFF (mirrored across 0x40000000–0x4FFFFFFF per MAME maciici.cpp)</description></item>
    ///   <item><description>Boot-mode overlay: ROM also visible at 0x00000000 until first read of 0x40000000+ disables it</description></item>
    ///   <item><description>VIA1 0x50000000–0x50001FFF (stride 0x200 — register select = (addr - start) shifted right 9)</description></item>
    ///   <item><description>SCC  0x50004000–0x50005FFF (read) / 0x50016000–0x50017FFF (write window)</description></item>
    ///   <item><description>ASC  0x50014000–0x50015FFF</description></item>
    ///   <item><description>SCSI 0x50010000–0x50013FFF + 0x50018000–0x5001FFFF (IIci decode: reg = (offset shifted right 4) bitwise-and 7)</description></item>
    ///   <item><description>RBV  0x50024000–0x50027FFF (video framebuffer + pseudo-VIA interrupt aggregator)</description></item>
    /// </list>
    ///
    /// <para>Interrupt priority (per MAME <c>field_interrupts</c>):
    /// SCC = 4 above RBV/VIA2 = 2 above VIA1 = 1.</para>
    ///
    /// <para>IWM floppy, MacRTC, ADB protocol routing, and Mac32-bit PMMU
    /// are STUBBED — see <c>TODO.md</c>.</para>
    /// </remarks>
    [Machine(
        CpuClockHz = 25_000_000,
        Id = "macIIci",
        DisplayName = "Macintosh IIci",
        FolderName = "Macintosh",
        WindowTitle = "Mac IIci Emulator",
        Description = "Mac IIci — 68030 @ 25 MHz + 68882 FPU, RBV built-in video, NCR5380 SCSI, 8 MB RAM default",
        Family = "MC68K",
        Vendor = "Apple",
        ScreenWidth = 640,
        ScreenHeight = 480,
        XFactor = 1,
        YFactor = 1,
        Mouse = MouseType.AppleADB,
        Tags = new[] { "apple", "mac", "macii", "macIIci", "mc68030", "68882" })]
    [MediaDirectory(MachineMediaType.Disks, "Disks", "Floppy disk images")]
    [MediaDirectory(MachineMediaType.HardDisks, "HardDisks", "Hard disk images (.img, .hfv)")]
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "Mac IIci PROM (.rom / .bin)")]
    // Declarative ROM slot so the host ROM Manager lists the PROM (matched by its 512 KB size; the
    // dump is checksum 0x368CADFE) and the user can pin a specific image. Default auto-load is the
    // robust checksum scan in TryLoadRomFromDirectory (unchanged); only an explicit override here wins.
    [MachineRom("rom", Required = true,
        Description = "Mac IIci 512 KB PROM (checksum 0x368CADFE). Auto-detected by checksum; pick here to force a specific dump.",
        Files = new[] { "MacIIci.ROM", "maciici.rom", "368CADFE.ROM", "368cadfe.rom", "MacIIci.bin", "maciici.bin" },
        Sizes = new[] { 524288 })]
    // IDeferredRomMachine: this machine ships no embedded ROM and installs it through a bus trigger
    // that must exist first, so the bytes can only arrive after construction. Declaring the
    // capability lets the shared attach path load it for every host, instead of only the one host
    // that happened to hand-write the step.
    [MachineOption(Name = MonitorOption, Default = Monitor13InchColour, Values = Monitor13InchColour + "|" + Monitor12InchColour + "|" + Monitor15InchPortraitMono,
        ValueDescriptions = Monitor13InchColour + "=Apple High-Resolution RGB 13 inch: 640 x 480, colour, 1 to 256 colours (the System picks the depth in the Monitors control panel)|"
            + Monitor12InchColour + "=Apple 12 inch RGB: 512 x 384, colour, 1 to 256 colours|"
            + Monitor15InchPortraitMono + "=Apple Portrait Display 15 inch: 640 x 870, black and white, 1 to 16 greys",
        Description = "The monitor plugged into the IIci's built-in video. The ROM reads the monitor's sense lines once at start-up and sets the screen size from them, so changing it resets the machine. Colour or greys per pixel is the System's own choice (Monitors control panel), kept in the Mac's parameter RAM.")]
    [MachineOption(Tab = MachineOptionTab.Controllers, Name = "absolute-mouse", Kind = MachineOptionKind.Bool, Default = "true", RequiresReset = false,
        Description = "Put the pointer exactly where your mouse is, instead of feeding the guest's mouse hardware. Avoids the guest's own acceleration curve and the drift you get when the host pointer hits a window edge. Turn OFF for a grabbed/full-screen host, or for software that reads the mouse hardware directly.")]
    [MachineOption(Tab = MachineOptionTab.Controllers, Name = "host-cursor", Kind = MachineOptionKind.Bool, Default = "false", RequiresReset = false,
        Description = "Keep the host mouse cursor visible over the display. Off by default — the Macintosh draws its own arrow, so showing both puts two arrows on the same pixel.")]
    // The two serial ports on the SCC: a terminal or a serial printer on each. Guide to the
    // Macintosh Family Hardware, 2nd ed. (1990), chapter 10: port A the modem port, port B the
    // printer port. The printer drives CTS only (MacSccSerialPorts).
    [MachineOption(Tab = MachineOptionTab.Ports, Name = MacSccSerialPorts.ModemPortName, Default = SerialConnectionSetting.Terminal, RequiresReset = false,
        Values = SerialConnectionSetting.TerminalPrinterSharedOrModemValues, ValueLabels = SerialConnectionSetting.TerminalPrinterSharedOrModemLabels, ValueParameters = SerialConnectionSetting.TerminalPrinterSharedOrModemParameters,
        ValueDescriptions = SerialConnectionSetting.TerminalPrinterSharedOrModemDescriptions,
        Description = Z8530PrinterPorts.MacModemPortModemOptionDescription)]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = MacSccSerialPorts.PrinterPortName, Default = SerialConnectionSetting.Terminal, RequiresReset = false,
        Values = SerialConnectionSetting.TerminalPrinterSharedOrModemValues, ValueLabels = SerialConnectionSetting.TerminalPrinterSharedOrModemLabels, ValueParameters = SerialConnectionSetting.TerminalPrinterSharedOrModemParameters,
        ValueDescriptions = SerialConnectionSetting.TerminalPrinterSharedOrModemDescriptions,
        Description = Z8530PrinterPorts.MacPrinterPortModemOptionDescription)]
    // The modems' phone book (Nuget/TODO.md item 18): a dialled number listed here calls the host
    // and TCP port given for it; the same setting as on the PC family, read by the shared modem.
    [MachineOption(Tab = MachineOptionTab.Ports, Name = ModemPhoneBookOptions.Name, Default = "",
        Repeatable = true, Kind = MachineOptionKind.PhoneBook, RequiresReset = false,
        ValueCheck = typeof(ModemPhoneBookEntryCheck),
        Description = ModemPhoneBookOptions.Help)]
    // display-scaling is declared on MachineBase for every machine.
    public sealed class MacIIciMachine : MachineBase, IGraphicsMachine, IInputMachine, IPointerInputMachine, IAbsolutePointerMachine, IConfigurableMachine, IAudioMachine, IDeferredRomMachine,
        IConsoleHost, IPrinterMachine, IPrinterPortMachine, IDisposable
    {
        #region Constants — memory map

        internal const uint RamStart = 0x00000000u;
        // Bank B physical-decode base — the IIci's second RAM bank lives here on real
        // hardware (Apple Developer Notes Fig 2-1), NOT contiguously above Bank A. The
        // ROM's 68030 page table maps logical low memory into Bank B so it does not
        // alias the phys-0 framebuffer (see the banked-RAM note in Build()).
        internal const uint RamBankBStart = 0x04000000u;
        // RAM is ONE contiguous physical block 0x00000000..ramTop-1 (Bank A array then
        // Bank B array directly above it). This matches MAME's install_ram(0, ramsize-1)
        // (apple/maciici.cpp rom_switch_r) and the IIci ROM's own POST / Memory-Manager
        // model (it probes RAM with the MMU OFF as a single block 0..ramTop, and writes
        // the heap/RAM-map there).
        //
        // CORRECTION (2026-06-10): an earlier version presented Bank B ALSO at a separate
        // physical window 0x04000000 (on the belief, from Apple Developer Notes Fig 2-1 /
        // NetBSD vmparam.h, that the IIci has banked RAM the ROM relies on). That diverged
        // from MAME's contiguous map and corrupted the Memory-Manager heap (a heap link kept
        // the POST RAM-test pattern, derefing past RAM into a bus-error loop). MAME proves
        // the window is wrong and nothing emulator-side read it (the RBV framebuffer binds
        // Bank A only). Removed. RAM is also filled 0xFF on cold start to match MAME's RAM
        // device power-on value (ram.cpp:127). See DOCS/MAME_TestManager_Divergence_Investigation.md.
        internal const uint RomStart = 0x40000000u;
        internal const uint RomWindowSize = 0x00080000u; // 512 KB ROM window
        // ── I/O base address ──────────────────────────────────────────────
        // Per NetBSD machdep.c:1896 the Mac IIci IOBase is 0x50F00000 (not
        // 0x50000000 as MAME's map base implies). MAME uses `.mirror(0x00f00000)`
        // to make the same chip respond at both 0x500xxxxx AND 0x50Fxxxxx
        // (and every 0x5n0xxxxx in between). The Apple ROM POST and NetBSD
        // both ONLY use the 0x50F00000 form — we mount our chips there.
        // Source: NetBSD sys/arch/mac68k/include/viareg.h line 146
        // `#define VIA1_addr Via1Base /* at PA 0x50f00000 */` +
        // NetBSD sys/arch/mac68k/mac68k/machdep.c MACH_CLASSIIci branch.
        internal const uint IoBase = 0x50F00000u;

        // VIA1 — system VIA. Standard 6522 with stride 0x200; bus is decoded
        // by GappedAddressDecoder(shift=9, mask=0xF). 16 registers × 0x200 =
        // 0x2000 byte window. Per NetBSD viareg.h `VIA1_addr at PA 0x50f00000`.
        internal const uint Via1Start = 0x50F00000u;
        internal const uint Via1End = 0x50F01FFFu;
        // VIA1 alt mirror per MAME maciici.cpp:419 — same chip, second decode
        // window. ROM probes both windows during the address-decode self-test.
        internal const uint Via1AltStart = 0x50F40000u;
        internal const uint Via1AltEnd = 0x50F41FFFu;
        // NOTE (2026-06-09): the two former VIA1 decode aliases +0x2000
        // (0x50F02000-0x50F03FFF) and +0x20000 (0x50F20000-0x50F21FFF) were both
        // REMOVED. MAME 0.244 proves both ranges are UNMAPPED gaps (open-bus 0x00);
        // a prior session had added them on an inverted reading of the POST
        // machine-classifier, which corrupted the machine-ID signature / class
        // selection and routed the boot into the SCC Test-Manager. MAME's narrow map
        // keeps ONLY base 0x50F00000 + the +0x40000 alias (Via1Alt, 0x50F40000,
        // maciici.cpp:419). See DOCS/MAME_TestManager_Divergence_Investigation.md
        // §10-§12 and the I/O-attach site.
        // SCC (Zilog Z8530) — serial controller. Per MAME line 412 maps at
        // `0x50F04000-0x50F05FFF` with mirror 0x00F00000. Both read AND write
        // go to the same address window on IIci (no separate write address).
        internal const uint SccReadStart = 0x50F04000u;
        internal const uint SccReadEnd = 0x50F05FFFu;
        // ASC (Apple Sound Chip) — per MAME line 416 at 0x50F14000-0x50F15FFF.
        internal const uint AscStart = 0x50F14000u;
        internal const uint AscEnd = 0x50F15FFFu;
        // SCSI (NCR 5380) — per MAME line 414 the chip registers are at
        // 0x50F10000-0x50F11FFF (8 registers, stride 0x10, decoded via
        // GappedAddressDecoder shift=4 mask=7).
        internal const uint ScsiStart = 0x50F10000u;
        internal const uint ScsiEnd = 0x50F11FFFu;
        // SCSI pseudo-DMA windows — per MAME lines 413,415 the IIci splits
        // the DRQ register into TWO separate address windows:
        //   - $50F06000-$50F07FFF  (pseudo-DMA, low window)
        //   - $50F12000-$50F13FFF  (pseudo-DMA, high window — adjacent to regs)
        // Both forward byte access to NCR5380SCSI.dma_r/dma_w.
        internal const uint ScsiDrqLowStart = 0x50F06000u;
        internal const uint ScsiDrqLowEnd = 0x50F07FFFu;
        internal const uint ScsiDrqHighStart = 0x50F12000u;
        internal const uint ScsiDrqHighEnd = 0x50F13FFFu;
        // RBV (RAM-Based Video) — combined video controller and pseudo-VIA2
        // interrupt controller. Per MAME line 418 at 0x50F24000-0x50F27FFF
        // (16 KB window for BT478 RAMDAC + PseudoVIA register space).
        // Per NetBSD viareg.h line 149: `RBV addr = VIA1_addr + 0x26000`.
        internal const uint RbvStart = 0x50F24000u;
        internal const uint RbvEnd = 0x50F27FFFu;
        // IWM floppy controller — Mac IIci uses IWM, NOT SWIM1 (SWIM1 came
        // with the IIfx/LC family). Per MAME line 417 at 0x50F16000-0x50F17FFF.
        internal const uint IwmStart = 0x50F16000u;
        internal const uint IwmEnd = 0x50F17FFFu;

        // NuBus address space — super-slot ($60000000-$F0FFFFFF) + standard
        // slot space ($F1000000-$FEFFFFFF, slots $9-$E). The base IIci ships
        // with NO NuBus cards (built-in video is the RBV at $50F24000, NOT a
        // slot), so every address in this range is an empty slot.
        //
        // ALIGNMENT (2026-06-10, MAME 0.244 apple/maciici.cpp + the generic
        // memory model): an empty/unmapped read returns 0x00000000, NOT 0xFF and
        // NOT a bus error. MAME's m68030 uses the generic address space whose
        // unmap value is 0 (emumem_aspace.cpp m_unmap=0 — the IIci map never calls
        // unmap_value_high), and it does NOT auto-bus-error on unmapped access
        // (handler_entry_read_unmapped::read -> space->unmap()). The ONLY bus error
        // the IIci raises is the explicit SCSI-timeout pulse (maciici.cpp scsi_berr_w),
        // a device path, not an address-decode fault. So we install NO unmapped
        // bus-error handler — the whole bus returns 0x00 on unmapped reads (see the
        // SetUnmappedAccessHandler(null, 0x00) call in the ctor). The ROM's slot
        // probe (DiagTest8E_NuBus_Probe @ ROM+0x45E32) detects "no card" from the
        // byte-lanes pattern of the 0x00 read, exactly as on MAME — it does not need
        // a real DTACK timeout from us. A prior port bus-errored this range on the
        // belief the probe required it; MAME proves 0x00 is correct and boots.
        // These constants are retained to document the range for future real NuBus
        // card support.
        internal const uint NuBusStart = 0x60000000u;
        internal const uint NuBusEnd = 0xFEFFFFFFu;

        // IRQ priority levels — per MAME field_interrupts:
        // SCC = 4 > RBV/VIA2 = 2 > VIA1 = 1
        private const int IplVia1 = 1;
        private const int IplRbv = 2;
        private const int IplScc = 4;

        // ── Device-clock rates (MAME apple/maciici.cpp) ───────────────────────
        // The 68030 runs at 25 MHz (MAME: M68030(config, m_maincpu, 25000000)).
        private const double NominalCpuClockHz = 25_000_000.0;

        /// <summary>
        /// Clock cycles the 68030 spends on an average instruction.
        /// </summary>
        /// <remarks>
        /// The CPU core reports ONE tick per instruction, not a cycle count. Feeding the device
        /// scheduler the 25 MHz cycle clock therefore tells it a frame is 25,000,000/60.15 =
        /// 415,628 INSTRUCTIONS, when a real IIci gets through a frame in roughly a quarter of
        /// that. The machine then needs about ten times the instructions per frame that a compact
        /// Macintosh needs, on a core that runs at the same speed — measured 2026-09-09, the IIci
        /// managed 0.17x real time while a 512K on the same box managed 1.2x to 1.9x.
        ///
        /// <para>The compact Macintosh states the same figure for its 68000 (8 clocks, see
        /// <c>MacClassicMachine.AverageCyclesPerInstruction</c>). A 68030 with its caches on gets
        /// through an instruction in about half that, which puts this machine near the 6 MIPS a
        /// real IIci delivers. The value is load-bearing for the floppy: the ROM's GCR read loop
        /// must take each byte from the IWM data register within the 16 us before the next one
        /// lands, and at 8 clocks per instruction (tried 2026-11-01) it fell behind and lost every
        /// second byte of the address field, so no sector ever matched.</para>
        ///
        /// <para>This is NOT cycle counting: no instruction is measured and nothing is counted per
        /// opcode. It states, once, what a tick from this CPU is worth, so every device on the
        /// scheduler keeps its correct rate relative to the guest's own clock.</para>
        /// </remarks>
        private const double AverageCyclesPerInstruction = 4.0;

        /// <summary>
        /// The timebase handed to the device scheduler: ticks the CPU actually delivers per second
        /// of guest time.
        /// </summary>
        private const double SchedulerTimebaseHz = NominalCpuClockHz / AverageCyclesPerInstruction;
        // VIA1 (R65NC22) is clocked at C7M/10 = 31.3344 MHz / 4 / 10 = 783.36 kHz
        // (MAME: R65NC22(config, m_via1, C7M / 10), apple/maciici.cpp:557),
        // ASYNCHRONOUS to the CPU. The DeviceScheduler ticks it once every
        // NominalCpuClockHz/Via1ClockHz ~= 32 CPU cycles — NOT once per instruction, which
        // ran its timers ~32x too fast and made Timer 2 underflow into a spurious
        // level-1 interrupt the real machine never raises.
        private const double Via1ClockHz = 31_334_400.0 / 4.0 / 10.0;
        // E-clock access penalty: on the 68k Mac the CPU access to the 6522 VIA is synchronised to the
        // chip's slow phase-2 (E) clock, so EVERY VIA read/write stalls the fast CPU until the next
        // E-clock edge — ~NominalCpuClockHz/Via1ClockHz ≈ 32 cycles at 25 MHz / 783 kHz. The ROM times delays
        // (e.g. the startup-chord duration at ROM+0x7116, and many POST waits) by polling the VIA in a
        // tight loop and relies on this stall; without it those loops run ~stall-x too fast (the chord
        // played ~0.17 s instead of ~0.7 s). Charged as extra scheduler ticks per VIA access in Run().
        private const int Via1EclockAccessCycles = (int)(NominalCpuClockHz / Via1ClockHz); // ≈ 32
        // C7M = 31.3344 MHz / 4 = 7.8336 MHz — the SCC (SCC85C30) and ADB modem clock
        // (MAME: SCC85C30(config, m_scc, C7M); ADBMODEM(config, m_adbmodem, C7M)).
        private const double C7MHz = 31_334_400.0 / 4.0;
        // The ADB modem's INTERNAL PIC1654S runs off its OWN 3.6864 MHz crystal, NOT the C7M device
        // clock above (MAME adbmodem.cpp: PIC1654S(config, m_maincpu, 3.6864_MHz_XTAL)). PIC16C5x
        // instruction time = 4 oscillator periods, so the firmware executes at 3.6864 MHz / 4 =
        // 921.6 kHz. The modem is ticked once per 68030 cycle (fine sync) but advances the firmware at
        // THIS rate via a fractional accumulator — running it at the CPU clock (the old behaviour) ran
        // the PIC ~100x too fast and cost ~half the machine's whole CPU budget.
        private const double AdbPicInstrHz = 3_686_400.0 / 4.0;
        // C15M = 31.3344 MHz / 2 = 15.6672 MHz — the SWIM1 floppy and ASC sound clock
        // (MAME: SWIM1(config, m_fdc, C15M); ASC(config, m_asc, C15M, ...)).
        private const double C15MHz = 31_334_400.0 / 2.0;
        // RTC 343-0042 (RTC3430042) runs off a 32.768 kHz watch crystal
        // (MAME: RTC3430042(config, m_rtc, XTAL(32'768))).
        private const double RtcClockHz = 32_768.0;

        // Audio output sample rate. The ASC is scheduled at this rate so it pushes exactly one mono
        // sample per output frame into the SoundMixer (whose Render reads one sample per frame). The
        // ASC internally zero-order-hold-upsamples its own sample clock (~22.257 kHz) to this rate.
        private const int AudioSampleRate = 44_100;

        /// <summary>
        /// The machine option that picks the monitor on the built-in video.
        /// </summary>
        public const string MonitorOption = "monitor";

        /// <summary>
        /// Option value: Apple High-Resolution RGB 13 inch, 640 x 480, colour (the default).
        /// </summary>
        public const string Monitor13InchColour = "13-inch-colour";

        /// <summary>
        /// Option value: Apple 12 inch RGB, 512 x 384, colour.
        /// </summary>
        public const string Monitor12InchColour = "12-inch-colour";

        /// <summary>
        /// Option value: Apple Portrait Display 15 inch, 640 x 870, black and white.
        /// </summary>
        public const string Monitor15InchPortraitMono = "15-inch-portrait-mono";

        #endregion Constants — memory map

        #region Fields

        private readonly MacIIciMachineConfig _config;

        /// <summary>
        /// The monitor on the built-in video, as built or as the monitor option last set it.
        /// </summary>
        private MacMonitorType _monitorType;
        private readonly SystemBus.SystemBus _bus;
        private readonly MC68KCpu _cpu;
        private readonly byte[] _ram;        // Bank A (physical 0; holds the framebuffer + low memory)
        private readonly byte[] _ramBankB;   // Bank B (physical 0x04000000; empty array if 1-bank config)
        private byte _via1PortAStrap;        // effective VIA1 PA strap; seeded from config, overridable for force-diagnostic

        private readonly MOS6522VIA _via1;
        // Last-seen VIA1 access count, for charging the per-access E-clock stall in Run() (see
        // Via1EclockAccessCycles). The delta since the previous instruction = VIA accesses that
        // instruction made; each costs the E-clock penalty in extra scheduler ticks.
        private ulong _lastVia1AccessCount;
        private readonly Z8530SCC _scc;
        // The modem port and the printer port on the SCC: terminal or serial printer on each.
        private readonly MacSccSerialPorts _serialPorts;
        private readonly RBV _rbv;
        private readonly AppleSoundChip _asc;

        // Audio mixer: the ASC pushes mono samples into this mixer's per-chip ring buffer on its
        // scheduler tick (at AudioSampleRate); the generic SDL host pulls Mixer.Render() on the
        // audio thread. Exposed via IAudioMachine.Mixer so any IAudioMachine-aware host plays it.
        private readonly SoundMixer _soundMixer;
        private readonly NCR5380SCSI _scsi;
        private readonly SCSIBus _scsiBus;
        // The on-board SCSI controller CARD: wraps _scsi (NCR5380 host adapter) + _scsiBus into
        // one scheduler-driven unit so the card — not the chip — ticks the bus. Registered with the
        // DeviceScheduler; see the EnableDeviceScheduler block in the constructor.
        private readonly MacScsiController _scsiController;
        private readonly SWIM1Controller _iwm;
        private readonly ADBBus _adbBus;
        // NOT readonly: TryEnablePicFirmware swaps the HLE modem for the firmware-backed PIC
        // modem in place once the firmware is located next to the ROM. The VIA1→modem wiring
        // reads this field on every call (so it auto-routes to the new modem); the reverse
        // (modem→VIA1) events are re-subscribed by the swap.
        private AppleADBModem _adbModem;
        private readonly MacRTC _rtc;

        // PB3 (active LOW) input to VIA1 — driven by AppleADBModem OnIrqChanged.
        // Cached here so the VIA1 PortB-output handler can compose the full
        // PB input byte (RTC DataOut on PB0 + modem IRQ on PB3) on every host write,
        // and so the modem can update PB3 asynchronously between host writes.
        private bool _adbIrqAsserted;

        // Last value the CPU drove onto VIA1 Port B (ORB) and the data-direction
        // mask (DDRB) from that write. Needed to model the physical pins: an
        // OUTPUT-configured Port B pin reads back its driven ORB level, so when
        // the POST machine-classifier (ROM 0x4080321A) momentarily forces DDRB to
        // all-input and samples the port, output pins (PB4/PB5 ADB newaction
        // state, etc.) must still read their last-driven value — matching MAME's
        // via6522 pin model. Without this the classifier signature loses the PB4/5
        // bits, selects the wrong machine descriptor, and the boot routes into the
        // SCC Test-Manager. See DOCS/MAME_TestManager_Divergence_Investigation.md.
        private byte _via1PortBOut;          // last ORB the CPU wrote to VIA1 Port B
        private byte _via1PortBDdr;           // last DDRB mask (1 = output pin); 0 at reset = all input
        private readonly MC68881 _fpu;
        private readonly MacIIciBootPatches _bootPatches;

        // Interrupt aggregation per legacy FieldInterrupts() — only one
        // level asserted at a time, highest of {SCC, RBV/VIA2, VIA1}.
        private bool _via1Interrupt;
        private bool _rbvInterrupt;
        private bool _sccInterrupt;

        private bool _overlayEnabled;
        private uint _romSize;
        private RomBootOverlayTrigger? _romTrigger;
        private readonly SCSIFullDevice?[] _scsiTargets;

        /// <summary>
        /// Per-unit floppy mount state. There is a single SWIM1 controller
        /// (<see cref="_iwm"/>) that represents the drive(s); this tracks which
        /// units currently have an image mounted, mirroring how <see cref="_scsiTargets"/>
        /// tracks SCSI target presence.
        /// </summary>
        private readonly bool[] _floppyMounted;

        /// <summary>Legacy big-endian uint32 of the first four bytes of the Mac IIci ROM (per <c>MacRomLoader.CHECKSUM_MAC_IIci</c>).</summary>
        public const uint MacIIciRomChecksum = 0x368CADFEu;

        #endregion Fields

        #region Properties

        /// <summary>Resolved configuration.</summary>
        public MacIIciMachineConfig Config => _config;

        /// <summary>Strongly-typed CPU accessor.</summary>
        public MC68KCpu Cpu68030 => _cpu;

        /// <summary>VIA1 (6522) — handles ADB, RTC pins, mouse, sound buffer select.</summary>
        public MOS6522VIA Via1 => _via1;

        /// <summary>Z8530 SCC for serial ports.</summary>
        public Z8530SCC Scc => _scc;

        /// <summary>The modem port (SCC channel A) and the printer port (SCC channel B).</summary>
        public MacSccSerialPorts SerialPorts => _serialPorts;

        /// <inheritdoc/>
        /// <remarks>The modem port: the machine's screen is its own display, so a host shows this
        /// only when asked.</remarks>
        IMachineConsole IConsoleHost.PrimaryConsole => _serialPorts.ModemPort;

        /// <inheritdoc/>
        IReadOnlyList<IMachineConsole> IConsoleHost.Consoles => _serialPorts.Consoles;

        /// <summary>
        /// Releases what the machine holds outside the emulation: the TCP port and calls of a modem
        /// on a serial port. Called by the host when the machine is detached; the ports stay as
        /// they are, only the modems' telephone lines close.
        /// </summary>
        public void Dispose()
        {
            _serialPorts.ClosePhoneLines();
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The printer on each serial port set to <c>printer</c>; otherwise none.
        /// </remarks>
        public IReadOnlyList<IPrinterDevice> Printers => _serialPorts.Printers;

        /// <inheritdoc/>
        /// <remarks>
        /// The printer on each serial port set to <c>printer</c>, port id the port's name
        /// (<c>modem-port</c>, <c>printer-port</c>); otherwise none.
        /// </remarks>
        public IReadOnlyList<PortPrinter> PrinterPorts => _serialPorts.PrinterPorts;

        /// <inheritdoc/>
        public event PrinterListChangedHandler PrintersChanged
        {
            add => _serialPorts.PrintersChanged += value;
            remove => _serialPorts.PrintersChanged -= value;
        }

        /// <summary>RBV chip — combined video framebuffer + pseudo-VIA interrupt aggregator.</summary>
        public RBV Rbv => _rbv;

        /// <summary>
        /// True once a ROM image has been installed via <see cref="LoadRom(byte[])"/> /
        /// <see cref="TryLoadRomFromDirectory(string)"/>.
        /// </summary>
        /// <remarks>
        /// The machine ships with NO embedded ROM (the parameterless constructor only wires the
        /// chip graph), so without a ROM the 68030 resets onto an empty bus, reads a zeroed reset
        /// vector, and storms through garbage. A host can poll this to decide whether it still
        /// needs to call <see cref="TryLoadRomFromDirectory(string)"/> after attaching the machine
        /// (e.g. an interactive <c>machine.create</c>), since <see cref="LoadRom(byte[])"/> is not
        /// idempotent and must not be called twice.
        /// </remarks>
        public bool IsRomLoaded => _romTrigger != null;

        /// <inheritdoc/>
        /// <remarks>
        /// IGraphicsMachine impl — retrocore-cli's display surface queries this
        /// to pull frames. The RBV is the IIci's combined framebuffer + slot
        /// interrupt aggregator and is the only display chip on this machine.
        /// </remarks>
        public IDisplayChip Display => _rbv;

        /// <summary>
        /// Writes absolute pointer positions into the System's low-memory cursor globals.
        /// </summary>
        private readonly MacLowMemoryPointer _absolutePointer;

        /// <summary>
        /// True while the host wants absolute pointer delivery instead of ADB deltas.
        /// </summary>
        private bool _absolutePointerEnabled = true;

        /// <summary>
        /// True while the host should keep its own cursor visible over the display.
        /// </summary>
        private bool _showHostCursor;

        /// <summary>Apple Sound Chip.</summary>
        public AppleSoundChip Asc => _asc;

        /// <summary>
        /// Audio mixer for this machine. The host audio driver pulls
        /// <see cref="SoundMixer.Render(float[], int, int)"/> on its audio callback thread.
        /// </summary>
        public SoundMixer Mixer => _soundMixer;

        /// <inheritdoc/>
        ISoundMixer IAudioMachine.Mixer => _soundMixer;

        /// <summary>On-board NCR5380 SCSI host adapter (faithful SCSIBus-driven variant, IIci stride-0x10 decode).</summary>
        public NCR5380SCSI Scsi => _scsi;

        /// <summary>Shared SCSI bus the host adapter + target devices live on.</summary>
        public SCSIBus ScsiBus => _scsiBus;

        /// <summary>
        /// On-board SCSI controller card: the NCR5380 host adapter together with the SCSI bus it
        /// drives, presented as the single scheduler-driven card and owner of the pseudo-DMA pump.
        /// </summary>
        public MacScsiController ScsiController => _scsiController;

        /// <summary>SCSI ID reserved for the host adapter (initiator).</summary>
        public const byte HostScsiId = 7;

        /// <summary>Maximum SCSI target IDs (8 slots, 0-7 — host occupies 7).</summary>
        public const int MaxScsiTargets = 8;

        /// <summary>Slot ID exposed by <see cref="MachineBase.Storage"/> for SCSI HDD mounts.</summary>
        public const string ScsiSlotId = "scsi";

        /// <summary>Slot ID exposed by <see cref="MachineBase.Storage"/> for floppy mounts (SWIM1).</summary>
        public const string FloppySlotId = "floppy";

        /// <summary>
        /// Maximum floppy drives — the Mac IIci has an internal SuperDrive and can
        /// take a second (external) 3.5" floppy, so two units (0 = internal, 1 = external).
        /// </summary>
        public const int MaxFloppyDrives = 2;

        /// <summary>IWM floppy controller at $50016000–$50017FFF.</summary>
        public SWIM1Controller Iwm => _iwm;

        /// <summary>ADB bus state machine (HLE keyboard + mouse).</summary>
        public ADBBus AdbBus => _adbBus;

        /// <summary>Apple 342S0440-B ADB Modem — bridges VIA1 newaction (PB4-5) + shift register (CB1/CB2) + PB3 IRQ to the ADB bus.</summary>
        public AppleADBModem AdbModem => _adbModem;

        /// <summary>
        /// MacRTC (343-0042-B with 256-byte PRAM) — bit-serial pins driven by
        /// VIA1 ORB bits 0/1/2 per MAME maciici.cpp:382-384. Earlier port
        /// removed this on a misreading of the legacy MacIIciMemory.cs;
        /// re-added because the IIci ROM's RTC init reads through this chip.
        /// </summary>
        public MacRTC Rtc => _rtc;

        /// <summary>68882 FPU attached to the 030 CPU.</summary>
        public MC68881 Fpu => _fpu;

        /// <summary>True while the ROM overlay maps over 0x00000000.</summary>
        public bool OverlayEnabled => _overlayEnabled;


        /// <summary>Boot-patch state — exposed for tests.</summary>
        public MacIIciBootPatches BootPatches => _bootPatches;

        #endregion Properties

        #region Constructors

        /// <summary>Default constructor — 8 MB RAM, 13" RGB monitor.</summary>
        public MacIIciMachine() : this(new MacIIciMachineConfig()) { }

        /// <summary>Construct with explicit configuration.</summary>
        public MacIIciMachine(MacIIciMachineConfig config) : this(config, Build(config)) { }

        private MacIIciMachine(MacIIciMachineConfig config, BuildBundle b)
            : base(b.Bus, b.Cpu)
        {
            _config = config;
            _monitorType = config.MonitorType;
            _via1PortAStrap = (byte)config.ModelId;   // VIA1 Port A model-ID strap (see MacModelId)
            _bus = b.Bus;

            // The IIci runs 32-bit clean, so no address masking is needed to reach low memory.
            _absolutePointer = new MacLowMemoryPointer(b.Bus, 0xFFFF_FFFFu);
            _cpu = b.Cpu;
            _ram = b.Ram;
            _ramBankB = b.RamBankB;
            _via1 = b.Via1;
            _scc = b.Scc;
            // A modem on either port: its carrier reaches CTS (HSKi) only, the line the Macintosh uses
            // (Nuget/TODO.md item 18). Clocks from the Guide to the Macintosh Family Hardware, 2nd
            // edition (1990), Figure 10-5 (page 369): RTxCA is 3.672 MHz (through the GLUE while
            // VIA1 PA3 sync is low), and PCLK and RTxCB share one line, "7.38336 MHz on Macintosh
            // IIci, 3.672 MHz on other models".
            _serialPorts = new MacSccSerialPorts(_scc, CharacterDevices,
                new RetroCore.Adapters.Console.Zilog.Z8530ModemCable(
                    RetroCore.Adapters.Console.Zilog.Z8530ModemSignal.CarrierDetect, RetroCore.Adapters.Console.Zilog.Z8530ModemSignal.None,
                    7_383_360.0, 3_672_000.0, 7_383_360.0,
                    () => (DeviceScheduler ?? throw new InvalidOperationException("The machine has no scheduler yet, so the modem has no time.")).CurrentTime.Nanoseconds) { Network = base.Ethernet });
            _rbv = b.Rbv;
            _asc = b.Asc;
            _scsi = b.Scsi;
            _scsiBus = b.ScsiBus;
            DebugBuses.Register("SCSI", BusKind.Scsi, _scsiBus);   // discoverable by the bus-debug UI / tests
            // The on-board SCSI controller card (NCR5380 host adapter + its bus) was built in Build()
            // so the pseudo-DMA DRQ windows could be wired to its synchronous pump. It is the
            // scheduler-registered "controller card" (like Sun3SIBoard); its tick advances the chip
            // and then clocks the bus so target devices' timers advance too.
            _scsiController = b.ScsiController;
            _iwm = b.Iwm;
            _adbBus = b.AdbBus;
            _adbModem = b.AdbModem;
            _rtc = b.Rtc;
            _fpu = b.Fpu;

            // ── Battery-backed PRAM persistence ───────────────────────────────
            // The Mac RTC's 256-byte PRAM holds the user's settings (startup sound volume, time zone,
            // AppleTalk config, ...). On real hardware a coin cell keeps it alive across power-off; here
            // the framework persists it to <machine-home>/Nvram/pram.bin. Register the chip and restore
            // any saved image NOW (before the first boot) so the ROM reads back the user's settings. The
            // RTC's Reset() preserves PRAM (battery-backed), so the host's post-load Reset won't wipe it.
            RegisterNonVolatileMemory(_rtc);
            LoadNonVolatileMemory();

            // ── Audio ────────────────────────────────────────────────────────
            // Build the sound mixer and register the ASC. AddChip() calls
            // _asc.SetSampleRate(AudioSampleRate) + RegisterWithSoundMixer(this), so the ASC pushes
            // one mono sample per output frame on each scheduler tick (the ASC is scheduled at
            // AudioSampleRate below). The generic SDL host discovers IAudioMachine.Mixer and pulls
            // Render() on its audio thread — no host-side wiring needed.
            _soundMixer = new SoundMixer(sampleRate: AudioSampleRate, bufferSize: 512);
            _soundMixer.AddChip(_asc);

            _bootPatches = new MacIIciBootPatches(_bus, _ram);
            _overlayEnabled = true;

            // Unmapped reads return 0x00 across the WHOLE bus — no per-address
            // bus-error policy — matching MAME 0.244's IIci (generic memory model,
            // m_unmap=0; no auto bus-error on unmapped access; the only IIci BERR is
            // the explicit SCSI-timeout pulse, a device path). A null handler keeps
            // the silent return-default behaviour.
            //
            // This 0x00 default is critical on two paths proven against the MAME
            // oracle: (1) the ROM's early POST machine-classifier reads I/O-space
            // gaps (e.g. 0x50F02xxx between VIA1 and SCC, 0x50F21C00 near the RBV) to
            // build a hardware signature — 0xFF there matched a "class 5" diagnostic
            // descriptor and routed the boot into the SCC serial Test Manager;
            // (2) the NuBus/empty-slot probe (DiagTest8E_NuBus_Probe) reads 0x00 and
            // rejects the slot by its byte-lanes pattern. See the NuBus const block.
            _bus.SetUnmappedAccessHandler(null, defaultByte: 0x00);

            // Connect RBV to system RAM for framebuffer access (the IIci uses
            // main RAM as VRAM).
            _rbv.SetVRAM(_ram, _ram.Length);
            _rbv.InitializeDisplay();
            // Pin the framebuffer scanout base to main-RAM offset 0 — FIXED hardware
            // state, set once. Per MAME rbv.cpp screen_update (reads m_ram_ptr offset 0)
            // and maciici.cpp set_ram_info() (passes the RAM base): the IIci built-in
            // video always scans from offset 0; the PMMU maps the logical framebuffer
            // (0xFBB08000) there. NOT chased from the ScrnBase low-memory global.
            _rbv.SetVramBaseAddress(0);

            // ── VIA1 CONTROL LINES (CA1/CA2/CB1/CB2) — MAME maciici.cpp parity ──────
            // Per-line map (matches MAME's maciixi_base wiring). "wired" = modelled here.
            //   CA1  in   RBV 60.15 Hz VBL tick  → SetCa1   (MAME rbv via6015→write_ca1, :602). wired
            //   CA2  in   RTC clock-out (CKO, ~1 Hz one-second) → SetCa2Input
            //             (MAME m_rtc->cko_cb()→write_ca2, :524).                      TODO: not yet wired.
            //   CB1  in   ADB modem bit-clock → SetCb1
            //             (MAME adbmodem via_clock_callback→write_cb1, :628).          TODO: not yet wired.
            //   CB2  io   ADB modem data ↔ VIA1 CB2 / shift register
            //             (MAME adbmodem via_data_callback→write_cb2 :629, and
            //              via1 cb2_handler→adbmodem set_via_data :632).               Modelled via the
            //             VIA1 shift register (OnShiftOutput / QueueShiftInput) instead
            //             of the raw CB2 line; see the SR wiring below. The explicit
            //             CB1/CB2 control-line path is still TODO for 100% MAME parity.
            // IRQ  out  VIA1 master IRQ → field_interrupts (MAME irq_handler→via_irq). wired (OnInterruptChanged).
            //
            // Wire RBV 60.15 Hz VBL tick to VIA1 CA1.
            // On real hardware the RBV drives a ~60 Hz signal on VIA1 CA1 (IFR bit 4).
            // The ROM enables CA1 interrupt in VIA1 IER to get the 60 Hz system clock
            // tick (cursor blink, Time Manager, SoundManager, etc.). A falling edge
            // on CA1 triggers the interrupt (PCR bit 0 = 0 = negative edge).
            // Implemented via SetCa1: raise then drop for a clean falling edge.
            // The RBV exposes its 60.15 Hz VBL tick through the DisplayChipBase OnVsync
            // event (fired by VSync() at the VBL assert edge in RBV.Tick()). It fires
            // twice per frame — rising (active==true) then falling (active==false). Take
            // the RISING edge for the VIA1 CA1 system tick, matching MAME maciici.cpp:602
            // (rbv via6015_callback → via1 write_ca1).
            _rbv.OnVsync += active =>
            {
                if (!active)
                    return;

                // The framebuffer scanout base is FIXED (set once via SetVramBaseAddress(0)
                // above) — it is NOT chased from ScrnBase each VBL. The only job here is the
                // 60.15 Hz CA1 system tick: a clean falling edge on VIA1 CA1, matching MAME
                // maciici.cpp:602 (rbv via6015_callback → via1 write_ca1).
                _via1.SetCa1(true);
                _via1.SetCa1(false);
            };

            // Wire interrupt aggregation per legacy FieldInterrupts().
            _via1.OnInterruptChanged += asserted =>
            {
                _via1Interrupt = asserted;
                FieldInterrupts();
            };
            _rbv.OnInterruptChanged += asserted =>
            {
                _rbvInterrupt = asserted;
                FieldInterrupts();
            };
            _scc.OnInterruptChanged += asserted =>
            {
                _sccInterrupt = asserted;
                FieldInterrupts();
            };
            // Level-triggered IRQ RE-PRESENTATION. The MC68030 clears its internal
            // PendingInterruptLevel the instant it ACCEPTS an autovector interrupt, then
            // fires OnInterruptAcknowledged. But the VIA1 / RBV / SCC IRQ lines are LEVEL
            // signals that stay asserted until the handler clears the source — so the IPL
            // must be re-presented. Re-running FieldInterrupts on every ack re-asserts the
            // highest still-pending chip level (the CPU has just raised its mask to that
            // level in ProcessInterrupt, so the re-presented IRQ stays masked until the
            // handler clears the source or an RTE lowers the mask). Mirrors Sun3Machine's
            // _cpu.OnInterruptAcknowledged wiring. Without this, a level IRQ the handler
            // does not fully clear in one pass is silently dropped until some other chip
            // happens to toggle FieldInterrupts.
            _cpu.OnInterruptAcknowledged += OnCpuInterruptAcknowledged;
            // NCR5380SCSI uses the legacy `OnInterrupt` event (BoolOutput delegate),
            // not the modern-variant `OnInterruptChanged`. The SCSI IRQ routes
            // through the RBV pseudo-VIA IFR (bit 0x08) so it is gated by the RBV
            // IER mask — exactly like MAME's rbv::scsi_irq_w (maciici.cpp). The
            // RBV's OnInterruptChanged handler (wired above) drives _rbvInterrupt +
            // FieldInterrupts once the aggregate IRQ state settles. Previously this
            // OR-ed directly into _rbvInterrupt, bypassing the IER masking (and the
            // `|=` could leave the level stuck asserted).
            _scsi.OnInterrupt += asserted =>
            {
                _rbv.SetSCSIIRQ(asserted);
            };

            // ASC IRQ routes through the RBV pseudo-VIA IFR (bit 0x10), matching
            // MAME's m_asc->irqf_callback -> rbv::asc_irq_w. Previously the ASC
            // interrupt was not wired into the RBV at all.
            _asc.OnInterruptChanged += asserted =>
            {
                _rbv.SetASCIRQ(asserted);
            };

            // ── SCSI storage-slot registration ────────────────────────────
            // Expose a SCSI HDD slot through MachineBase.Storage so the host
            // can mount disk images via the standardised StorageSlotRegistry
            // API. Each mount creates a SCSIFullDevice on the bus at the
            // target ID + plugs the host's Stream in as the storage backend.
            _scsiTargets = new SCSIFullDevice?[MaxScsiTargets];

            // Force-load the Devices.SCSI module so SCSIDeviceFactory.HardDiskFactory
            // is wired before the first CreateWiredScsiTarget call. Register() is
            // idempotent; the [ModuleInitializer] in Devices.SCSI also handles the
            // pre-loaded case, but an explicit call here guarantees the hook is
            // present even when the .NET module loader hasn't touched any type in
            // that assembly yet (e.g. the host never references Devices.SCSI). This
            // is the SAME self-wiring pattern Sun4mMachine.RegisterScsiStorageSlot
            // uses — it makes the machine self-sufficient instead of depending on
            // the host to wire the factory.
            SCSIConfigurableHDDRegistration.Register();

            Storage.RegisterSlot(
                new StorageSlotDescriptor(
                    slotId: ScsiSlotId,
                    mediaCategory: MachineMediaType.HardDisks,
                    maxUnits: MaxScsiTargets - 1, // unit N maps to SCSI ID N; ID 7 reserved for host
                    description: "Mac IIci SCSI HDDs (IDs 0-6, ID 7 reserved for host adapter)",
                    fileExtensions: new[] { ".img", ".hfv", ".dsk" }),
                mountHandler: MountScsiStream,
                mountFileHandler: MountScsiFile,
                unmountHandler: UnmountScsiTarget,
                isMountedHandler: IsScsiTargetMounted);

            // ── Floppy storage-slot registration ──────────────────────────
            // Expose a 3.5" floppy slot through MachineBase.Storage, IDENTICAL in
            // structure to the SCSI registration above. Each mount loads the image
            // into the shared MachineStorageManager (controllerId "floppy0") and
            // wires the single SWIM1 controller's block callbacks to it, so the
            // floppy uses the one storage backend like every other block device.
            // (The GCR data path that actually serves nibbles is deferred — see
            // the floppy phase 2 TODO in SWIM1Controller's data-register read.)
            _floppyMounted = new bool[MaxFloppyDrives];
            WireFloppyController();
            Storage.RegisterSlot(
                new StorageSlotDescriptor(
                    slotId: FloppySlotId,
                    mediaCategory: MachineMediaType.Disks,
                    maxUnits: MaxFloppyDrives, // unit 0 = internal SuperDrive, unit 1 = external
                    description: "Mac IIci 3.5\" floppy (SWIM1; 400K/800K/1.44M)",
                    fileExtensions: new[] { ".dsk", ".img" }),
                mountHandler: MountFloppyStream,
                mountFileHandler: MountFloppyFile,
                unmountHandler: UnmountFloppyDrive,
                isMountedHandler: IsFloppyDriveMounted);

            // Wire VIA1 Port B writes per MAME maciici.cpp:377-385 (via_out_b).
            // CORRECTION from the previous wiring: the legacy
            // MacIIciMemory.VIA1_OnIOWrite was WRONG — it routed all Port B
            // bits to ADBModem.WritePortB and skipped the RTC entirely.
            // ── VIA1 PORT A / PORT B BIT MAP (per MAME maciici.cpp
            //    via_in_a/via_out_a/via_in_b/via_out_b; cross-checked NetBSD viareg.h) ──
            //
            // Quick-reference connection grid (this machine vs MAME maciici.cpp). "dir" is
            // the direction the IIci ROM normally programs; "status" = how it is modelled.
            //   line  dir  signal / bit meaning                       MAME ref           status
            //   PA0   in   boot strap (1=normal boot, 0=diagnostic)   via_in_a    :339    wired (strap 0xC7)
            //   PA1   in   model-ID bit 0                             via_in_a    :339    wired
            //   PA2   in   model-ID bit 1                             via_in_a    :339    wired
            //   PA3   in   unused (0)                                 -                   -
            //   PA4   in   model-ID bit 2 (0=IIci, 1=IIfx)            via_in_a    :339    wired
            //   PA5   out  floppy head select -> SWIM ss_w            via_out_a   :364    wired
            //   PA6   in   model-ID bit 3                             via_in_a    :339    wired
            //   PA7   in   SCC strap                                  via_in_a    :339    wired
            //   PB0   io   RTC serial data                            via_out/in_b:383/349 wired
            //   PB1   out  RTC clock                                  via_out_b   :384    wired
            //   PB2   out  RTC chip-enable (active LOW)               via_out_b   :382    wired
            //   PB3   in   ADB interrupt (1=idle, 0=asserted)         via_in_b    :353    wired
            //   PB4   out  ADB newaction state bit0 (reads back HIGH) via_out_b   :380    wired + pull-up
            //   PB5   out  ADB newaction state bit1 (reads back HIGH) via_out_b   :380    wired + pull-up
            //   PB6   out  sound buffer select                        -                   output-only
            //   PB7   in   mouse Y                                    -                   input (reads 0)
            //   CA1   in   RBV 60.15 Hz VBL tick -> SetCa1            rbv via6015 :602    wired
            //   CA2   in   RTC clock-out (CKO, ~1 Hz) -> SetCa2Input  rtc cko_cb  :524    TODO (not wired)
            //   CB1   in   ADB modem bit-clock -> SetCb1              adbmodem    :628    TODO (not wired)
            //   CB2   io   ADB modem data (via shift register here)   adbmodem :629/632   partial (SR, not CB2 line)
            //   IRQ   out  master IRQ -> field_interrupts             irq_handler :563    wired (OnInterruptChanged)
            //
            // PORT A — model-ID strap + floppy head-select. Read as an INPUT strap
            // (MacIIciMachineConfig.Via1PortAStrap, default 0xC7); only PA5 is a CPU
            // output. Bits (1 = the bit is set in the 0xC7 IIci strap):
            //   PA0  in   1  BOOT STRAP — must be 1 for a normal boot; if the ROM reads
            //                it as 0 it enters the serial diagnostic Test Manager
            //                (mac68k "ground PA0 to force diagnostic mode").
            //   PA1  in   1  model-ID bit 0.
            //   PA2  in   1  model-ID bit 1.
            //   PA3  in   0  unused.
            //   PA4  in   0  model-ID bit 2 — 0 = IIci, 1 = IIfx.
            //   PA5  out  -  floppy head select (hdsel → SWIM ss_w); via_out_a.
            //   PA6  in   1  model-ID bit 3 (IIci/IIfx).
            //   PA7  in   1  SCC strap.
            //   => IIci PA input = 0xC7 = PA7|PA6|PA2|PA1|PA0, PA4=0 (IIsi would be 0x97).
            //
            // PORT B — RTC (343-0042-B) + ADB serial. Bit map (matches MAME via_out_b /
            // via_in_b, maciici.cpp:347-385, cross-checked NetBSD viareg.h). "dir" is the
            // direction the IIci ROM normally programs in DDRB (POST DDRB = 0x77):
            //   PB0  in/out  RTC serial DATA — out: _rtc.SetDataIn(PB0); in: _rtc.DataOut→bit0.
            //   PB1  out     RTC CLOCK (_rtc.SetClock).
            //   PB2  out     RTC CHIP-ENABLE — ACTIVE LOW (PB2=0 → selected); MAME ce_w.
            //   PB3  in      ADB INTERRUPT — reads 1 (0x08) when NO ADB IRQ pending, 0 when
            //                AppleADBModem asserts IRQ. MAME: via_in_b |= 0x08 if !adb_irq.
            //   PB4  out     ADB newaction state bit 0 (ADBModem.SetViaState = (PB>>4)&3).
            //   PB5  out     ADB newaction state bit 1.
            //   PB6  out     sound buffer select.
            //   PB7  in      mouse Y (input; not otherwise modeled).
            //
            // CRITICAL: an OUTPUT pin reads back its DRIVEN level. The POST classifier
            // (ROM 0x4080321A) forces DDRB to all-input and samples the port to build the
            // machine-ID signature; output pins (PB1/2/4/5/6) must still read their last
            // ORB value, so the readable Port B "pin state" is composed in
            // UpdateVia1PortBInput as (ORB & DDRB) | (external-inputs & ~DDRB). Feeding only
            // the two input pins (PB0/PB3) lost the PB4/5 ADB-state bits, broke the
            // signature, and routed the boot into the SCC Test-Manager.
            _via1.OnPortBOutput += (data, mask) =>
            {
                // Cache what the CPU drove (ORB) + the direction mask (DDRB) so the pin
                // state reflects output pins on a subsequent input-forced read.
                _via1PortBOut = data;
                _via1PortBDdr = mask;
                // Per NetBSD viareg.h: PB0=DB1O_rTCData, PB1=DB1O_rTCCLK,
                // PB2=DB1O_rTCEnb. The 343-0042-B's chip-enable (CE) pin is
                // ACTIVE LOW — when PB2=0 the chip is selected, when PB2=1
                // it is deselected. MAME maciici.cpp:382 passes BIT(data,2)
                // directly to ce_w (state=1 → disabled). Our SetEnable takes
                // a logical "is the chip enabled" bool, so we must INVERT
                // the bit-2 read: SetEnable(true) when PB2=0.
                // ORDER IS CRITICAL — match MAME maciici.cpp:382-384 (ce_w, data_w, clk_w):
                // set chip-enable FIRST, then data, then clock. A single Port-B write often
                // enables CE (PB2→0) AND produces the first clock edge in the SAME write; if we
                // processed the clock before CE, the RTC's ShiftData early-returns (CE not yet
                // asserted) and the FIRST serial bit is dropped — rotating every byte by one bit
                // in BOTH directions (the IIci POST sent RTC cmd 0xC1 but our RTC decoded 0x83 =
                // 0xC1 rol 1, read the wrong register, and failed ROM+0x0B2B4 cmpi #0xA8).
                _rtc.SetEnable((data & 0x04) == 0); // bit2=0 → CE LOW → chip enabled
                _rtc.SetDataIn((data & 0x01) != 0); // PB0 = RTC serial data
                _rtc.SetClock((data & 0x02) != 0);  // PB1 = RTC clock (edge sampled AFTER CE/data)
                _adbModem.SetViaState((byte)((data >> 4) & 0x03));
                UpdateVia1PortBInput();
            };

            // VIA1 Port A — PA5 is the floppy HEAD-SELECT (SEL) line out to the SWIM/drive.
            // SEL is the 4th address bit when the .Sony driver selects a Sony disk register
            // and chooses the upper/lower head when reading. (PA0-PA2 are the model-ID strap
            // INPUT; PA5 is a CPU output — see the Port-A pin table above.) MAME maciici.cpp
            // routes via_out_a bit 5 to the floppy hdsel; mirror that to SWIM.SetHeadSelect.
            _via1.OnPortAOutput += (data, mask) =>
            {
                _iwm.SetHeadSelect((data & 0x20) != 0); // PA5 = head select (SEL)
            };

            // VIA1 shift register → AppleADBModem (host → modem byte stream).
            // The MOS6522 fires OnShiftOutput each time it completes shifting
            // a byte out via CB2; we hand that byte to the modem state machine.
            _via1.OnShiftOutput += b => _adbModem.OnByteFromHost(b);

            // AppleADBModem → VIA1 shift register (modem → host byte stream).
            // PIC firmware: wire the FAITHFUL bit-level path — each CB1 active edge shifts one CB2 bit
            // into the VIA SR (ExternalShiftInBit), so the byte completes exactly on the 8th edge and the
            // SR IRQ fires hardware-exact + rate-independent (fixes the real-PIC-rate InitADB deadlock the
            // whole-byte inject caused). HLE modem keeps the whole-byte inject (it has no CB1/CB2 bits).
            if (_adbModem is AppleADBModemPic picModemBitWire)
            {
                picModemBitWire.OnShiftBitToHost += bit => _via1.ExternalShiftInBit(bit);

                // Host→firmware command bytes: the firmware reads them LIVE off the VIA shift register, one bit
                // per its own CB1 edge (OnPullHostBit → ExternalShiftOutBit), exactly like the real wired-AND
                // CB2 line. The host VIA's SR mode (shift-out = sending a command) is the authoritative
                // sender/receiver discriminator — the GI NMOS PIC1654S port has no real TRIS, so the modem
                // cannot tell direction from the PIC side. The host still gets its instant SR interrupt on the
                // SR write (it uses a timed delay, not a per-bit wait). Without this the firmware read the
                // idle CB2 line (= 0xFF), bit-banged a bogus "Talk addr 15", never probed the keyboard/mouse,
                // and the InitADB scan never drained at the real PIC rate.
                _via1.ExternalShiftOutEnabled = true;
                picModemBitWire.OnPullHostBit += () => _via1.ExternalShiftOutBit();

                // VIA1 CB2 output → modem CB2-in (the bidirectional data line the firmware reads on RB3).
                // MAME wires via1.cb2_handler → adbmodem::set_via_data; SetVia1Cb2 applies MAME's fast-CPU
                // race-fix (latch only when the PIC's last CB1 was 0). This is the CB2-line direction the
                // whole-byte SR model omitted — without it the firmware reads a stale CB2 level, decodes
                // the wrong TALK register, and the InitADB device-scan never settles at the real PIC rate.
                _via1.OnCb2Output += level => picModemBitWire.SetVia1Cb2(level);

                // Calibrate the ADB line-level decode to the FIRMWARE's real bit-bang widths (measured in
                // PIC-instruction-step units, the timebase AppleADBModemPic.Clock feeds LineChangeW). The
                // defaults are 2 MHz-tick-derived and never frame the firmware's commands at the real rate.
                ApplyFirmwareRateAdbCalibration(_adbBus);
            }
            else
            {
                _adbModem.OnDataToHost += b => _via1.QueueShiftInput(b);
            }

            // AppleADBModem IRQ output → VIA1 PB3 (active LOW).
            // The modem asserts IRQ to signal "I have a response byte ready"
            // or "an ADB device just sent an autopoll event". The IIci ROM
            // polls PB3 (and unmasks it as a VIA1 input edge in some configs).
            _adbModem.OnIrqChanged += asserted =>
            {
                _adbIrqAsserted = asserted;
                UpdateVia1PortBInput();
            };

            // Cpu clock: 25 MHz on real hardware. Set 0 = no throttling
            // (the legacy machine ran free; pace is driven by the host frame loop).
            // Free-running: paced elsewhere, so the throttle stays off — but the machine still
            // DECLARES its hardware clock, which is what CpuClockHz is for.
            CpuClockHz = NominalCpuClockHz;
            _cpu.ClockSpeed = 0;

            // Attach the 68882 FPU AFTER ctor wiring so the CPU sees its state.
            _fpu.AttachTo(_cpu);

            // ── Symbol provider (DAP source-level debugging) ──────────────
            // Load MacintoshIIci.symmap (Apple MPW 3.5 ROM map, made by
            // the RetroCoreLabs MacTest project) from the machine's data
            // folder (Machines/Macintosh/Symbols) so DAP
            // stack frames, symbolList, and module enumeration return real
            // Apple ROM symbols (GOOFYDOEJECT, GOTM, PMGRDISPATCH, ...)
            // instead of raw hex PCs. The .symmap holds ROM-relative
            // offsets; baseAddress=0x40000000 promotes them to the CPU
            // view where the ROM is mapped. When the file is not installed
            // the machine runs without names and says so in the log.
            _cpu.SymbolProvider = LoadRomSymbolProvider();

            // ── Device scheduler ──────────────────────────────────────────────
            // Clock VIA1 at its real asynchronous rate (783.36 kHz) instead of once
            // per CPU instruction. The DeviceScheduler fires _via1.Clock() (== Tick())
            // every ~32 CPU cycles; the Run loop drives ProcessTick once per cycle
            // (CYCLE_ACCURATE build => ExecuteOneSafe returns the cycle count). This is
            // the fix for the spurious VIA1 Timer-2 interrupt that derailed the boot.
            // The scheduler is driven one tick per INSTRUCTION, so it is told the rate the CPU
            // actually delivers ticks at, not the 25 MHz cycle clock. Everything registered by
            // frequency below keeps its correct rate relative to guest time, because the scheduler
            // derives each interval from this figure. See AverageCyclesPerInstruction.
            EnableDeviceScheduler(SchedulerTimebaseHz);
            RegisterDeviceByFrequency(_via1, Via1ClockHz, "VIA1 (R65NC22 @ C7M/10 = 783.36 kHz)");

            // ── RBV (built-in video + pseudo-VIA) — VSYNC / live two-phase VBL ────────
            // The RBV's VBL is a LIVE raster signal: asserted for ~10% of each frame
            // (VblBlankDuration = VblTickInterval/10) then NEGATED for the rest. That
            // sub-frame granularity is REQUIRED for BOTH boot paths:
            //   • the interrupts-masked "wait for VBL" busy-poll at RAM 0x56D6 (spins
            //     until VBL reads negated — needs VBL to auto-negate each frame), AND
            //   • the Level-2 VBL interrupt (VBL must stay asserted across many
            //     instruction boundaries for the CPU to take it).
            // So the RBV cannot be registered at a literal 60.15 Hz (one Tick/frame).
            // Instead it ticks its internal VblTickInterval counter at a SUB-FRAME rate:
            // RBV.SchedulerTickHz = VblTickInterval * 60.15 Hz, so one full
            // VblTickInterval-count = one frame and VBL fires at the correct 60.15 Hz.
            //
            // DO NOT use RegisterDeviceByInterval(_rbv, 1): that ticks the RBV once per
            // CPU cycle (the scheduler base = NominalCpuClockHz = 25 MHz), making VBL fire at
            // 25 MHz / 20000 = 1250 Hz — ~20x too fast. That re-enters the Level-2 VBL
            // ISR before it finishes, storming the interrupt and hanging the host (black
            // screen, unresponsive commands). RegisterDeviceByFrequency at SchedulerTickHz
            // (~1.203 MHz -> ~21 CPU cycles/tick) keeps VBL at ~60.15 Hz.
            RegisterDeviceByFrequency(_rbv, RBV.SchedulerTickHz, "RBV (built-in video + pseudo-VIA, 60.15 Hz VSYNC)");

            // On-board SCSI controller card — scheduler-driven like every other chip. The card's
            // tick advances the NCR5380 host adapter and then clocks the whole SCSI bus (host
            // adapter + every mounted target), keeping the chip itself pure (it does NOT reach out
            // and tick the bus). The 5380 is asynchronous (no clock input on real hardware —
            // REQ/ACK-driven), so the tick rate is an emulation-granularity choice, not a fidelity
            // one: we tick at the scheduler base (one tick per CPU cycle) so the bus is serviced
            // between the ROM's register polls and timer-gated transitions (all 0-tick at
            // clockspeed 0) resolve promptly. This is what lets a selected target's bus-settle timer
            // fire and assert BSY so the IIci ROM's SELECT handshake completes and blocks are
            // actually read (verified by Diag_ScsiBoot_TargetReadProbe). Signal-gated handshakes
            // (REQ/ACK) wait on bus signals regardless of tick rate, so the high rate is safe.
            RegisterDeviceByFrequency(_scsiController, NominalCpuClockHz, "Mac SCSI controller (NCR5380 host adapter + SCSI bus)");

            // ── More chips migrated off per-instruction hand-ticking onto the scheduler ──
            // Each at its real MAME clock. These three are cadence-safe to migrate:
            //   ASC  — Tick() makes one sample per call from the wavetable/FIFO state and pushes
            //          it to the mixer; nothing in it gates the boot (MacIIciSoundTests).
            //   SCC  — its baud-rate generators are programmed by the guest ASSUMING PCLK = C7M,
            //          so ticking at the real C7M is more correct than the old per-instruction rate.
            //   RTC  — Tick() only advances the real-time seconds counter; the serial register
            //          interface the POST uses is VIA-driven (event-based), and CKO is not wired,
            //          so the tick cadence does not affect boot.
            // (SWIM1 floppy + ADB-PIC stay hand-ticked below: their timing constants — GcrByteTicks,
            //  SpinupTicks, _picStepsPerTick — are calibrated to the per-instruction cadence and need
            //  re-tuning + floppy/ADB re-validation before they can move to a real clock.)
            // The ASC is scheduled at the AUDIO OUTPUT rate (not its C15M bus clock): each tick must
            // produce exactly one mixer sample (PushSample), and the chip internally upsamples its
            // ~22.257 kHz sample clock to this rate. Ticking at C15M (15.67 MHz) would push 355x too
            // many samples and overrun the mixer ring. The ASC has no other tick-rate-dependent
            // behaviour (register reads/writes are CPU-driven), so the audio rate is the correct clock.
            RegisterDeviceByFrequency(_asc, AudioSampleRate, "ASC (Apple Sound Chip @ 44.1 kHz audio output rate)");
            RegisterDeviceByFrequency(_scc, C7MHz, "Z8530 SCC serial (@ C7M = 7.83 MHz)");
            RegisterDeviceByFrequency(_rtc, RtcClockHz, "RTC 343-0042 (@ 32.768 kHz watch crystal)");

            // SWIM1 floppy at its real C15M clock. Its Tick() is cadence-tolerant: the GCR read
            // shift register only assembles the NEXT track byte AFTER the previous one was consumed
            // (the `_gcrByteReady` gate), so a faster tick just lowers byte-ready latency — it
            // cannot outrun the .Sony driver or lose bytes — and the spin-up countdown is a short
            // "drive becomes ready" threshold. GcrByteTicks / SpinupTicks therefore stay as short
            // minimum delays rather than needing re-tuning for the new rate.
            RegisterDeviceByFrequency(_iwm, C15MHz, "SWIM1 floppy (@ C15M = 15.67 MHz)");

            // ADB-PIC modem scheduler rate. HISTORY: this used to tick at the CPU clock (every cycle)
            // because the OLD modem ran 4 PIC instructions per tick — so a coarser rate ran the firmware
            // too fast and diverged the InitADB shift handshake. That is NO LONGER the case: the modem
            // now advances the PIC at its real 921.6 kHz silicon rate via a fractional accumulator
            // (AppleADBModemPic.Clock), which makes the handshake RATE-INDEPENDENT — Diag_AdbHandshake_
            // LockstepVsRealRate shows the same modem→host byte count (≈103) at 25 MHz / 6.25 MHz /
            // 1.96 MHz tick rates. Ticking every cycle is therefore pure waste: it forced the device
            // scheduler to run a full device scan EVERY cycle (the fast-path skip never engaged), which
            // — multiplied by the VIA E-clock penalty — dropped the machine below real time (audio
            // under-runs). Tick at ~2× the PIC rate instead (≈1.84 MHz, still ≥2 modem ticks per PIC
            // instruction for fine sync) so the scheduler can skip ~13 cycles between ADB ticks.
            // config.AdbModemSchedulerHz still overrides for the ADB-timing diagnostics.
            //
            // DEFAULT = the real PIC instruction rate (AdbPicInstrHz = 921.6 kHz), matching MAME's
            // reference model: apple/adbmodem.cpp:50 instantiates PIC1654S(config, m_maincpu,
            // 3.6864_MHz_XTAL) and the PIC executes at XTAL/4 = 921.6 kHz, ONE instruction per device
            // step on the shared timeline — there is NO host-side oversampling, and ADB line timing is
            // measured in PIC cycles (adbmodem.cpp:168, m_maincpu->total_cycles()). Our shim advances
            // the modem by the real elapsed-cycle delta (AdbModemSchedulerShim.Clock), so firing it
            // once per PIC instruction (≈ every NominalCpuClockHz/AdbPicInstrHz ≈ 27 host cycles) reproduces
            // exactly one PIC step per firing — the same cadence as MAME. The previous NominalCpuClockHz
            // default fired a full device-scan EVERY 68030 cycle (25M/s) just to nudge the PIC ~0.0369
            // of an instruction, which dropped the machine far below real time. (A coarser/finer
            // firing rate is correctness-neutral now — Diag_AdbHandshake_LockstepVsRealRate shows the
            // modem->host byte count is unchanged across rates — but 1x the PIC rate is the faithful
            // one.)
            double adbModemHz = _config.AdbModemSchedulerHz > 0.0 ? _config.AdbModemSchedulerHz : AdbPicInstrHz;
            RegisterDeviceByFrequency(new AppleADBModemScheduler(() => _adbModem), adbModemHz,
                $"ADB modem PIC (342S0440-B @ {adbModemHz / 1_000_000.0:F3} MHz scheduler tick)");

            Reset();

            Logger.Log($"[MacIIci] Initialized: {_config.RamBytes / (1024 * 1024)} MB RAM, model={_config.ModelId} (PA strap 0x{(byte)_config.ModelId:X2}), monitor={_config.MonitorType} (sense 0x{(byte)_config.MonitorType:X2})",
                       Logger.LogLevel.Machine);
        }

        // Push the VIA1 Port B "pin state" into the 6522 input register, modelling
        // MAME 0.244's via6522 input_pb() EXACTLY (apple/maciici.cpp via_in_b @ :347-357
        // + machine/6522via.cpp input_pb @ :587-603).
        //
        // ── VIA1 Port B pin map (Apple "Guide to Macintosh Family Hardware" 2nd Ed,
        //    Table 4-14 p.171; direction = on a IIci at the classifier sample) ──
        //   PB0  rtcData   — RTC serial data, BIDIRECTIONAL. As INPUT reads RTC DataOut.
        //   PB1  rtcCLK    — RTC data clock, OUTPUT (CPU -> RTC).
        //   PB2  /rtcEnb   — RTC chip enable, OUTPUT, ACTIVE LOW (0 = RTC selected).
        //   PB3  vFDBint   — ADB interrupt, INPUT, ACTIVE LOW (1 = /ADB.INT not asserted).
        //   PB4  vFDesk1   — ADB state ST0, OUTPUT (CPU -> ADB transceiver).
        //   PB5  vFDesk2   — ADB state ST1, OUTPUT (CPU -> ADB transceiver).
        //   PB6  /Par.En   — parity-check enable, OUTPUT (IIci parity option; absent here).
        //   PB7  /Par.Err  — parity error, INPUT (IIci parity option; absent here).
        //
        // MAME's readable Port B value is:
        //   pb  = m_in_b & ~DDRB;                       // m_in_b power-on = 0xFF
        //   if (DDRB != 0xFF) pb &= via_in_b();          // <-- input pins AND-masked by handler
        //   pb |= ORB & DDRB;                            // output pins read their driven level
        // where via_in_b() returns ONLY (PB3 /ADB.INT level) | (PB0 RTC data) — i.e. it
        // sets at most bits 3 and 0; it NEVER sets bits 4/5/6/7. So on a 6522, any Port B
        // pin configured as an INPUT and not driven by the handler reads 0 (the handler
        // AND-mask clears it), NOT a pull-up 1.
        //
        // PREVIOUS BUG (removed 2026-06-10): this method OR-ed in 0x30 ("PB4/PB5 pull-up")
        // on the belief that the ADB lines idle HIGH and that MAME read 0x38 here. That is
        // WRONG: PB4/PB5 are OUTPUTS (CPU drives the ADB state), and MAME's input_pb()
        // AND-masks input pins by via_in_b() (max 0x09), so MAME reads PB4/PB5 = 0 when
        // they are inputs. The 0x30 was a non-MAME fabrication. We now feed exactly what
        // MAME's handler returns.
        private void UpdateVia1PortBInput()
        {
            // via_in_b(): PB0 = RTC DataOut, PB3 = 0x08 when /ADB.INT is NOT asserted
            // (active-low IRQ reads 1). These are the ONLY bits the IIci VIA1 Port B
            // input handler drives — matching MAME via_in_b (maciici.cpp:347-357).
            byte rtcBit = (byte)(_rtc.DataOut ? 0x01 : 0x00);          // PB0
            byte irqBit = (byte)(_adbIrqAsserted ? 0x00 : 0x08);       // PB3 (active low)
            // PB4-7 read back the ADB transceiver STATE nibble. MAME 0.244 via_in_b:
            //   val |= m_macadb->get_adb_state() << 4;
            // Before ADB init the state is NOTINIT (4) -> PB6 = 1 (0x40). This is REQUIRED by the
            // POST machine classifier: signature byte s2 (VIA1 Port B, all-input) must be 0x48 =
            // ADB-state 0x40 | ADB-IRQ-clear 0x08, which selects the NORMAL class-0x04 box-ID. A
            // IIci that reads PB6=0 here gets a diagnostic box-ID and boots to the SCC monitor.
            byte adbStateBits = (byte)((_adbModem.TransceiverState << 4) & 0xF0);
            byte handler = (byte)(rtcBit | irqBit | adbStateBits);
            // Feed the RAW external pin value (the via_in_b handler bits: PB0 RTC, PB3 /ADB.INT)
            // — NOT pre-composed with ORB/DDRB. The VIA's Port B read already does
            //   (DDRB & ORB) | (~DDRB & PortBInput)
            // using the CURRENT DDRB. Pre-composing here baked in a STALE DDRB, so when the ROM's
            // machine classifier forces DDRB=0 and reads Port B all-input (BuildHardwareSignature
            // ROM+0x321A, signature byte s2), it got back the old ORB OUTPUT bits (0xBF) instead
            // of the live pin level (0x08). That flipped the hardware signature 0xC7BF0000 ->
            // wrong class-0x05 descriptor -> the SCC diagnostic monitor instead of normal boot.
            // MAME's via_in_b returns only the handler bits and lets the 6522 do the DDR compose.
            _via1.SetPortBInput(handler);
        }

        #endregion Constructors

        #region Bus construction

        private readonly struct BuildBundle
        {
            public readonly SystemBus.SystemBus Bus;
            public readonly MC68KCpu Cpu;
            public readonly byte[] Ram;
            public readonly MOS6522VIA Via1;
            public readonly Z8530SCC Scc;
            public readonly RBV Rbv;
            public readonly AppleSoundChip Asc;
            public readonly NCR5380SCSI Scsi;
            public readonly SCSIBus ScsiBus;
            public readonly MacScsiController ScsiController;
            public readonly SWIM1Controller Iwm;
            public readonly ADBBus AdbBus;
            public readonly AppleADBModem AdbModem;
            public readonly MacRTC Rtc;
            public readonly MC68881 Fpu;

            public readonly byte[] RamBankB;

            public BuildBundle(SystemBus.SystemBus bus, MC68KCpu cpu, byte[] ram, byte[] ramBankB,
                               MOS6522VIA via1, Z8530SCC scc, RBV rbv, AppleSoundChip asc,
                               NCR5380SCSI scsi, SCSIBus scsiBus, MacScsiController scsiController, SWIM1Controller iwm, ADBBus adbBus, AppleADBModem adbModem, MacRTC rtc, MC68881 fpu)
            {
                Bus = bus;
                Cpu = cpu;
                Ram = ram;
                RamBankB = ramBankB;
                Via1 = via1;
                Scc = scc;
                Rbv = rbv;
                Asc = asc;
                Scsi = scsi;
                ScsiBus = scsiBus;
                ScsiController = scsiController;
                Iwm = iwm;
                AdbBus = adbBus;
                AdbModem = adbModem;
                Rtc = rtc;
                Fpu = fpu;
            }
        }

        private static BuildBundle Build(MacIIciMachineConfig config)
        {
            // RAM is ONE contiguous physical block 0x00000000..RamBytes-1, installed
            // exactly as MAME installs it (apple/maciici.cpp: m_ram->set_default_size("2M")
            // + install_ram(0, size-1)). The RBV binds MAIN RAM as the framebuffer via
            // set_ram_info(ram_pointer, ram_size) (maciici.cpp:187), so the visible screen
            // is a region INSIDE main RAM. MAME rbv.cpp screen_update scans straight from
            // m_ram_ptr offset 0 (the PMMU maps the logical framebuffer 0xFBB08000 there) —
            // there is NO separate phys-0 framebuffer aperture and NO second bank window.
            // Our RBV mirrors this: SetVRAM(_ram) + SetVramBaseAddress(0) — a FIXED scanout
            // base, NOT chased from the ScrnBase low-memory global.
            //
            // WHY NOT BANKED (the bug this replaces, fixed 2026-06-10): an earlier layout
            // put Bank A at phys 0 (with a phys-0 framebuffer aperture) and Bank B at phys
            // 0x04000000, on the belief the IIci ROM relied on a banked physical decode.
            // That diverged from MAME and corrupted the 68030 page table the ROM builds:
            // it placed the 24-bit ROM window at logical 0x880000 instead of 0x800000, so a
            // ROM-resource master pointer (32-bit 0x4086C3E0, masked to 24-bit 0x86C3E0 by
            // the Memory Manager) fell into an UNMAPPED hole and bus-errored at
            // HandleValidator (ROM+0xDBAE, ~18.58M instr) -> DiagMon. With contiguous RAM
            // the page table maps 0x86C3E0 -> ROM (the 24-bit ROM window at 0x800000) and
            // the boot survives to Boot_AttemptBoot, exactly as MAME does. Proven by the
            // MAME oracle: MemTop (low-mem 0x0108) at Boot_AttemptBoot = 0x00200000 (2 MB),
            // ROMBase (0x02AE) = 0x40800000, and MAME reaches ROM+0x2FC with no disk.
            byte[] ram = new byte[config.RamBytes];
            byte[] ramBankB = System.Array.Empty<byte>();   // banking removed; kept for BuildBundle shape

            // VIA1 — Mac IIci stride-0x200 register layout. Chip lives at
            // its canonical 16-byte window 0..0xF; GappedAddressDecoder
            // translates the Mac address.
            MOS6522VIA via1 = new MOS6522VIA("VIA1");
            via1.SetAddressRange(0u, 0xFu);

            // SCC — IIci uses ab_dc pin ordering (channelPin=1 / dataCommandPin=2,
            // per legacy MacIIciMemory.cs:93).
            Z8530SCC scc = new Z8530SCC("SCC", channelPin: 1, dataCommandPin: 2);
            scc.SetAddressRange(SccReadStart, SccReadEnd);
            // Note: an earlier port carried a `scc.EnableAutoLoopback = true`
            // global override here. That was a hack — the IIci ROM POST
            // enables WR14.LocalLoopback explicitly during its self-test and
            // disables it afterwards, exactly as the Z8530 datasheet expects.
            // The chip-level Local Loopback path now drives the loopback by
            // itself when the BIOS sets WR14 bit 4; no override needed.

            // ASC at 0x50014000-0x50015FFF.
            AppleSoundChip asc = new AppleSoundChip("ASC", AppleSoundChip.ChipVariant.ASC);
            asc.SetAddressRange(AscStart, AscEnd);

            // RBV at 0x50024000-0x50027FFF — installed via GappedAddressDecoder
            // because the pseudo-VIA registers are at +0x200 stride? Actually the
            // RBV implementation already masks the offset with 0x000FFFFF and
            // dispatches based on the raw byte offset, so a direct attach works.
            // RBV is now a DisplayChipBase (MemoryBase-derived) — its address window
            // is established in the constructor (start + length), so the separate
            // SetAddressRange() call the old ChipBase-derived RBV needed is gone. The
            // bus reads StartAddress/EndAddress from the chip when InstallDevice runs.
            RBV rbv = new RBV(RbvStart, RbvEnd - RbvStart + 1, "RBV", (byte)config.MonitorType);

            // SCSI — IIci decode (stride 0x10, reg = (offset >> 4) & 7).
            // Per legacy MacSCSI.cs:206: "Mac IIci SCSI register decode:
            // stride 0x10 (16 bytes per register), Register select: reg = (offset >> 4) & 7".
            // Chip lives at canonical 0..7 window; GappedAddressDecoder bridges.
            // Faithful SCSIBus-driven NCR5380 (the same variant Sun3SIBoard uses).
            // The chip is the initiator at ID 7; target devices plug into the
            // SCSIBus separately via SCSIDeviceFactory.Create(...).
            SCSIBus scsiBus = new SCSIBus();
            NCR5380SCSI scsi = new NCR5380SCSI(scsiBus, HostScsiId, 0);
            scsi.SetAddressRange(0u, 7u);

            // The on-board SCSI controller CARD wraps the NCR5380 host adapter + its bus. It is the
            // scheduler-registered "controller card" (like Sun3SIBoard) whose tick advances the chip
            // and then clocks the bus; it also owns the synchronous pseudo-DMA pump the DRQ windows
            // call (the chip alone cannot advance a target — the bus must be clocked too).
            MacScsiController scsiController = new MacScsiController(scsi, scsiBus);

            // SWIM1 floppy controller at $50016000-$50017FFF. The Mac IIci uses the
            // SWIM (Super Woz Integrated Machine), NOT the older IWM — matching MAME
            // (maciici.cpp: SWIM1(config, m_fdc, C15M)). The register decode is
            // identical, (address-base) >> 9 & 0xF (16 regs, stride 0x200). The
            // constructor takes (startAddress, length, name) — no SetAddressRange.
            SWIM1Controller iwm = new SWIM1Controller(IwmStart, IwmEnd - IwmStart + 1, "SWIM1");
            iwm.ClockHz = SWIM1Controller.ClockHz15M; // C15M: the SWIM's FCLK on the IIci board

            // ADB — bus + Apple 342S0440-B modem. NOT memory-mapped; wired via
            // VIA1 PB4-5 (newaction), CB1/CB2 (shift register), and PB3 (IRQ).
            // Older revision of this port wired the CUDA chip (ADBModem) here —
            // CUDA is used by IIsi/LC/Quadra, NOT the IIci. The IIci uses the
            // older PIC1654S-based AppleADBModem (342S0440-B).
            ADBBus adbBus = new ADBBus("ADBBus");
            // ── ADB modem implementation select (HLE vs real PIC firmware) ──
            // Both variants are interchangeable behind the SAME VIA1 wiring below
            // (newaction / shift register / IRQ) because AppleADBModemPic subclasses
            // AppleADBModem and drives the identical events. The boot-diff between them
            // is a UNIT TEST (two machines), never live-runtime comparison.
            // PicFirmware is the DEFAULT (it is the only modem that currently completes the
            // ROM's InitADB VIA1 CB1/CB2 shift handshake — see Diag_AdbPicFirmware_BootProgress).
            // The 342S0440-B image is proprietary Apple firmware, so it is SUPPLIED alongside
            // the ROM (config.AdbPicFirmware), never bundled. When it is absent we fall back to
            // the HLE modem so the machine still constructs — but note the HLE handshake does NOT
            // yet drain the ADB scan, so the boot parks in InitADB (ROM+0xA8E6) until either the
            // firmware is provided or the firmware-free HLE modem is built (deferred task).
            AppleADBModem adbModem;
            bool wantPic = config.AdbModem == AdbModemImplementation.PicFirmware;
            bool havePic = config.AdbPicFirmware != null && config.AdbPicFirmware.Length > 0;
            if (wantPic && havePic)
            {
                // The PIC1654S is Harvard (internal program ROM); give it a dedicated empty
                // bus purely to satisfy CpuBase — it is never used for instruction fetch.
                ISystemBus picBus = new RetroCore.SystemBus.SystemBus();
                // PIC step rate. DEFAULT = the REAL 921.6 kHz silicon rate (AdbPicInstrHz / NominalCpuClockHz ≈
                // 0.0369 PIC instructions per 68030 cycle) — accurate, real-time, and ~2-3x faster than the
                // old over-tick band-aid. InitADB now COMPLETES at this real rate: the ROM's ADB-busy wait
                // (ROM+0xA8E6, btst #5 of low-mem 0x15D) clears because ADB_ServiceDeviceScan drains its
                // pending-address mask. The fix that unblocked it: the host VIA shift-register holds its
                // shift-out WINDOW open until the firmware has clocked all 8 command bits out (the SR
                // interrupt is deferred to ExternalShiftOutBit's 8th bit, not faked instantly), and the
                // firmware reads the command LIVE off the VIA SR over the wired-AND CB2 line (the GI NMOS
                // port has no TRIS, so the host VIA's SR mode is the sender/receiver discriminator). At the
                // old instant-IFR the host closed the window after ~38 cycles, long before the 108x-slower
                // firmware could read — so the command never arrived and the scan never drained. A caller may
                // still pass AdbPicInstrPerHostTick (e.g. 4.0) to force the old over-tick for comparison tests.
                double picRate = config.AdbPicInstrPerHostTick > 0.0
                    ? config.AdbPicInstrPerHostTick
                    : (AdbPicInstrHz / SchedulerTimebaseHz);
                adbModem = new AppleADBModemPic(picBus, adbBus, config.AdbPicFirmware!,
                    picInstrPerHostTick: picRate, name: "AppleADBModemPic");
            }
            else
            {
                if (wantPic)
                {
                    Logger.Log(
                        "[MacIIci] ADB: PicFirmware selected but no 342S0440-B image supplied — " +
                        "falling back to HLE ADB modem. The boot will park in InitADB (ROM+0xA8E6) " +
                        "until the firmware is provided (config.AdbPicFirmware) or the firmware-free " +
                        "HLE modem is implemented.",
                        Logger.LogLevel.Machine);
                }
                adbModem = new AppleADBModem(adbBus, "AppleADBModem");
            }

            // MacRTC (343-0042-B, 256-byte PRAM). Pin-driven by VIA1 ORB
            // bits 0/1/2 per MAME maciici.cpp:382-384. NOT memory-mapped.
            MacRTC rtc = new MacRTC("MacRTC", isBigPram: true);
            // Deterministic boot: the IIci ROM bit-bangs the RTC seconds counter
            // over VIA1 PB0/1/2 during early init, so a host-wall-clock read
            // (MacRTC.UseHostClock default true → DateTimeOffset.UtcNow) feeds a
            // DIFFERENT value into POST on every run — the ONLY non-deterministic
            // input in an otherwise deterministic boot, which makes the boot path
            // (and the open MMU-enable fault) irreproducible run-to-run. Pin the
            // RTC to its deterministic internal counter (seeded from
            // MacRTC.DefaultSeconds, advanced only by Clock/Tick) so every boot is
            // bit-identical. Re-enable host time once boot reaches the desktop and
            // a "wrong date" dialog actually matters.
            rtc.UseHostClock = false;

            // 68882 FPU stub — attached after CPU construction.
            MC68881 fpu = new MC68881(FpuType.MC68882);

            // Bus construction. Install RAM as the canonical full address space.
            // ROM at 0x40000000 + boot overlay at 0x00000000 are installed via
            // InstallOverlay AFTER MachineBuilder.Build() so LoadRom() can re-use
            // the same code path.
            MemoryBuilder memBuilder = new MachineBuilder()
                .WithCpuType(CpuArchitecture.MC68000)
                .Memory()
                    .Ram(RamStart, RamStart + config.RamBytes - 1u, ram, "RAM");

            // Attach chips. Every IIci I/O chip is decoded by MAME with
            // .mirror(0x00F00000) (apple/maciici.cpp:411-419) — address bits
            // 20-23 are don't-care, so each chip answers at sixteen aliased
            // windows 0x50000000, 0x50100000, ... 0x50F00000. The ROM addresses
            // I/O through both the bare 0x500xxxxx base and the 0x50Fxxxxx form
            // (e.g. it stashes 0x50000204 in USP), so we reproduce the mirror
            // generically via the fluent .Device(...).Mirror(IoMirror) — the
            // builder-level equivalent of MAME's map(...).mirror(mask) (installs a
            // MirrorDecoder, same as the old post-Build AttachMirroredMemoryDevice).
            // VIA1 + SCSI still go through GappedAddressDecoder for their strided
            // register decode; the mirror wraps that.
            const uint IoMirror = 0x00F00000u;
            memBuilder = memBuilder
                .Device(new GappedAddressDecoder(via1, Via1Start, Via1End, shift: 9, mask: 0xF), "VIA1").Mirror(IoMirror)
                // VIA1 alternate decode window at $50040000-$50041FFF (same chip,
                // second map entry) — per MAME maciici.cpp:419, also mirrored.
                .Device(new GappedAddressDecoder(via1, Via1AltStart, Via1AltEnd, shift: 9, mask: 0xF), "VIA1-Alt").Mirror(IoMirror)
                // NOTE (2026-06-09): both former VIA1 decode aliases were REMOVED — they
                // were added by a prior session on the (inverted) belief that the POST
                // machine-classifier wanted them, but MAME 0.244 proves both ranges are
                // UNMAPPED gaps that read open-bus 0x00, and removing them is what selects
                // the machine class the IIci actually boots as:
                //   - +0x2000  (0x50F02000-0x50F03FFF): the machine-ID signature builder
                //     (ROM 0x4080321A) reads the paired chip's Port A at 0x50F03E00;
                //     aliasing VIA1 there returned 0xC7 instead of 0x00, corrupting the
                //     signature.
                //   - +0x20000 (0x50F20000-0x50F21FFF): the address-decode walking-bit
                //     self-test (ROM 0x40003124) reads VIA1 IER back at 0x50F21C00; on real
                //     hardware/MAME that alias does NOT exist, so the readback is 0x00 and
                //     the probe selects the booting machine class (disc 0x05). Aliasing VIA1
                //     there made the probe "pass" and select the wrong class (disc 0x04),
                //     routing the early diagnostic gate (ROM 0x008EC) into the SCC Test
                //     Manager. MAME's narrow map keeps ONLY base 0x50F00000 + the +0x40000
                //     alias (0x50F40000, Via1Alt, maciici.cpp:419).
                // See DOCS/MAME_TestManager_Divergence_Investigation.md §10-§12.
                .Device(scc, "SCC").Mirror(IoMirror)
                .Device(asc, "ASC").Mirror(IoMirror)
                .Device(new GappedAddressDecoder(scsi, ScsiStart, ScsiEnd, shift: 4, mask: 0x7), "SCSI").Mirror(IoMirror)
                // SCSI pseudo-DMA windows — two of them per MAME maciici.cpp:413,415.
                // Both route any byte access through NCR5380SCSI.dma_r/dma_w.
                .Device(new ScsiDrqWindow(scsiController, ScsiDrqLowStart, ScsiDrqLowEnd, "SCSI-DRQ-Low"), "SCSI-DRQ-Low").Mirror(IoMirror)
                .Device(new ScsiDrqWindow(scsiController, ScsiDrqHighStart, ScsiDrqHighEnd, "SCSI-DRQ-High"), "SCSI-DRQ-High").Mirror(IoMirror)
                .Device(rbv, "RBV").Mirror(IoMirror)
                .Device(iwm, "SWIM1").Mirror(IoMirror);

            SystemBus.SystemBus bus = memBuilder.Build();
            MC68KCpu cpu = new MC68KCpu(bus, CpuLevel.M68030);
            return new BuildBundle(bus, cpu, ram, ramBankB, via1, scc, rbv, asc, scsi, scsiBus, scsiController, iwm, adbBus, adbModem, rtc, fpu);
        }

        #endregion Bus construction

        #region ROM loading

        /// <summary>
        /// Install a Mac IIci ROM image. The ROM is installed at 0x40000000
        /// with the standard mirror-mask coverage across 0x40000000-0x4FFFFFFF,
        /// and as a toggleable overlay at 0x00000000 while
        /// <see cref="OverlayEnabled"/> is true. Supported sizes: 512 KB.
        /// </summary>
        public bool LoadRom(byte[] romBytes)
        {
            if (romBytes == null) throw new ArgumentNullException(nameof(romBytes));

            _romSize = (uint)romBytes.Length;

            // ROM at 0x40000000 — installed as a RomBootOverlayTrigger device
            // (not as a plain InstallOverlay) so the FIRST read from anywhere
            // in the ROM region disables the boot overlay. Matches legacy
            // MacIIciMemory.DisableOverlay which fired inside ReadMemory on
            // any addr >= 0x40000000. Catches the exception-vector case where
            // the CPU reads ROM bytes via VBR before PC is reloaded.
            // Per MAME maciici.cpp the 512 KB ROM mirrors across the full
            // 16 MB region 0x40000000-0x4FFFFFFF. The Mac IIci reset vector
            // lives in the high half of the mirror (PC = 0x4080002A); a
            // device that claims only the literal 512 KB window would miss
            // it. Set mirrorWindowEnd to 0x4FFFFFFF so any read in the 16 MB
            // window goes through the trigger.
            _romTrigger = new RomBootOverlayTrigger(romBytes, RomStart, "ROM",
                mirrorWindowEnd: 0x4FFFFFFFu);
            _romTrigger.OnFirstRead += DisableBootOverlay;
            _bus.AttachMemoryDevice(_romTrigger);

            // Boot overlay at 0x00000000 — toggleable.  Cleared by
            // DisableBootOverlay() on first ROM access.
            int overlayWindow = (int)Math.Min(_romSize, _config.RamBytes);
            byte[] overlayBytes = new byte[overlayWindow];
            Array.Copy(romBytes, 0, overlayBytes, 0, overlayWindow);
            _bus.InstallOverlay(RamStart, RamStart + (uint)overlayWindow - 1, overlayBytes,
                                readOnly: true, name: "ROM-Overlay", enabled: _overlayEnabled);

            Logger.Log($"[MacIIci] ROM installed: {_romSize / 1024} KB at 0x{RomStart:X8}",
                       Logger.LogLevel.Machine);
            return true;
        }

        /// <summary>
        /// Helper that walks the host's media root (per the machine's
        /// <see cref="MediaDirectoryAttribute"/>s of type
        /// <see cref="MachineMediaType.Firmware"/>) and loads the first
        /// matching file by checksum or filename. Wraps the standardised
        /// <see cref="MachineBase.TryLoadFirmwareByChecksum"/>
        /// loader landed by commit <c>5d1e4c89d</c>.
        /// </summary>
        /// <param name="romsRoot">Filesystem root chosen by the host
        /// (typically the player's machine-config directory).</param>
        /// <returns>True if a Mac IIci ROM was located and installed.</returns>
        public bool TryLoadRomFromDirectory(string romsRoot)
        {
            // 1) Honour an explicit ROM Manager override (roms.override.json) first — the user pinned
            //    a specific dump. This is the ONLY change from the legacy path; auto-detection below
            //    is untouched, so default boot is identical.
            System.Collections.Generic.IReadOnlyList<RomSlotResult> resolved = RomManager.Resolve(typeof(MacIIciMachine));
            for (int i = 0; i < resolved.Count; i++)
            {
                RomSlotResult slot = resolved[i];
                if (string.Equals(slot.Slot, "rom", StringComparison.OrdinalIgnoreCase)
                    && slot.State == RomSlotState.Overridden
                    && slot.Data != null && slot.Data.Length > 0)
                {
                    Logger.Log($"[MacIIci] Loading ROM from override {slot.ResolvedPath} ({slot.Data.Length / 1024} KB)", Logger.LogLevel.Machine);
                    TryLoadAdbFirmwareFromDirectory(romsRoot);
                    return LoadRom(slot.Data);
                }
            }

            // 2) Default: robust checksum scan (any filename). Per legacy MacRomLoader.CHECKSUM_MAC_IIci.
            if (MachineBase.TryLoadFirmwareByChecksum(typeof(MacIIciMachine),
                    romsRoot, MacIIciRomChecksum, out byte[] data, out string foundPath))
            {
                Logger.Log($"[MacIIci] Loading ROM from {foundPath} ({data.Length / 1024} KB, checksum match)",
                           Logger.LogLevel.Machine);
                // Option (B): the proprietary 342S0440-B ADB-modem firmware is supplied
                // ALONGSIDE the ROM (never bundled in the package). If present, swap the HLE
                // modem for the real PIC firmware so the ADB transaction completes and the
                // machine boots past InitADB.
                TryLoadAdbFirmwareFromDirectory(romsRoot);
                return LoadRom(data);
            }
            return false;
        }

        /// <summary>
        /// Look for the 342S0440-B ADB-modem firmware image (<c>342s0440-b.bin</c>) next to the
        /// ROM and, if found, swap the HLE ADB modem for the real PIC firmware in place.
        /// </summary>
        /// <param name="dir">Directory to search (and a few common sub-folders).</param>
        /// <returns><see langword="true"/> when the firmware was found and the PIC modem is active.</returns>
        public bool TryLoadAdbFirmwareFromDirectory(string dir)
        {
            const string FwName = "342s0440-b.bin";
            string[] candidates =
            {
                System.IO.Path.Combine(dir, FwName),
                System.IO.Path.Combine(dir, "ROMs", FwName),   // canonical ROM subfolder (RetroCorePaths.RomsSubfolder)
                System.IO.Path.Combine(dir, "Firmware", FwName),
                System.IO.Path.Combine(dir, "Adb", FwName),
            };
            for (int i = 0; i < candidates.Length; i++)
            {
                if (!System.IO.File.Exists(candidates[i])) continue;
                try
                {
                    byte[] fw = System.IO.File.ReadAllBytes(candidates[i]);
                    if (TryEnablePicFirmware(fw))
                    {
                        Logger.Log($"[MacIIci] ADB: loaded PIC firmware from {candidates[i]} ({fw.Length} bytes) — real 342S0440-B modem active.",
                                   Logger.LogLevel.Machine);
                        return true;
                    }
                }
                catch (System.Exception ex)
                {
                    Logger.Log($"[MacIIci] ADB: failed to load PIC firmware from {candidates[i]}: {ex.Message}", Logger.LogLevel.Machine);
                }
            }
            return false;
        }

        /// <summary>
        /// Calibrate the ADB line-level decode (<see cref="ADBBus"/>) to the 342S0440-B firmware's REAL
        /// bit-bang pulse widths, measured in PIC-instruction-step units — the timebase the LLE modem feeds
        /// <c>LineChangeW</c> (1 PIC step = 1 ADB tick in <c>AppleADBModemPic.Clock</c>). The chip's default
        /// thresholds are 2 MHz-tick-derived and far too wide to ever frame the firmware's command at the real
        /// 921.6 kHz rate, so the keyboard/mouse never respond.
        /// </summary>
        /// <remarks>
        /// Measured widths (RealRom_Boot_AdbCommandDecodeTrace / _EngagedAdbEdgeWidths): attention-low ≈489,
        /// sync/start-high ≈247, command bit cells ≈ 11/22 low + 11/20 high (a "1" = short-low/long-high, a
        /// "0" = long-low/short-high). The RECEIVE thresholds frame those; the SEND half-cell widths
        /// (CalShort/CalLong) drive the device RESPONSE back at the same cell rate the firmware samples.
        /// </remarks>
        /// <param name="adb">The ADB bus whose calibration to set.</param>
        private static void ApplyFirmwareRateAdbCalibration(ADBBus adb)
        {
            // The measured firmware bit widths live with the bus so every Mac with this transceiver
            // (the IIci, the SE) applies the same calibration.
            adb.ApplyPicFirmwareCalibration();
        }

        /// <summary>
        /// Swap the HLE ADB modem for the firmware-backed PIC modem in place, re-wiring the
        /// modem→VIA1 events onto the new instance. The VIA1→modem direction reads the
        /// <see cref="_adbModem"/> field on every access, so it auto-routes to the new modem.
        /// </summary>
        /// <param name="firmware">The 342S0440-B PIC1654S program image (1024 bytes).</param>
        /// <returns><see langword="true"/> when the PIC modem is now active (or already was).</returns>
        public bool TryEnablePicFirmware(byte[] firmware)
        {
            if (firmware == null || firmware.Length == 0) return false;
            if (_adbModem is AppleADBModemPic) return true; // already running the firmware

            // The PIC1654S is Harvard (internal program ROM); a dedicated empty bus satisfies
            // CpuBase and is never used for instruction fetch.
            ISystemBus picBus = new RetroCore.SystemBus.SystemBus();
            // Real 921.6 kHz silicon rate (InitADB completes at the real rate now — see the build-time
            // construction site for the full explanation of the shift-out-window fix).
            AppleADBModemPic pic = new AppleADBModemPic(picBus, _adbBus, firmware,
                picInstrPerHostTick: AdbPicInstrHz / SchedulerTimebaseHz, name: "AppleADBModemPic");

            // Re-subscribe the modem→host events (the host→modem direction auto-routes via the field).
            // Faithful bit-level shift (see the build-time wiring): each CB1 edge shifts one CB2 bit into
            // the VIA SR, instead of the timing-sensitive whole-byte inject.
            pic.OnShiftBitToHost += bit => _via1.ExternalShiftInBit(bit);
            // Host→firmware command bytes: firmware reads them live off the VIA SR (see build-time wiring).
            _via1.ExternalShiftOutEnabled = true;
            pic.OnPullHostBit += () => _via1.ExternalShiftOutBit();
            // VIA1 CB2 output → modem CB2-in with MAME's set_via_data clock-phase race-fix (see build-time).
            _via1.OnCb2Output += level => pic.SetVia1Cb2(level);
            // Calibrate the ADB line-level decode to the firmware's PIC-step bit-bang widths (see build-time).
            ApplyFirmwareRateAdbCalibration(_adbBus);
            pic.OnIrqChanged += asserted =>
            {
                _adbIrqAsserted = asserted;
                UpdateVia1PortBInput();
            };

            _adbModem = pic;
            pic.Reset();
            return true;
        }

        /// <summary>
        /// Subscribed to <see cref="RomBootOverlayTrigger.OnFirstRead"/>. Fires
        /// exactly once on the first read from the ROM region (0x40000000+),
        /// then unsubscribes via the trigger's internal latch. Mirrors legacy
        /// <c>MacIIciMemory.DisableOverlay</c>.
        /// </summary>
        private void DisableBootOverlay()
        {
            if (!_overlayEnabled) return;
            _overlayEnabled = false;
            _bus.SetOverlayEnabled("ROM-Overlay", false);
        }

        #endregion ROM loading

        #region SCSI storage-slot handlers

        /// <summary>Mount handler for stream-based SCSI HDD images.</summary>
        private bool MountScsiStream(int unit, System.IO.Stream image, string name, bool readOnly)
        {
            // A disk going on or off the bus is outside work for the sleeping SCSI card.
            _scsiController.Wake();
            if (unit < 0 || unit >= MaxScsiTargets || unit == HostScsiId) return false;
            if (_scsiTargets[unit] != null) return false; // already mounted

            byte[] bytes;
            if (image is System.IO.MemoryStream ms) bytes = ms.ToArray();
            else { using System.IO.MemoryStream tmp = new System.IO.MemoryStream(); image.CopyTo(tmp); bytes = tmp.ToArray(); }
            if (!StorageManager.MountFromData("scsi0", unit, name, bytes, readOnly)) return false;
            if (CreateWiredScsiTarget(unit) == null) { StorageManager.Unmount("scsi0", unit); return false; }
            Logger.Log($"[MacIIci] Mounted SCSI target {unit}: '{name}' ({(readOnly ? "RO" : "RW")})",
                       Logger.LogLevel.Machine);
            return true;
        }

        /// <summary>Mount handler for file-path-based SCSI HDD images — file-backed through the StorageManager so guest writes persist.</summary>
        private bool MountScsiFile(int unit, string path, bool readOnly)
        {
            // A disk going on or off the bus is outside work for the sleeping SCSI card.
            _scsiController.Wake();
            if (!System.IO.File.Exists(path)) return false;
            if (unit < 0 || unit >= MaxScsiTargets || unit == HostScsiId) return false;
            if (_scsiTargets[unit] != null) return false;
            if (!StorageManager.Mount("scsi0", unit, path, readOnly)) return false;
            if (CreateWiredScsiTarget(unit) == null) { StorageManager.Unmount("scsi0", unit); return false; }
            Logger.Log($"[MacIIci] Mounted SCSI target {unit}: '{System.IO.Path.GetFileName(path)}' ({(readOnly ? "RO" : "RW")})",
                       Logger.LogLevel.Machine);
            return true;
        }

        /// <summary>
        /// Create a SCSI HDD target on the bus at <paramref name="unit"/> and wire
        /// its block callbacks to the machine's <see cref="MachineBase.StorageManager"/>
        /// (the single backing store), keyed by ("scsi0", unit). Returns null when
        /// the host hasn't wired <c>SCSIDeviceFactory.HardDiskFactory</c>.
        /// </summary>
        private SCSIFullDevice? CreateWiredScsiTarget(int unit)
        {
            if (SCSIDeviceFactory.HardDiskFactory == null)
            {
                Logger.Log("[MacIIci] SCSI mount failed: SCSIDeviceFactory.HardDiskFactory is not wired by the host.",
                           Logger.LogLevel.Warning);
                return null;
            }

            SCSIDeviceConfig config = SCSIDevicePresets.Sun3Disk;
            SCSIFullDevice target = SCSIDeviceFactory.Create(_scsiBus, (byte)unit, 0, config);
            target.DeviceStart();
            target.ControllerId = "scsi0";
            target.DeviceUnit = unit;
            target.BlockReadCallback = StorageManager.ReadBlock;
            target.BlockWriteCallback = StorageManager.WriteBlock;
            target.IsMountedCallback = StorageManager.IsMounted;
            target.DeviceInfoCallback = StorageManager.GetDeviceInfo;
            _scsiTargets[unit] = target;
            return target;
        }

        /// <summary>
        /// Unmount handler — clears the local tracking slot. NOTE: the
        /// <c>SCSIBus.RemoveDevice</c> entry point is internal to
        /// <c>Buses.SCSI</c>; the underlying <see cref="SCSIFullDevice"/>
        /// stays attached to the bus until the next machine <see cref="Reset"/>.
        /// Re-mounting on the same SCSI ID after unmount requires either a
        /// machine reset or InternalsVisibleTo from Buses.SCSI to this
        /// package. Documented in TODO.md.
        /// </summary>
        private bool UnmountScsiTarget(int unit)
        {
            // A disk going on or off the bus is outside work for the sleeping SCSI card.
            _scsiController.Wake();
            if (unit < 0 || unit >= MaxScsiTargets) return false;
            if (_scsiTargets[unit] == null) return false;
            StorageManager.Unmount("scsi0", unit);
            _scsiTargets[unit] = null;
            Logger.Log($"[MacIIci] Unmounted SCSI target {unit} (bus-level removal pending Reset)",
                       Logger.LogLevel.Machine);
            return true;
        }

        /// <summary>Query handler — true when a target is mounted at <paramref name="unit"/>.</summary>
        private bool IsScsiTargetMounted(int unit)
        {
            if (unit < 0 || unit >= MaxScsiTargets) return false;
            return _scsiTargets[unit] != null;
        }

        /// <summary>
        /// Test-only accessor that returns the live <see cref="SCSIFullDevice"/> wired at
        /// <paramref name="unit"/>, or <c>null</c> when nothing is mounted there.
        /// </summary>
        /// <remarks>
        /// Exposed to the test assembly (via <c>InternalsVisibleTo</c>) so the SCSI boot-probe
        /// diagnostic can wrap the target's <see cref="SCSIFullDevice.BlockReadCallback"/> and
        /// observe whether the IIci ROM's boot scan actually SELECTs the target and issues a
        /// READ for block 0 — the decisive "controller works, image lacks an Apple partition
        /// map" confirmation. NOT part of the public machine surface.
        /// </remarks>
        /// <param name="unit">
        /// SCSI ID / storage unit (0–6; ID 7 is reserved for the host adapter).
        /// </param>
        /// <returns>
        /// The mounted target device, or <c>null</c> if <paramref name="unit"/> is out of range
        /// or no image is mounted there.
        /// </returns>
        internal SCSIFullDevice? GetMountedScsiTargetForTest(int unit)
        {
            if (unit < 0 || unit >= MaxScsiTargets) return null;
            return _scsiTargets[unit];
        }

        #endregion SCSI storage-slot handlers

        #region Floppy storage-slot handlers

        // These mirror the SCSI storage-slot handlers above in structure — the
        // differences are the controllerId string ("floppy0"), the per-unit
        // tracking array (_floppyMounted) and that the one SWIM1 controller (_iwm)
        // carries BOTH drives itself: its drive 0 reads unit 0 and its drive 1 reads
        // unit 1, and the ROM picks the drive with the IWM drive-select bit. So the
        // controller is wired to the storage backend ONCE (WireFloppyController) and
        // a mount only has to tell the drive that its disk changed.

        /// <summary>
        /// Bind the SWIM1's block callbacks to the machine's <see cref="MachineBase.StorageManager"/>
        /// under controller id "floppy0", once, at construction. Mirrors <see cref="CreateWiredScsiTarget"/>.
        /// The chip's drive <c>n</c> reads unit <c>n</c>; a guest EJECT comes back through
        /// <see cref="OnFloppyEjectedByGuest"/>.
        /// </summary>
        private void WireFloppyController()
        {
            _iwm.ControllerId = "floppy0";
            _iwm.BlockReadCallback = StorageManager.ReadBlock;
            _iwm.BlockWriteCallback = StorageManager.WriteBlock;
            _iwm.IsMountedCallback = StorageManager.IsMounted;
            _iwm.DeviceInfoCallback = StorageManager.GetDeviceInfo;
            _iwm.DiskEjected += OnFloppyEjectedByGuest;
        }

        /// <summary>
        /// Mount handler for stream-based floppy images. A unit that already holds a disk takes the
        /// new one in its place — the old disk comes out and the new one goes in, as a swap does.
        /// </summary>
        private bool MountFloppyStream(int unit, System.IO.Stream image, string name, bool readOnly)
        {
            if (unit < 0 || unit >= MaxFloppyDrives) return false;

            byte[] bytes;
            if (image is System.IO.MemoryStream ms) bytes = ms.ToArray();
            else { using System.IO.MemoryStream tmp = new System.IO.MemoryStream(); image.CopyTo(tmp); bytes = tmp.ToArray(); }
            if (!StorageManager.MountFromData("floppy0", unit, name, bytes, readOnly)) return false;
            DiskChangedInDrive(unit, true);
            Logger.Log($"[MacIIci] Mounted floppy drive {unit}: '{name}' ({(readOnly ? "RO" : "RW")})",
                       Logger.LogLevel.Machine);
            return true;
        }

        /// <summary>Mount handler for file-path-based floppy images — file-backed through the StorageManager so guest writes persist.</summary>
        private bool MountFloppyFile(int unit, string path, bool readOnly)
        {
            if (!System.IO.File.Exists(path)) return false;
            if (unit < 0 || unit >= MaxFloppyDrives) return false;
            if (!StorageManager.Mount("floppy0", unit, path, readOnly)) return false;
            DiskChangedInDrive(unit, true);
            Logger.Log($"[MacIIci] Mounted floppy drive {unit}: '{System.IO.Path.GetFileName(path)}' ({(readOnly ? "RO" : "RW")})",
                       Logger.LogLevel.Machine);
            return true;
        }

        /// <summary>
        /// Record the new disk state of <paramref name="unit"/> and tell the SWIM1 drive, so it
        /// drops the track it had encoded from the old disk and arms its disk-change latch.
        /// </summary>
        private void DiskChangedInDrive(int unit, bool mounted)
        {
            _floppyMounted[unit] = mounted;
            _iwm.NotifyMediaChanged(unit);
        }

        /// <summary>Unmount handler — releases the StorageManager image and clears the tracking slot.</summary>
        private bool UnmountFloppyDrive(int unit)
        {
            if (unit < 0 || unit >= MaxFloppyDrives) return false;
            if (!_floppyMounted[unit]) return false;
            StorageManager.Unmount("floppy0", unit);
            DiskChangedInDrive(unit, false);
            Logger.Log($"[MacIIci] Unmounted floppy drive {unit}",
                       Logger.LogLevel.Machine);
            return true;
        }

        /// <summary>
        /// The guest ejected the disk (the drive's EJECT command): the disk is out, so release the
        /// image on the host side as well. Through the slot registry so the UI learns of it.
        /// </summary>
        private void OnFloppyEjectedByGuest(int drive)
        {
            Storage.Unmount(FloppySlotId, drive);
        }

        /// <summary>Query handler — true when a floppy is mounted at <paramref name="unit"/>.</summary>
        private bool IsFloppyDriveMounted(int unit)
        {
            if (unit < 0 || unit >= MaxFloppyDrives) return false;
            return _floppyMounted[unit];
        }

        #endregion Floppy storage-slot handlers

        #region Lifecycle

        /// <inheritdoc/>
        public override void Reset()
        {
            // Cold-start: fill RAM with 0xFF (matches MAME's RAM device power-on value,
            // ram.cpp:127 m_default_value=0xff; the IIci ROM's POST treats uninitialised
            // RAM as all-ones, so zero-filling diverged). Preserves ROM overlays.
            Array.Fill(_ram, (byte)0xFF);
            if (_ramBankB.Length > 0) Array.Fill(_ramBankB, (byte)0xFF);

            _overlayEnabled = true;
            _bus.SetOverlayEnabled("ROM-Overlay", true);
            _romTrigger?.Rearm();

            _via1.Reset();

            // VIA1 Port A model-ID strap bits — physical resistor pull-ups
            // on real IIci hardware. The ROM reads ORA (offset 0x1E00 in the
            // VIA register window) with DDRA=0 to identify the machine.
            //
            // Per MAME maciici_state::via_in_a() => returns 0xC7 (= bits 7,6,2,1,0):
            //   PA6 = 1  -> model ID bit 3 (IIci or IIfx)
            //   PA4 = 0  -> model ID bit 2 (clear -> IIci, not IIfx)
            //   PA2 = 1  -> model ID bit 1 (IIci, not IIfx)
            //   PA1 = 1  -> model ID bit 0 (IIci or IIfx)
            //   PA0 = 1  -> critical: must be 1 on IIci/IIfx or the ROM
            //               triggers a forced diagnostic boot over AppleTalk
            //   PA7 = 1  -> SCC-related strap on Mac II family reads
            //
            // Without this, the BIOS reads PA=0x00, fails the chip-presence
            // descriptor walk in POST_DispatchTests, and lands in the SCC
            // serial fault monitor at ROM+0x42AA4. See DOCS/BIOS_POST_Walkthrough.md
            // Phase 2.5 + the macemu reference's "Critical findings" section.
            //
            // SetPortAInput stores into regs.PortAInput; chip read path is
            // (DDRA & ORA) | (~DDRA & PortAInput). Reset zeros PortAInput, so we
            // re-apply the strap after every _via1.Reset(). The value is the
            // CPU model-ID strap selected by MacIIciMachineConfig.ModelId (default
            // MacModelId.MacIIci = 0xC7); see MacModelId for the per-pin bit layout
            // (CPU.ID0..ID3 on PA1/PA2/PA4/PA6). The effective value is held in
            // _via1PortAStrap so a runtime override (SetVia1PortAStrap) survives reset.
            _via1.SetPortAInput(_via1PortAStrap);

            _scc.Reset();
            _rbv.Reset();
            // RBV.Reset() does not clear the framebuffer scanout base, but re-pin it
            // to 0 explicitly so the fixed MAME-aligned base always survives a reset.
            _rbv.SetVramBaseAddress(0);
            _asc.Reset();
            _scsi.Reset();
            _absolutePointer.Forget();
            _adbBus.Reset();
            _adbModem.Reset();
            _rtc.Reset();

            _adbIrqAsserted = false;
            _via1Interrupt = false;
            _rbvInterrupt = false;
            _sccInterrupt = false;

            // Seed the VIA1 Port B INPUT from reset (not just on the first CPU write).
            // PB3 must read 1 (0x08 = "no ADB IRQ pending") immediately, matching MAME's
            // via_in_b (rtc->data_r() | 0x08). The ROM's early POST reads Port B before
            // it ever writes it, so the bit must already be present.
            UpdateVia1PortBInput();

            _bootPatches.Reset();

            _cpu.Reset();
            EnterStopped();
        }

        /// <summary>
        /// Sets the effective VIA1 Port A model-ID strap and applies it immediately;
        /// the value also survives <see cref="Reset"/>.
        /// </summary>
        /// <remarks>
        /// This is the raw-byte runtime equivalent of <see cref="MacIIciMachineConfig.ModelId"/>
        /// (see <see cref="MacModelId"/> for the per-model values and the CPU.ID0..ID3 bit
        /// layout). Use it to experiment with model identification at runtime.
        /// </remarks>
        /// <param name="strap">
        /// The VIA1 Port A byte to present (e.g. <c>(byte)MacModelId.MacIIfx</c>).
        /// </param>
        public void SetVia1PortAStrap(byte strap)
        {
            _via1PortAStrap = strap;
            _via1.SetPortAInput(strap);
        }

        /// <summary>
        /// Experimental lever that toggles VIA1 PA0 on the live strap. Takes effect on the
        /// next boot.
        /// </summary>
        /// <remarks>
        /// NOTE: PA0 is a <b>reserved</b> Port A pin in both MAME (<c>via_in_a</c> always
        /// returns the model-ID constant) and the Apple "Guide to Macintosh Family Hardware"
        /// (Table 4-6) — it is NOT a diagnostic strap. The old "ground PA0 to force the
        /// serial Test Manager" belief was not grounded in the reference; the real
        /// boot-vs-diagnostic decision is the machine-class descriptor scan. Retained only
        /// as a diagnostic toggle for back-compat with the retrocore-cli flag.
        /// </remarks>
        /// <param name="force">
        /// <c>true</c> clears PA0, <c>false</c> sets it.
        /// </param>
        public void ForceDiagnostic(bool force)
        {
            SetVia1PortAStrap(force ? (byte)(_via1PortAStrap & ~0x01) : (byte)(_via1PortAStrap | 0x01));
        }

        /// <summary>
        /// Presents a different CPU model ID on VIA1 Port A. Call before boot.
        /// </summary>
        /// <remarks>
        /// Strongly-typed wrapper over <see cref="SetVia1PortAStrap"/> using
        /// <see cref="MacModelId"/>. Equivalent to constructing with
        /// <see cref="MacIIciMachineConfig.ModelId"/>.
        /// </remarks>
        /// <param name="model">
        /// The model whose VIA1 Port A strap byte to present (e.g. <see cref="MacModelId.MacIIfx"/>).
        /// </param>
        public void SetModel(MacModelId model)
        {
            SetVia1PortAStrap((byte)model);
        }

        /// <summary>
        /// Re-seats the built-in-video monitor (changes resolution / color mode). Call
        /// before boot — the ROM latches the monitor sense early in POST.
        /// </summary>
        /// <remarks>
        /// Drives the RBV monitor-sense lines (see <see cref="MacMonitorType"/>) and resizes
        /// the display buffer. Equivalent to constructing with
        /// <see cref="MacIIciMachineConfig.MonitorType"/>.
        /// </remarks>
        /// <param name="monitor">
        /// The monitor to present (e.g. <see cref="MacMonitorType.Portrait15Mono"/>).
        /// </param>
        public void SetMonitorType(MacMonitorType monitor)
        {
            _monitorType = monitor;
            _rbv.SetMonitorSense((byte)monitor);
            _rbv.InitializeDisplay();
        }

        /// <summary>
        /// The monitor the machine presents on its built-in video.
        /// </summary>
        public MacMonitorType MonitorType => _monitorType;

        /// <inheritdoc/>
        public override long Run(int maxInstructions)
        {
            if (maxInstructions <= 0)
            {
                EnterStopped();
                return 0;
            }

            EnterRunning();
            long executed = 0;
            try
            {
                while (executed < maxInstructions && !StopRequested)
                {
                    int batch = Math.Min(1024, maxInstructions - (int)executed);
                    for (int i = 0; i < batch; i++)
                    {
                        // ExecuteOneSafe routes Cpu68KTrapException to the proper
                        // vector via ExceptionHandling.ProcessException. The Mac
                        // ROM uses Line-A traps (opcode 0xAxxx) extensively to
                        // call Toolbox routines via vector #10 — without Safe
                        // execution, the trap bubbles out of Run() and aborts boot.
                        // The core's cycle counts are 68000 timings only; the 68030 has its own
                        // tables (MC68030 User's Manual section 11) and none are built. So the IIci
                        // charges every instruction one scheduler tick, worth
                        // AverageCyclesPerInstruction cycles of its 25 MHz clock, whichever way the
                        // core is built (BUGS.md, "68030 instruction timing").
                        _cpu.ExecuteOneSafe();
                        int cycles = 1;
                        executed++;

                        // Advance the device scheduler one tick per CPU CYCLE (the
                        // CYCLE_ACCURATE build returns the instruction's cycle count), so
                        // scheduled chips run at their real asynchronous clock. VIA1 is
                        // registered at 783.36 kHz and so ticks every ~32 CPU cycles —
                        // matching MAME, instead of once per instruction (which made its
                        // Timer 2 underflow ~32x too fast into a spurious interrupt).
                        if (cycles < 1) cycles = 1;

                        // VIA1 E-clock access penalty: if this instruction touched the VIA, the real
                        // hardware stalled the CPU to sync with the 783 kHz E-clock — charge those extra
                        // cycles so the ROM's VIA-poll delay loops (e.g. the startup-chord duration) take
                        // the correct wall-clock time. Cheap: a single subtraction unless the VIA was hit.
                        ulong viaNow = _via1.AccessCount;
                        if (viaNow != _lastVia1AccessCount)
                        {
                            cycles += (int)(viaNow - _lastVia1AccessCount) * Via1EclockAccessCycles;
                            _lastVia1AccessCount = viaNow;
                        }

                        DeviceScheduler? sched = DeviceScheduler;
                        if (sched != null)
                            for (int c = 0; c < cycles; c++) sched.ProcessTick();

                        // Boot overlay disable is driven by RomBootOverlayTrigger
                        // (subscribed via DisableBootOverlay) — fires on the FIRST
                        // ROM read regardless of PC, so exception-vector reads via
                        // VBR clear the overlay correctly even before PC enters ROM.

                        // EVERY chip is now scheduler-driven (see the EnableDeviceScheduler block in
                        // the constructor): VIA1, RBV, ASC, SCC, RTC, SWIM1, the SCSI controller card,
                        // and the ADB-PIC modem (ticked at the CPU clock so its CPU-coupled handshake
                        // reproduces the old per-instruction cadence). Nothing chip-related is
                        // hand-ticked per instruction here any more.

                        // Boot patches disabled per user instruction
                        // (feedback_no_rom_bypass_hacks): no ROM patching, no
                        // bypass hacks. The hardware emulation must satisfy
                        // POST naturally. Re-enable only as a temporary
                        // debugging tool, never permanently.
                        //
                        // if (_bootPatches.BootPatchesActive)
                        //     _bootPatches.Apply(_cpu);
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

            // Debounced PRAM autosave: feed the executed-instruction count to the framework. While the
            // PRAM is dirty (the guest changed a setting) the framework accumulates ticks and writes
            // pram.bin once per NvramAutoSaveTickInterval — coalescing a burst of writes into a single
            // flash write instead of saving on every byte. No-op when the PRAM is unchanged.
            ServiceNonVolatileMemory(executed);

            return executed;
        }

        #endregion Lifecycle

        #region Interrupt aggregation

        /// <summary>
        /// Route interrupts to CPU per legacy <c>FieldInterrupts()</c>.
        /// Priority: SCC (4) above RBV/VIA2 (2) above VIA1 (1).
        /// Only one level asserted at a time.
        /// </summary>
        /// <summary>
        /// Re-present the highest still-asserted chip interrupt level after the CPU
        /// accepts an autovector interrupt. The MC68030 clears its pending level on
        /// accept; VIA1 / RBV / SCC IRQs are LEVEL signals, so the IPL must be
        /// re-evaluated or a still-asserted source would be lost.
        /// </summary>
        /// <param name="level">The interrupt level the CPU just accepted (unused — we
        /// simply re-evaluate the full aggregate state).</param>
        /// <param name="vector">The vector the CPU just dispatched (unused).</param>
        private void OnCpuInterruptAcknowledged(int level, int vector)
        {
            FieldInterrupts();
        }

        private void FieldInterrupts()
        {
            int level;
            if (_sccInterrupt) level = IplScc;
            else if (_rbvInterrupt) level = IplRbv;
            else if (_via1Interrupt) level = IplVia1;
            else level = 0;

            _cpu.PendingInterruptLevel = level;
            _cpu.PendingInterruptVector = 0; // auto-vectored
        }

        #endregion Interrupt aggregation

        #region IInputMachine — ADB keyboard

        // The Mac IIci speaks ADB; the OS reads keys via the ADB protocol
        // routed through VIA1 + AppleADBModem + ADBBus. The host-level
        // keyboard surface is HostKey events, which we translate into the
        // same Apple keyboard scancodes used by the M0110-era MacKeyboard
        // (Apple kept the assignments stable across ADB) and push into the
        // ADB bus's keyboard ring buffer via EnqueueKey. The bus state
        // machine fires SRQ, talks register 0, and the kernel reads the
        // scancode through the normal ADB protocol.
        //
        // No machine-level mode-gate logic — KeyDown always emits a
        // scancode, TextInput always emits a make+break pair. The host
        // routing layer prevents double-typing by suppressing KeyDown
        // for char-producing keys when SDL_TEXTINPUT pass-through is
        // enabled. See retrocore-keyboard-input skill.

        /// <inheritdoc/>
        public void KeyDown(HostKey key)
        {
            byte sc = MacKeyboard.HostKeyToScanCode(key);
            if (sc == 0xFF) return;             // unmapped — drop
            _adbBus.EnqueueKey((byte)(sc & 0x7F));
        }

        /// <inheritdoc/>
        public void KeyUp(HostKey key)
        {
            byte sc = MacKeyboard.HostKeyToScanCode(key);
            if (sc == 0xFF) return;
            _adbBus.EnqueueKey((byte)(sc | 0x80));
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Translates a printable ASCII char into a HostKey via
        /// <see cref="AsciiHostKeyMap"/>, then emits the make/break ADB
        /// scancode pair (plus Shift wrap when needed). Receives both live
        /// SDL_TEXTINPUT and programmatic <c>kb.queue</c>/<c>kb.paste</c>.
        /// The ADB ring buffer (32 entries) absorbs the burst; the bus state
        /// machine drains it one scancode per ADB Talk Register 0 poll.
        /// </remarks>
        public void TextInput(char c)
        {
            if (!AsciiHostKeyMap.TryMap(c, out HostKey hk, out bool needsShift)) return;
            byte sc = MacKeyboard.HostKeyToScanCode(hk);
            if (sc == 0xFF) return;
            byte shiftSc = MacKeyboard.HostKeyToScanCode(HostKey.LeftShift);
            if (needsShift && shiftSc != 0xFF)
                _adbBus.EnqueueKey((byte)(shiftSc & 0x7F));
            _adbBus.EnqueueKey((byte)(sc & 0x7F));
            _adbBus.EnqueueKey((byte)(sc | 0x80));
            if (needsShift && shiftSc != 0xFF)
                _adbBus.EnqueueKey((byte)(shiftSc | 0x80));
        }

        #endregion IInputMachine — ADB keyboard

        #region IPointerInputMachine — ADB mouse

        /// <summary>
        /// Deliver host pointer movement + button state to the ADB mouse (Apple Standard
        /// Mouse at ADB address 3). The ADB bus accumulates the relative deltas and reports
        /// them on the next mouse TALK poll.
        /// </summary>
        /// <param name="deltaX">Horizontal movement in host pixels (positive = right).</param>
        /// <param name="deltaY">Vertical movement in host pixels (positive = down).</param>
        /// <param name="button1">True while the primary (left) button is held.</param>
        /// <param name="button2">True while the secondary button is held (the 1-button ADB mouse ignores it).</param>
        public void MovePointer(int deltaX, int deltaY, bool button1, bool button2)
        {
            _adbBus.SetMouseDelta(deltaX, deltaY, button1, button2);
        }

        #endregion IPointerInputMachine — ADB mouse

        #region Absolute pointer (IAbsolutePointerMachine)

        /// <inheritdoc/>
        /// <remarks>
        /// Always available: the path writes the System's own cursor globals, which the IIci's
        /// 68k ROM keeps at the same low-memory addresses as every other classic Mac.
        /// </remarks>
        /// <inheritdoc/>
        /// <remarks>
        /// The same figure the device scheduler is given; see
        /// <see cref="AverageCyclesPerInstruction"/> for where it comes from.
        /// </remarks>
        public override double CpuCyclesPerInstruction
        {
            get { return AverageCyclesPerInstruction; }
        }

        /// <inheritdoc/>
        public bool AbsolutePointerSupported => true;

        /// <inheritdoc/>
        /// <remarks>
        /// False: the Mac IIci draws its OWN arrow, so leaving the host cursor visible would
        /// put two arrows on the same pixel.
        /// </remarks>
        public bool ShowHostCursor => _showHostCursor;

        /// <summary>
        /// Applies the standard pointer options.
        /// </summary>
        /// <param name="args">
        /// Arguments from the host's saved per-machine configuration.
        /// </param>
        /// <remarks>
        /// The option NAMES and their parsing are shared with every other machine that offers
        /// them (<see cref="AbsolutePointerOptions"/>); only the defaults below belong to this
        /// machine. Absolute delivery is ON by default because it is strictly better in a window,
        /// and the host falls back to relative motion by itself for as long as the System has not
        /// yet taken ownership of its cursor globals.
        /// </remarks>
        public void ConfigureFromArgs(string[] args)
        {
            ModemPhoneBookOptions.Apply(CharacterDevices.ModemPhoneBook, args);
            AbsolutePointerEnabled = AbsolutePointerOptions.ParseAbsoluteMouse(args, true);
            _showHostCursor = AbsolutePointerOptions.ParseHostCursor(args, false);

            // --monitor=<value>: which display hangs off the built-in video. The last one wins,
            // as with every option; an unknown value is refused with the choices named, and the
            // host reports that instead of starting a machine with a monitor it did not ask for.
            string monitorPrefix = "--" + MonitorOption + "=";
            for (int i = 0; i < args.Length; i++)
            {
                if (!args[i].StartsWith(monitorPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                string value = args[i].Substring(monitorPrefix.Length).Trim();
                if (string.Equals(value, Monitor13InchColour, StringComparison.OrdinalIgnoreCase)) SetMonitorType(MacMonitorType.Rgb13);
                else if (string.Equals(value, Monitor12InchColour, StringComparison.OrdinalIgnoreCase)) SetMonitorType(MacMonitorType.Rgb12);
                else if (string.Equals(value, Monitor15InchPortraitMono, StringComparison.OrdinalIgnoreCase)) SetMonitorType(MacMonitorType.Portrait15Mono);
                else throw new ArgumentException("macIIci: " + MonitorOption + " must be " + Monitor13InchColour + ", " + Monitor12InchColour + " or " + Monitor15InchPortraitMono + ", not '" + value + "'.");
            }

            // --modem-port=terminal|printer and --printer-port=terminal|printer.
            for (int i = 0; i < args.Length; i++)
            {
                _serialPorts.TryConfigure(args[i]);
            }
        }

        /// <summary>
        /// The option value for the monitor the machine presents right now.
        /// </summary>
        /// <returns>
        /// One of <see cref="Monitor13InchColour"/>, <see cref="Monitor12InchColour"/> or
        /// <see cref="Monitor15InchPortraitMono"/>.
        /// </returns>
        public string MonitorOptionValue()
        {
            switch (_monitorType)
            {
                case MacMonitorType.Rgb12: return Monitor12InchColour;
                case MacMonitorType.Portrait15Mono: return Monitor15InchPortraitMono;
                default: return Monitor13InchColour;
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Off by default, so the machine behaves exactly as it did before this mode existed
        /// until a host asks for it. Switching it on forgets the last delivered position, so the
        /// very next call places the pointer even if the coordinate repeats one sent earlier.
        /// </remarks>
        public bool AbsolutePointerEnabled
        {
            get => _absolutePointerEnabled;
            set
            {
                if (_absolutePointerEnabled == value) return;
                _absolutePointerEnabled = value;
                _absolutePointer.Forget();
            }
        }

        /// <inheritdoc/>
        public int PointerScreenWidth => _rbv.Capabilities.Width;

        /// <inheritdoc/>
        public int PointerScreenHeight => _rbv.Capabilities.Height;

        /// <inheritdoc/>
        /// <remarks>
        /// The BUTTON still goes out as an ADB packet with zero deltas, because a button is not a
        /// coordinate and the ADB mouse is the only thing that can tell the System about it. Only
        /// the position takes the short cut, which also means this mode sidesteps the ADB delta
        /// packet's 7-bit range entirely — a large jump cannot overflow a field it never enters.
        /// </remarks>
        public bool MovePointerAbsolute(int x, int y, bool button1, bool button2)
        {
            // Zero-delta packet: carries the button, moves nothing.
            _adbBus.SetMouseDelta(0, 0, button1, button2);

            if (!_absolutePointerEnabled) return false;

            // Pin to the screen here rather than trusting the caller. A scaled or letterboxed
            // host window can report a coordinate in its black bars, and an off-screen pointer
            // written into RawMouse would put the cursor somewhere the user cannot reach it.
            int width = PointerScreenWidth;
            int height = PointerScreenHeight;
            if (width <= 0 || height <= 0) return false;

            if (x < 0) x = 0; else if (x >= width) x = width - 1;
            if (y < 0) y = 0; else if (y >= height) y = height - 1;

            // Two very different answers used to share one "false": "the guest cannot own its
            // pointer yet" and "it is already on that pixel". The host treats false as "fall back
            // to relative motion", so the second one made it apply a relative delta ON TOP of a
            // position that was already correct. At a render scale of 3 most host moves land on
            // the same guest pixel, so most events took that path, the cursor ran ahead of the
            // real pointer and snapped back on the next accepted write. That is the jumping, and
            // it got worse the larger the window — which is exactly how it was reported.
            //
            // So readiness is asked separately, and an unchanged position is a success: the
            // machine HAS taken responsibility for the pointer, there was simply nothing to write.
            if (!_absolutePointer.GuestHasStarted(width, height)) return false;

            _absolutePointer.Deliver(x, y, width, height);
            return true;
        }

        #endregion Absolute pointer (IAbsolutePointerMachine)

        #region Symbol provider

        // Loaded from the file MacintoshIIci.symmap in the machine's own data
        // folder (Apple MPW 3.5 ROM map, made by the RetroCoreLabs MacTest
        // project). 2081 symbols covering every named ROM routine and data
        // table on the Mac IIci. Promoted from ROM-relative offsets to the
        // CPU view by adding ROM_BASE.
        //
        // The list is Apple's, so it is not kept in the source code and is
        // not built into this package (it was an embedded resource before).
        private const uint Mac_IIci_RomBase = 0x40000000u;

        /// <summary>
        /// The folder under the machine's data folder that holds its symbol lists
        /// (<c>&lt;data folder&gt;/Machines/Macintosh/Symbols</c>).
        /// </summary>
        public const string SymbolsSubfolder = "Symbols";

        /// <summary>The file name of the Mac IIci ROM symbol list in <see cref="SymbolsSubfolder"/>.</summary>
        public const string RomSymbolFileName = "MacintoshIIci.symmap";

        /// <summary>
        /// Gets the full path the machine reads its ROM symbol list from:
        /// <c>&lt;data folder&gt;/Machines/Macintosh/Symbols/MacintoshIIci.symmap</c>, in the data folder
        /// in use. The file need not be there.
        /// </summary>
        public static string RomSymbolFilePath =>
            System.IO.Path.Combine(
                RetroCore.Abstractions.Paths.RetroCorePaths.GetMachineHome(typeof(MacIIciMachine)),
                SymbolsSubfolder,
                RomSymbolFileName);

        /// <summary>
        /// Loads the Mac IIci ROM symbol list from <see cref="RomSymbolFilePath"/>.
        /// </summary>
        /// <remarks>
        /// When the file is not there the machine works as before, only without symbol names (the
        /// debugger shows plain addresses), and says so in one log line that names the file.
        /// A file that is there but is not a symbol list is an error: it is not passed over.
        /// </remarks>
        /// <returns>The loaded symbol list, or the empty one when the file is not installed.</returns>
        /// <exception cref="System.IO.InvalidDataException">
        /// Thrown when the file is there but is not a good <c>.symmap</c> file; the text names the file.
        /// </exception>
        private static RetroCore.Debugger.Abstractions.Symbols.ISymbolProvider LoadRomSymbolProvider()
        {
            string path = RomSymbolFilePath;
            if (!System.IO.File.Exists(path))
            {
                Logger.Log("[MacIIci] ROM symbol list not installed: " + RomSymbolFileName
                           + " is not in " + System.IO.Path.GetDirectoryName(path)
                           + ". The machine runs without symbol names; the debugger shows plain addresses.",
                           Logger.LogLevel.Warning);
                return RetroCore.Debugger.Symbols.Readers.MacRom.MacRomSymMapProvider.Empty;
            }

            byte[] buf = System.IO.File.ReadAllBytes(path);
            try
            {
                return RetroCore.Debugger.Symbols.Readers.MacRom.MacRomSymMapReader
                    .FromBytes(buf, modulePath: RomSymbolFileName, moduleName: "MacintoshIIci ROM", baseAddress: Mac_IIci_RomBase);
            }
            catch (System.IO.InvalidDataException bad)
            {
                // Same error, with the file named: the reader's own text does not say which file.
                throw new System.IO.InvalidDataException("The Mac IIci ROM symbol list " + path + " cannot be read: " + bad.Message, bad);
            }
        }

        #endregion Symbol provider

        #region Nested types


        #endregion Nested types
    }
}
