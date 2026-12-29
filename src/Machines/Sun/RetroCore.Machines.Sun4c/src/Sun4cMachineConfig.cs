//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Chips.Sun;
using RetroCore.CPU.SPARC;

namespace RetroCore.Machines.Sun4c
{
    // ============================================================================
    //  Sun-4c Machine Family — Variant Definitions
    // ============================================================================
    //
    //  Seven within-family variants, all on the SPARC Reference MMU shared
    //  device set. Differ only in config-driven tunables (CPU level, clock,
    //  RAM, IDPROM byte, default display, PMEG / context counts, SCSI
    //  presence). Single Sun4cMachine [Machine] class covers all seven per
    //  the Layer-6 enum-variant pattern documented in
    //  src/docs/architecture/sun4c-machine-port-briefing.md.
    //
    //  Sun-4m (SS5 / SS4 / SS10 / SS20 / LX / Classic) is OUT OF SCOPE for
    //  this package — see briefing hard rule #7. Parsing a Sun-4m configId
    //  surfaces it through IsSun4mConfigId so the machine ctor can throw
    //  with a clear message.
    //
    //  MMU:        Hardware segmap → PMEG → PTE (SPARC Reference MMU, in
    //              Chips.Sun as Sun4cMMU)
    //  Interrupt:  Single 8-bit interrupt register at OBIO 0xF5000000
    //              (Chips.Sun.Sun4cInterruptRegister)
    //  Timer:      Two counter/limit pairs at OBIO 0xF3000000
    //              (Chips.Sun.Sun4cCounterTimer)
    //  Clock:      Mostek MK48T02 (2 KB NVRAM + TOD) at OBIO 0xF2000000
    //              (Chips.Mostek.Mostek48T02)
    //  Serial:     Z8530 x2 at OBIO 0xF0000000, 0xF1000000
    //              (Chips.Zilog.Z8530)
    //  SCSI:       NCR 53C90 ESP at SBus 0x08800000 + DMA at 0x08400000
    //              (Chips.Ncr.NCR53C90 — only on variants with HasScsi = true)
    //  PROM:       OBP at OBIO 0xF6000000 (128 KB on SS1/SS1+/IPC/SLC,
    //              256 KB on SS2/IPX/ELC)
    //  SBus:       4 slots at 0x08000000–0x0BFFFFFF (32 MB each)
    //
    //  IDPROM machine type bytes (IDPROM byte 1):
    //    0x51 = Sun-4/60  (SS1)   S4 Chip Set CS p19-20.
    //    0x52 = Sun-4/40  (IPC)   the IPC PROM's IDPROM check: "1 idprom@ 52 =".
    //    0x53 = Sun-4/65  (SS1+)  the SS1+ PROM (ROM Rev. 1.3) IDPROM check: "1 idprom@ 53 =".
    //    0x54 = Sun-4/20  (SLC)   NOT VERIFIED.
    //    0x55 = Sun-4/75  (SS2)   the Sun idprom header (spec section "IDPROM layout"); not checked against the SS2 PROM.
    //    0x56 = Sun-4/25  (ELC)   NOT VERIFIED.
    //    0x57 = Sun-4/50  (IPX)   NOT VERIFIED.
    //  The four unverified values follow the numbering the three verified ones fit; the table
    //  before 2026-10-29 had 0x52 for the SLC and 0x53 for the SS2, which the IPC and SS1+ PROMs
    //  disprove. Check each against its own PROM (Sun-4c TODO, step 4).
    //
    //  References:
    //    src/docs/architecture/sun4c-machine-port-briefing.md (authoritative)
    //    src/docs/architecture/sun4c-hardware-spec.md (the hardware facts, with the
    //    Sun document page for each)
    // ============================================================================

    /// <summary>
    /// Sun-4c silicon variants — seven SPARCstation models that share the
    /// same SPARC Reference MMU and OBIO/SBus device tree.
    /// </summary>
    public enum Sun4cMachineVariant
    {
        /// <summary>SPARCstation 1 (Sun-4/60) — SPARC v7, MB86900 @ 20 MHz, 7 register windows, 128 PMEGs / 8 contexts.</summary>
        SS1,

        /// <summary>SPARCstation 1+ (Sun-4/65) — SPARC v7, MB86900 @ 25 MHz. Faster-clock SS1.</summary>
        SS1Plus,

        /// <summary>SPARCstation 2 (Sun-4/75) — SPARC v8, CY7C601 @ 40 MHz, 8 register windows, 256 PMEGs / 16 contexts. Default for <c>new Sun4cMachine()</c> — the variant the legacy emulator reaches <c>post_main_init</c> on.</summary>
        SS2,

        /// <summary>SPARCstation IPC (Sun-4/40) — SPARC v7, MB86900 @ 25 MHz. Lunchbox form factor.</summary>
        IPC,

        /// <summary>SPARCstation IPX (Sun-4/50) — SPARC v8, MB86903A (microSPARC) @ 40 MHz. Lunchbox with integrated CG6.</summary>
        IPX,

        /// <summary>SPARCstation ELC (Sun-4/25) — SPARC v8, MB86903A @ 33 MHz. Diskless.</summary>
        ELC,

        /// <summary>SPARCstation SLC (Sun-4/20) — SPARC v7, MB86900 @ 20 MHz. Mono display only, diskless.</summary>
        SLC,
    }

    /// <summary>
    /// Display options surfaced by the Sun-4c machine. All are SBus framebuffer chips
    /// from <c>RetroCore.Chips.Sun</c>; the machine picks one at
    /// construction time based on <see cref="Sun4cMachineConfig.DefaultDisplay"/>.
    /// </summary>
    public enum Sun4cDisplayType
    {
        /// <summary>cgthree — 8-bit color, Bt458 RAMDAC. Default for SS1 / SS1+ / SS2 / ELC.</summary>
        CgThree,

        /// <summary>cgsix — 8-bit accelerated color (GX), Bt458. On the IPX board at SBus slot 3.</summary>
        CgSix,

        /// <summary>bwtwo — 1-bit monochrome, SBus variant. On the IPC board at SBus slot 3; the SLC's own.</summary>
        BwTwo,

        /// <summary>No framebuffer (headless / netboot). Construction-time only.</summary>
        None,
    }

    /// <summary>
    /// Configuration record for a single Sun-4c machine variant. Each variant
    /// is a static row in <see cref="ForVariant"/>; the <c>Sun4cMachine</c>
    /// ctor consumes one of these to wire up its bus, CPU, MMU, and chips.
    /// </summary>
    public sealed class Sun4cMachineConfig
    {
        /// <summary>Which silicon variant this config row describes.</summary>
        public Sun4cMachineVariant Variant { get; init; }

        /// <summary>Lower-case configId string. Matches the public ctor parameter on <c>Sun4cMachine</c>.</summary>
        public string ConfigId { get; init; } = "";

        /// <summary>Human-readable name shown in launcher UIs and trace output.</summary>
        public string DisplayName { get; init; } = "";

        /// <summary>Nominal CPU clock frequency in hertz.</summary>
        public uint CpuClockHz { get; init; }

        /// <summary>
        /// Cycle costs of the integer unit on the board; emulated time advances by them.
        /// </summary>
        /// <remarks>
        /// <see cref="SparcTimingModel.L64801"/> for the SPARCstation 1 and 1+: the SPARCstation 1
        /// Programmer's Model binds in the LSI L64801 data sheet.
        /// <see cref="SparcTimingModel.CY7C601"/> for the SPARCstation 2, from the Cypress SPARC
        /// RISC User's Guide.
        /// INFERRED for the IPC and the SLC: no document found names their integer unit. They get
        /// the L64801 table, as the other integer unit of that time and speed, the Fujitsu MB86901,
        /// has the same counts (MB86901 Product Description, 1988, Table 3.2, pages 20 and 21).
        /// The IPX and the ELC keep <see cref="SparcTimingModel.OneCyclePerInstruction"/> until
        /// their integer unit's cycle table is found.
        /// </remarks>
        public SparcTimingModel CpuTiming { get; init; }

        /// <summary>
        /// The floating-point unit on the board.
        /// </summary>
        /// <remarks>
        /// The Cypress CY7C602 on the SPARCstation 2 and the IPX. ASSUMPTION: no document found
        /// names the chip. Both PROMs know an FPU with FSR version 3 that never raises underflow
        /// (0xFFE85A10 in ss2-29.rom and ipx-29.rom), which is what Cypress says of the CY7C602,
        /// the FPU that belongs to the CY7C601.
        /// </remarks>
        public SparcFpuModel Fpu { get; init; }

        /// <summary>
        /// Clock of the S4 chip set's bus cycles (the SBus clock) in hertz; 0 where no document
        /// gives it.
        /// </summary>
        /// <remarks>
        /// Used to charge the EPROM's byte cycles (see <see cref="Sun4cEprom"/>). One byte cycle
        /// is <see cref="EpromByteCycleClocks"/> of these clocks, which become CPU clocks as
        /// <c>EpromByteCycleClocks * CpuClockHz / SbusClockHz</c>. Where it is 0 the EPROM adds no
        /// time, which is the old behaviour and is wrong by the missing wait states (BUGS.md).
        /// Per model:
        ///  - SPARCstation 1: 20 MHz. The S4 Chip Set is the SS1's chip set and its timing assumes
        ///    "a 20 MHz system clock" (S4-MMU refresh text), the SS1's CPU clock.
        ///  - SPARCstation 1+: 25 MHz. NOT stated for the SS1+ by name: the S4 Chip Set speaks of
        ///    "a 20 or 25 MHz SBus Clock" and gives SCC timing "at 25 MHz", and the SS1+ is the
        ///    25 MHz S4 machine. Inferred, marked as such.
        ///  - SPARCstation 2 and IPX: 20 MHz, the "32-bit SBus (20-MHz)" of Figure 1 in
        ///    Microprocessor Report 7(9), 1993, "a SPARCstation 2 or IPX system". The SS2 Field
        ///    Service Manual (800-5166-10) names its chips as the S4 chip set (S4 Cache+, S4 MMU+,
        ///    S4 Buffer, S4 Clock); that the "+" parts keep the S4 EPROM byte cycle is NOT stated.
        ///  - IPC: 25 MHz, the "clock-frequency" of the "sbus" node in the device tree of its boot PROM
        ///    (<c>ipc.bin</c>, 0x017D7840 at offset 0x1EB1C). That its boot PROM takes the S4 byte
        ///    cycle is NOT stated; without it the PROM's wait for a SCSI target that is not there
        ///    ends before the 53C90's selection timeout.
        ///  - ELC, SLC: 0; no document on disk gives their bus clock or their chip set.
        /// </remarks>
        public uint SbusClockHz { get; init; }

        /// <summary>
        /// Bus clocks in one EPROM byte cycle.
        /// </summary>
        /// <remarks>
        /// S4 Chip Set, S4-MMU page 14 (PDF page 240), "Time-of-Day, Parity Control, EPROM, or
        /// Floppy Controller Read": AS_ is asserted from clock 2 to clock 9 of the diagram, seven
        /// clocks, with EPROM_RD_ and SB_ACK8_ inside that window. The diagram does not show the
        /// cache chip's miss detection before AS_ or the gap between two packed byte cycles, so
        /// neither is charged; the real fetch is that much slower than this count.
        /// </remarks>
        public const int EpromByteCycleClocks = 7;

        /// <summary>
        /// True when the cache chip has the asynchronous error data registers 1 and 2 at control
        /// space 0x60000010 and 0x60000014.
        /// </summary>
        /// <remarks>
        /// Set for the SPARCstation 2 and IPX, whose OpenBoot 2.9 PROMs test both registers; the
        /// S4 Chip Set of the SPARCstation 1 lists only the four at 0x60000000 to 0x6000000C. See
        /// <c>Sun4cBusErrorRegisters.AsyncDataRegistersPresent</c>.
        /// </remarks>
        public bool HasAsyncErrorDataRegisters { get; init; }

        /// <summary>
        /// True when the memory error register MER exists at OBIO 0xF4000004, beside the parity
        /// control register.
        /// </summary>
        /// <remarks>
        /// Set for the SPARCstation 2 and IPX: both OpenBoot 2.9 PROMs carry the "Parity/Memory
        /// Control Registers Bit Test", which walks bits 1:0 of MER. The SPARCstation 1 has "a
        /// single Parity Control Register" (Programmer's Model 4.2.1.5) and its PROM has no such
        /// test. See <c>Sun4cParityRegister</c>.
        /// </remarks>
        public bool HasMemoryErrorRegister { get; init; }

        /// <summary>Default RAM size in bytes when the host doesn't override.</summary>
        public uint RamSizeBytes { get; init; }

        /// <summary>Default framebuffer pixel width.</summary>
        public int ScreenWidth { get; init; } = 1152;

        /// <summary>Default framebuffer pixel height.</summary>
        public int ScreenHeight { get; init; } = 900;

        /// <summary>
        /// The model's own framebuffer — the machine constructs the matching <c>Chips.Sun</c> framebuffer,
        /// as a card in SBus slot 1 or, with <see cref="DisplayOnBoard"/>, on the board at slot 3.
        /// </summary>
        public Sun4cDisplayType DefaultDisplay { get; init; } = Sun4cDisplayType.CgThree;

        /// <summary>
        /// True when <see cref="DefaultDisplay"/> is built onto the board at SBus slot 3, leaving slot 1 empty.
        /// </summary>
        /// <remarks>
        /// The IPX and the IPC are known to be built so. The IPX's boot PROM carries the GX driver itself
        /// ("@(#)cg6.fth 3.4 91/01/08", "Testing cgsix"), probes slot 3 as "cgsix" without reading
        /// the slot, and drives the THC at slot 3 + 0x301000. So the IPX GX has no card PROM of its
        /// own. The IPC's boot PROM carries the FCode driver of the bwtwo "SUNW,501-1561" and reads its
        /// status register at slot 3 + 0x400011 without looking whether it is there; with nothing at
        /// that address the PROM stops in "Data Access Exception". The framebuffer stays on the board
        /// whatever cards are in the slots.
        /// </remarks>
        public bool DisplayOnBoard { get; init; }

        /// <summary>
        /// The SBus slots for screen cards, slot 1 first, as the boot PROM looks at them.
        /// </summary>
        /// <remarks>
        /// Three slots, or two on a model with its screen on the board, which is slot 3 to the PROM
        /// (Sun Field Engineer Handbook, 12/90, SLOT-60 to SLOT-63). <see cref="DefaultDisplay"/> is
        /// the standard card of slot 1 on the others.
        /// </remarks>
        public SunSbusScreenSlot[] ScreenSlots
        {
            get
            {
                const uint Slot1 = 0xFA00_0000;
                const uint Window = 0x0200_0000;
                SunSbusScreenSlot[] slots = new SunSbusScreenSlot[DisplayOnBoard ? 2 : 3];
                for (int i = 0; i < slots.Length; i++)
                {
                    slots[i] = new SunSbusScreenSlot(i + 1, Slot1 + (uint)i * Window,
                        i != 0 || DisplayOnBoard ? SunSbusScreenCard.Empty : StandardCard(DefaultDisplay));
                }
                return slots;
            }
        }

        /// <summary>IDPROM machine-type byte (stored at IDPROM[1]; PROM reads it during POST).</summary>
        public byte IdpromMachineType { get; init; }

        /// <summary>True when this variant ships the CY7C601 / microSPARC v8 CPU. False = MB86900 v7.</summary>
        public bool IsSparcV8 { get; init; }

        /// <summary>Number of PMEGs in the Sun-4c MMU: 128 on SS1 / SS1+ / IPC / SLC, 256 on ELC / IPX / SS2 (sun4c-hardware-spec.md, per-model table).</summary>
        public int PmegCount { get; init; }

        /// <summary>
        /// Number of MMU contexts: 16 on the SS2, 8 on every other model.
        /// </summary>
        /// <remarks>
        /// SS1: S4 Chip Set, Programmer's Model (PDF page 29). SS2 and IPX: their OpenBoot 2.9
        /// PROMs, which are the same program apart from this number. Each loop over the contexts
        /// ends at 16 in ss2-29.rom and at 8 in ipx-29.rom (the context register test at
        /// 0xFFE838DC, for one), and the property mmu-nctx is 0x10 and 0x08. The value of the other
        /// models is not in a Sun document (sun4c-hardware-spec.md, per-model table).
        /// </remarks>
        public int ContextCount { get; init; }

        /// <summary>
        /// Number of contexts the cache tag can tell apart: 8 (three context bits) or 16 (four).
        /// </summary>
        /// <remarks>
        /// SS1: "Note that only CID2:0 are present" (Programmer's Model 7.3). SS2 and IPX: the tag
        /// test of both PROMs (0xFFE83B50) wants 0x03F8FFFC back, four context bits, although the
        /// IPX has only 8 contexts.
        /// </remarks>
        public int CacheTagContexts { get; init; } = 8;

        /// <summary>
        /// What a store does to a cache line on this board.
        /// </summary>
        public Sun4cCacheRules CacheRules { get; init; } = Sun4cCacheRules.SparcStation1;

        /// <summary>
        /// Bytes in one line of the 64 KB cache: 16 or 32, or 0 where it is not known.
        /// </summary>
        /// <remarks>
        /// The SPARCstation 1 has 16-byte lines (S4 Chip Set, S4-Cache "Cache Overview"). The
        /// SPARCstation 2 and IPX OpenBoot 2.9 PROMs declare the property vac-linesize 0x20, so
        /// those boards have 32-byte lines (read from the PROM files 2026-10-30; the value is the
        /// four bytes before the name). The SS1, SS1+ and IPC PROM files hold no such property
        /// name, so for the SS1+ and IPC the SPARCstation 1 value is an assumption: they use the
        /// same S4 chip set, not checked further. For the ELC and SLC nothing has been read, so
        /// the value is 0 and turning the cache on, or touching its tags or data, throws.
        /// </remarks>
        public int CacheLineBytes { get; init; }

        /// <summary>True when the variant ships an onboard NCR 53C90 SCSI controller. SLC and ELC are diskless.</summary>
        public bool HasScsi { get; init; }

        /// <summary>
        /// True when the variant has the AMD 79C30A audio chip at OBIO 0xF7201000.
        /// </summary>
        /// <remarks>
        /// Confirmed for the SPARCstation 1 by its Programmer's Model (section 4.2.1.9), for the
        /// SS1+ by its PROM, which tests the chip, and for the IPC, SS2 (ss2-29.rom 0x28D64) and IPX
        /// (ipx-29.rom 0x2D7CC) by the "audio" node in their PROM's device tree: 8 bytes at
        /// 0xF7201000, level 13. Not known for the ELC and SLC, so they leave it out and an access
        /// to that address times out.
        /// </remarks>
        public bool HasAudio { get; init; }

        /// <summary>
        /// True when the variant has the on-board AMD Am7990 LANCE at SBus slot 0 offset 0xC00000.
        /// </summary>
        /// <remarks>
        /// Confirmed for the SPARCstation 1 by its Programmer's Model (section 4.2.2.1.3), and for
        /// the SS1+ by its PROM, which boots from it ("le(0,0,0)vmunix"). The SPARCstation 2 and
        /// IPX PROMs find it in slot 0 ("Probing /sbus@1,f8000000 at 0,0 dma esp sd st le") and
        /// boot from "/sbus/le@0,c00000". The driver "le" in the IPC PROM (offset 0x2D2C) gives its
        /// registers as offset 0xC00000, 4 bytes, and its interrupt as level 5. Not yet checked for
        /// the ELC and SLC, so they leave it out and an access to that address times out.
        /// </remarks>
        public bool HasLance { get; init; }

        /// <summary>PROM image size in bytes — 128 KB on the v7 variants, 256 KB on the v8 desktops.</summary>
        public uint PromSize { get; init; }

        /// <summary>Maximum number of CPUs this variant supports. Always 1 on sun4c silicon.</summary>
        public int MaxCpus { get; init; } = 1;

        /// <summary>
        /// Ordered fallback chain of PROM filenames the host probes when
        /// loading this variant's PROM. Matches the legacy
        /// <c>Emulated.Machines/Sun/Sun4/MachineSun4.cs</c> fallback shape:
        /// the first preferred name comes first, the legacy fallback PROM
        /// last. Empty default — variants without a name list construct
        /// successfully but boot-to-POST tests must be <c>[Ignore]</c>'d.
        /// </summary>
        public string[] PromFileNames { get; init; } = System.Array.Empty<string>();

        /// <summary>Every accepted configId string. The seven sun4c variants plus their 4/NN alias forms.</summary>
        public static readonly string[] ValidConfigIds =
        {
            "ss1", "ss1+", "ss2", "ipc", "ipx", "elc", "slc",
            "4/60", "4/65", "4/75", "4/40", "4/50", "4/25", "4/20",
        };

        /// <summary>Every display option this package can construct.</summary>
        public static readonly string[] ValidDisplayIds =
        {
            "cgthree", "cgsix", "bwtwo", "none",
        };

        /// <summary>
        /// True when <paramref name="configId"/> names a Sun-4m model — these are out of scope for this package
        /// and <c>Sun4cMachine</c> rejects them at construction time. Names match the legacy
        /// <c>Emulated.Machines.Sun.Sun4.Sun4MachineConfig.ParseConfigId</c> so users moving from the legacy
        /// emulator get the same predictable failure mode.
        /// </summary>
        public static bool IsSun4mConfigId(string configId)
        {
            if (string.IsNullOrEmpty(configId)) return false;
            string lower = configId.ToLowerInvariant();
            return lower == "ss5"
                || lower == "ss4"
                || lower == "ss10"
                || lower == "ss20"
                || lower == "lx" || lower == "4/30"
                || lower == "classic" || lower == "scls";
        }

        /// <summary>
        /// Parse a configId into a <see cref="Sun4cMachineVariant"/>. Throws
        /// <see cref="ArgumentException"/> for Sun-4m or unknown ids — the
        /// caller (typically the <c>Sun4cMachine</c> ctor) should
        /// surface the exception, not silently default.
        /// </summary>
        /// <param name="configId">Variant identifier — one of <see cref="ValidConfigIds"/>.</param>
        public static Sun4cMachineVariant ParseConfigId(string configId)
        {
            if (string.IsNullOrEmpty(configId))
                throw new ArgumentException("configId must not be null or empty.", nameof(configId));

            string lower = configId.ToLowerInvariant();

            if (IsSun4mConfigId(lower))
            {
                throw new ArgumentException(
                    $"configId '{configId}' names a Sun-4m variant; Sun-4m is out of scope for RetroCore.Machines.Sun4c.",
                    nameof(configId));
            }

            return lower switch
            {
                "ss1" or "4/60" => Sun4cMachineVariant.SS1,
                "ss1+" or "4/65" => Sun4cMachineVariant.SS1Plus,
                "ss2" or "4/75" => Sun4cMachineVariant.SS2,
                "ipc" or "4/40" => Sun4cMachineVariant.IPC,
                "ipx" or "4/50" => Sun4cMachineVariant.IPX,
                "elc" or "4/25" => Sun4cMachineVariant.ELC,
                "slc" or "4/20" => Sun4cMachineVariant.SLC,
                _ => throw new ArgumentException($"Unknown Sun-4c configId '{configId}'.", nameof(configId)),
            };
        }

        private static SunSbusScreenCard StandardCard(Sun4cDisplayType display)
        {
            return display switch
            {
                Sun4cDisplayType.CgThree => SunSbusScreenCard.CgThree,
                Sun4cDisplayType.CgSix => SunSbusScreenCard.TurboGxPlus,
                Sun4cDisplayType.BwTwo => SunSbusScreenCard.BwTwo,
                _ => SunSbusScreenCard.Empty,
            };
        }

        /// <summary>
        /// Static config row per variant — lifted verbatim from
        /// <c>Emulated.Machines/Sun/Sun4/Sun4MachineConfig.cs</c>, scoped down
        /// to the seven sun4c entries and extended with the briefing's
        /// PmegCount / ContextCount / IsSparcV8 / HasScsi / PromSize fields.
        /// </summary>
        public static Sun4cMachineConfig ForVariant(Sun4cMachineVariant variant)
        {
            return variant switch
            {
                Sun4cMachineVariant.SS1 => new Sun4cMachineConfig
                {
                    Variant = Sun4cMachineVariant.SS1,
                    ConfigId = "ss1",
                    DisplayName = "Sun SPARCstation 1 (4/60)",
                    CpuClockHz = 20_000_000,
                    SbusClockHz = 20_000_000,
                    CpuTiming = SparcTimingModel.L64801,
                    RamSizeBytes = 16 * 1024 * 1024,
                    DefaultDisplay = Sun4cDisplayType.CgThree,
                    IdpromMachineType = 0x51,   // S4 Chip Set CS p19-20
                    IsSparcV8 = false,
                    PmegCount = 128,
                    ContextCount = 8,
                    CacheLineBytes = 16,
                    HasScsi = true,
                    HasAudio = true,
                    HasLance = true,
                    PromSize = 128 * 1024,
                    // Only this variant's own PROM. The SS1+ PROM is not a fallback: its
                    // IDPROM check requires machine type 0x53, so it refuses an SS1 IDPROM.
                    PromFileNames = new[] { "ss1v29.rom" },
                },

                Sun4cMachineVariant.SS1Plus => new Sun4cMachineConfig
                {
                    Variant = Sun4cMachineVariant.SS1Plus,
                    ConfigId = "ss1+",
                    DisplayName = "Sun SPARCstation 1+ (4/65)",
                    CpuClockHz = 25_000_000,
                    SbusClockHz = 25_000_000,   // inferred, see SbusClockHz
                    CpuTiming = SparcTimingModel.L64801,
                    RamSizeBytes = 16 * 1024 * 1024,
                    DefaultDisplay = Sun4cDisplayType.CgThree,
                    IdpromMachineType = 0x53,   // the SS1+ PROM's IDPROM check
                    IsSparcV8 = false,
                    PmegCount = 128,
                    ContextCount = 8,
                    CacheLineBytes = 16,
                    HasScsi = true,
                    HasAudio = true,
                    HasLance = true,
                    PromSize = 128 * 1024,
                    PromFileNames = new[] { "525-1108-05_1.3_ver_4.bin" },
                },

                Sun4cMachineVariant.SS2 => new Sun4cMachineConfig
                {
                    Variant = Sun4cMachineVariant.SS2,
                    ConfigId = "ss2",
                    DisplayName = "Sun SPARCstation 2 (4/75)",
                    CpuClockHz = 40_000_000,
                    SbusClockHz = 20_000_000,
                    CpuTiming = SparcTimingModel.CY7C601,
                    HasAsyncErrorDataRegisters = true,
                    HasMemoryErrorRegister = true,
                    RamSizeBytes = 32 * 1024 * 1024,
                    DefaultDisplay = Sun4cDisplayType.CgThree,
                    IdpromMachineType = 0x55,   // the Sun idprom header; not checked against the SS2 PROM
                    Fpu = SparcFpuModel.Cy7C602,
                    IsSparcV8 = true,
                    PmegCount = 256,
                    ContextCount = 16,
                    CacheTagContexts = 16,
                    CacheRules = Sun4cCacheRules.SparcStation2,
                    CacheLineBytes = 32,          // vac-linesize 0x20 in ss2-29.rom
                    HasScsi = true,
                    HasLance = true,
                    HasAudio = true,
                    PromSize = 256 * 1024,
                    // Real SS2 silicon shipped ss2-29.rom (256 KB OBP 2.9). The SS1+ PROM
                    // is not a fallback: its IDPROM check requires machine type 0x53, and
                    // it is a 128 KB image for a different board.
                    PromFileNames = new[] { "ss2-29.rom" },
                },

                Sun4cMachineVariant.IPC => new Sun4cMachineConfig
                {
                    Variant = Sun4cMachineVariant.IPC,
                    ConfigId = "ipc",
                    DisplayName = "Sun SPARCstation IPC (4/40)",
                    CpuClockHz = 25_000_000,
                    SbusClockHz = 25_000_000,   // its boot PROM, see SbusClockHz
                    CpuTiming = SparcTimingModel.L64801,   // inferred, see CpuTiming
                    RamSizeBytes = 16 * 1024 * 1024,
                    // The bwtwo is on the board at slot 3 (see DisplayOnBoard); slot 1 is empty.
                    DefaultDisplay = Sun4cDisplayType.BwTwo,
                    DisplayOnBoard = true,
                    IdpromMachineType = 0x52,   // the IPC PROM's IDPROM check
                    IsSparcV8 = false,
                    PmegCount = 128,
                    ContextCount = 8,
                    CacheLineBytes = 16,
                    HasScsi = true,
                    HasAudio = true,
                    HasLance = true,
                    PromSize = 128 * 1024,
                    // OpenBoot image naming itself "SPARCstation IPC", SHA1 277936D3...;
                    // source listed in docs/PROM-IMAGES.md.
                    PromFileNames = new[] { "ipc.bin" },
                },

                Sun4cMachineVariant.IPX => new Sun4cMachineConfig
                {
                    Variant = Sun4cMachineVariant.IPX,
                    ConfigId = "ipx",
                    DisplayName = "Sun SPARCstation IPX (4/50)",
                    CpuClockHz = 40_000_000,
                    SbusClockHz = 20_000_000,
                    HasAsyncErrorDataRegisters = true,
                    HasMemoryErrorRegister = true,
                    RamSizeBytes = 32 * 1024 * 1024,
                    // The GX is on the board at slot 3 (see DisplayOnBoard); slot 1 is empty.
                    DefaultDisplay = Sun4cDisplayType.CgSix,
                    DisplayOnBoard = true,
                    IdpromMachineType = 0x57,   // not verified
                    Fpu = SparcFpuModel.Cy7C602,
                    IsSparcV8 = true,
                    PmegCount = 256,
                    ContextCount = 8,
                    CacheTagContexts = 16,
                    CacheRules = Sun4cCacheRules.SparcStation2,
                    CacheLineBytes = 32,          // vac-linesize 0x20 in ipx-29.rom
                    HasScsi = true,
                    HasLance = true,
                    HasAudio = true,
                    PromSize = 256 * 1024,
                    // OBP 2.9 from the oldsilicon.com Sun ROM archive (README, PROM images).
                    PromFileNames = new[] { "ipx-29.rom" },
                },

                Sun4cMachineVariant.ELC => new Sun4cMachineConfig
                {
                    Variant = Sun4cMachineVariant.ELC,
                    ConfigId = "elc",
                    DisplayName = "Sun SPARCstation ELC (4/25)",
                    CpuClockHz = 33_000_000,
                    RamSizeBytes = 16 * 1024 * 1024,
                    DefaultDisplay = Sun4cDisplayType.CgThree,
                    IdpromMachineType = 0x56,   // not verified
                    IsSparcV8 = true,
                    PmegCount = 256,
                    ContextCount = 8,
                    CacheLineBytes = 0,           // not known
                    HasScsi = false,                 // diskless
                    PromSize = 256 * 1024,
                },

                Sun4cMachineVariant.SLC => new Sun4cMachineConfig
                {
                    Variant = Sun4cMachineVariant.SLC,
                    ConfigId = "slc",
                    DisplayName = "Sun SPARCstation SLC (4/20)",
                    CpuClockHz = 20_000_000,
                    CpuTiming = SparcTimingModel.L64801,   // inferred, see CpuTiming
                    RamSizeBytes = 16 * 1024 * 1024,
                    DefaultDisplay = Sun4cDisplayType.BwTwo,
                    IdpromMachineType = 0x54,   // not verified
                    IsSparcV8 = false,
                    PmegCount = 128,
                    ContextCount = 8,
                    CacheLineBytes = 0,           // not known
                    HasScsi = false,                 // diskless
                    PromSize = 128 * 1024,
                },

                _ => throw new ArgumentOutOfRangeException(nameof(variant), variant, "Unknown Sun-4c variant."),
            };
        }
    }
}
