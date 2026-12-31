//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.Sun3
{
    // ============================================================================
    //  Sun-3 Machine Family — Variant Definitions
    // ============================================================================
    //
    //  Seven within-family variants, all on the MC68020 + Sun custom MMU
    //  device set. Differ only in config-driven tunables (CPU clock, RAM,
    //  IDPROM byte, VME presence). Single Sun3Machine [Machine] class
    //  covers all seven per the Layer-6 enum-variant pattern documented in
    //  src/docs/architecture/sun3-machine-port-briefing.md.
    //
    //  Sun-3x (3/80 Hydra and 3/460 Pegasus) is OUT OF SCOPE for this
    //  package — it ships MC68030 + integrated PMMU + 32-bit VA + PROM at
    //  0xFEFE0000, a meaningfully different architecture that lands in
    //  its own RetroCore.Machines.Sun3x package in a
    //  follow-up session. Passing a "3x80" / "3x460" configId surfaces it
    //  through IsSun3xConfigId so the machine ctor can throw with a clear
    //  message.
    //
    //  Sun-3 silicon:
    //    CPU:         Motorola 68020 + optional 68881 FPU
    //    MMU:         Sun custom segmap/pagemap, accessed via FC=3 control space
    //    VA:          28-bit (256 MB, mask 0x0FFFFFFF)
    //    Page size:   8 KB, 16 pages/PMEG, 2048 segments/context, 8 contexts
    //    PROM base:   0x0FEF0000 (64 KB)
    //    Monitor VA:  0x0FE00000 - 0x0FF00000
    //    Boot bypass: FC=6 + Enable.NOTBOOT=0 -> reads PROM directly
    //    IDPROM:      0x11 (3/75,140,160), 0x12 (3/50), 0x13 (3/260),
    //                 0x14 (3/110), 0x17 (3/60)
    //
    //  Source references (SunOS 4.1.3, paths relative to 413/sys/):
    //    stand/mon/h/sunromvec.h       -- struct sunromvec, romp defines
    //                                     Sun-3 romp = 0x0FEF0000 (line 257)
    //    stand/mon/sun3/cpu.addrs.h    -- PROM_BASE=0x0FEF0000, OBIO device addresses
    //    sun3/mmu.h                    -- Sun-3 custom MMU (ADDRESS_MASK=0x0FFFFFFF)
    //    sun3/pte.h                    -- Sun-3 PTE format (segmap/pagemap)
    //    boot/sun3/srt0.s              -- Sun-3 boot block startup (V_TRANSLATION)
    //    boot/lib/m68k/genassym.c      -- V_TRANSLATION = &romp->v_translation
    // ============================================================================

    /// <summary>
    /// Sun-3 silicon variants — seven MC68020-based desktop and deskside
    /// workstations that share the same Sun custom MMU and OBIO device tree.
    /// </summary>
    /// <remarks>
    /// Sun-3 variants:
    /// - 50, 60: desktop, no VME. 68020, Sun MMU, PROM at 0x0FEF0000.
    /// - 75, 110: desktop with VME. 68020, Sun MMU.
    /// - 140, 160: "Carrera" VME deskside. 68020, Sun MMU.
    /// - 260: VME rackmount. 68020, Sun MMU.
    ///
    /// Sun-3x (3/80 Hydra, 3/460 Pegasus) is intentionally NOT in this enum;
    /// it lives in a separate <c>RetroCore.Machines.Sun3x</c>
    /// package because it differs at the architecture level (different CPU,
    /// MMU, PROM base, VA width).
    /// </remarks>
    public enum Sun3MachineVariant
    {
        /// <summary>Sun-3/50 — Desktop, 8 MB RAM, 15 MHz 68020, no VME slots.</summary>
        Sun3_50,

        /// <summary>Sun-3/60 — Desktop, 4-24 MB RAM, 20 MHz 68020, no VME slots. Default Sun-3 variant; boots SunOS in the legacy emulator.</summary>
        Sun3_60,

        /// <summary>Sun-3/75 — Desktop with VME, 16.67 MHz 68020.</summary>
        Sun3_75,

        /// <summary>Sun-3/110 — Desktop with VME, 16.67 MHz 68020.</summary>
        Sun3_110,

        /// <summary>Sun-3/140 — Carrera deskside, 16-32 MB, 16.67 MHz 68020.</summary>
        Sun3_140,

        /// <summary>Sun-3/160 — Carrera deskside, 16-32 MB, 16.67 MHz 68020.</summary>
        Sun3_160,

        /// <summary>Sun-3/260 — VME rackmount, up to 32 MB, 25 MHz 68020.</summary>
        Sun3_260,
    }

    /// <summary>
    /// Hardware configuration for a single Sun-3 machine variant.
    /// </summary>
    /// <remarks>
    /// Each variant is a static row in <see cref="ForVariant"/>; the
    /// <see cref="Sun3Machine"/> ctor consumes one of these to wire up its
    /// bus, CPU, MMU, and chips. The struct shape is lifted verbatim from
    /// <c>Emulated.Machines/Sun/Sun3/Sun3MachineConfig.cs</c>; only the
    /// namespace changed and the Sun-3x variants moved to the separate
    /// Sun-3x package (see <see cref="Sun3MachineVariant"/> remarks).
    /// </remarks>
    public struct Sun3MachineConfig
    {
        /// <summary>Variant identifier.</summary>
        public Sun3MachineVariant Variant { get; }

        /// <summary>Display name, e.g. "Sun-3/60".</summary>
        public string DisplayName { get; }

        /// <summary>RAM size in bytes. Sun-3: 8-32 MB.</summary>
        public uint RamSizeBytes { get; }

        /// <summary>CPU clock in Hz.</summary>
        public uint CpuClockHz { get; }

        /// <summary>Whether this model has VME expansion slots.</summary>
        public bool HasVmeSlots { get; }

        /// <summary>Standard resolution width.</summary>
        public int ScreenWidth { get; }

        /// <summary>Standard resolution height.</summary>
        public int ScreenHeight { get; }

        /// <summary>ConfigID string for this variant (e.g. "60").</summary>
        public string ConfigId { get; }

        /// <summary>Enable bwtwo monochrome framebuffer. Mutable — set via CONFIG display before boot.</summary>
        public bool HasMonoDisplay { get; set; }

        /// <summary>Enable cgtwo color framebuffer. Mutable — set via CONFIG display before boot.</summary>
        public bool HasColorDisplay { get; set; }

        /// <summary>Enable CG6 accelerated color framebuffer (P4 bus). Mutable — set via CONFIG display before boot.</summary>
        public bool HasCgSixDisplay { get; set; }

        /// <summary>
        /// IDPROM machine type byte for this variant.
        /// Sun-3: 0x11-0x18.
        /// The PROM reads this to determine display config, boot devices, and model name.
        /// </summary>
        public byte IdpromMachineType { get; }

        /// <summary>
        /// PROM base physical address. Sun-3: 0x0FEF0000 (64 KB PROM in 28-bit VA space).
        /// This is where the sunromvec structure lives (romp pointer).
        /// </summary>
        public uint PromBase { get; }

        /// <summary>PROM size in bytes. Sun-3: 0x10000 (64 KB).</summary>
        public uint PromSize { get; }

        /// <summary>
        /// Start of monitor-reserved VA range (MONSTART). Sun-3: 0x0FE00000.
        /// No user or kernel code should remap addresses in MONSTART..MONEND.
        /// </summary>
        public uint MonitorStart { get; }

        /// <summary>End of monitor-reserved VA range (MONEND). Sun-3: 0x0FF00000.</summary>
        public uint MonitorEnd { get; }

        /// <summary>
        /// Physical address of the Intersil ICM7170 clock (TOD).
        /// Sun-3: OBIO 0x060000 (accessed via FC=3 control space).
        /// </summary>
        public uint ClockPhysBase { get; }

        /// <summary>Construct a Sun-3 variant config row.</summary>
        public Sun3MachineConfig(
            Sun3MachineVariant variant,
            string displayName,
            string configId,
            uint ramSizeBytes,
            uint cpuClockHz,
            bool hasVmeSlots,
            byte idpromMachineType,
            uint promBase,
            uint promSize,
            uint monitorStart,
            uint monitorEnd,
            uint clockPhysBase = 0,
            int screenWidth = 1152,
            int screenHeight = 900,
            bool hasMonoDisplay = true,
            bool hasColorDisplay = false)
        {
            Variant = variant;
            DisplayName = displayName;
            ConfigId = configId;
            RamSizeBytes = ramSizeBytes;
            CpuClockHz = cpuClockHz;
            HasVmeSlots = hasVmeSlots;
            ScreenWidth = screenWidth;
            ScreenHeight = screenHeight;
            HasMonoDisplay = hasMonoDisplay;
            HasColorDisplay = hasColorDisplay;
            HasCgSixDisplay = false;
            IdpromMachineType = idpromMachineType;
            PromBase = promBase;
            PromSize = promSize;
            MonitorStart = monitorStart;
            MonitorEnd = monitorEnd;
            ClockPhysBase = clockPhysBase;
        }

        // ── Sun-3 address constants (MC68020, 28-bit VA) ──
        // From SunOS 4.1.3 sys/stand/mon/sun3/cpu.addrs.h
        private const uint Sun3_PROM_Base = 0x0FEF0000;    // PROM_BASE
        private const uint Sun3_PROM_Size = 0x00010000;    // 64 KB
        private const uint Sun3_MonStart = 0x0FE00000;     // MONSTART
        private const uint Sun3_MonEnd = 0x0FF00000;       // MONEND
        private const uint Sun3_RTC_OBIO = 0x00060000;     // Intersil ICM7170 OBIO offset

        /// <summary>All valid configID strings for this package: the seven Sun-3 variants.</summary>
        public static readonly string[] ValidConfigIds =
            { "50", "60", "75", "110", "140", "160", "260" };

        /// <summary>
        /// True when <paramref name="configId"/> names a Sun-3x model — those
        /// are out of scope for this package and <see cref="Sun3Machine"/>
        /// rejects them at construction time. Aliases match the legacy
        /// <c>Emulated.Machines.Sun.Sun3.Sun3MachineConfig.ParseConfigId</c>
        /// so users moving from the legacy emulator get the same predictable
        /// failure mode.
        /// </summary>
        public static bool IsSun3xConfigId(string configId)
        {
            if (string.IsNullOrEmpty(configId)) return false;
            string upper = configId.Trim().ToUpperInvariant();
            return upper == "3X80" || upper == "SUN3X80" || upper == "80X"
                || upper == "3X460" || upper == "SUN3X460" || upper == "460X";
        }

        /// <summary>
        /// Get configuration for a variant.
        /// </summary>
        public static Sun3MachineConfig ForVariant(Sun3MachineVariant variant)
        {
            return variant switch
            {
                Sun3MachineVariant.Sun3_50 => new Sun3MachineConfig(
                    Sun3MachineVariant.Sun3_50,
                    "Sun-3/50",
                    "50",
                    ramSizeBytes: 8 * 1024 * 1024,
                    // Jumper J0123 as set at the factory: Sun Field Engineer Handbook, Volume I,
                    // December 1990, page CPU-29. Volume II's parts list calls the same boards
                    // "16.67Mhz"; the jumper is what sets the clock. Older boards ran at 12.5.
                    cpuClockHz: 15_000_000,
                    hasVmeSlots: false,
                    idpromMachineType: 0x12,
                    promBase: Sun3_PROM_Base,
                    promSize: Sun3_PROM_Size,
                    monitorStart: Sun3_MonStart,
                    monitorEnd: Sun3_MonEnd,
                    clockPhysBase: Sun3_RTC_OBIO),

                Sun3MachineVariant.Sun3_60 => new Sun3MachineConfig(
                    Sun3MachineVariant.Sun3_60,
                    "Sun-3/60",
                    "60",
                    // Sun-3/60 max = 24MB (4MB onboard + 20MB expansion)
                    ramSizeBytes: 24 * 1024 * 1024,
                    // Sun-3/60 CPU schematic, drawing 501-1205-01, July 1987, sheet 1: the 40 MHz
                    // oscillator U110 divided by two in U113 clocks the 68020 and the 68881. Sun-3 Hardware
                    // Configuration Guide, November 1989, page 7, table 1-1: 20 MHz.
                    cpuClockHz: 20_000_000,
                    hasVmeSlots: false,
                    idpromMachineType: 0x17,
                    promBase: Sun3_PROM_Base,
                    promSize: Sun3_PROM_Size,
                    monitorStart: Sun3_MonStart,
                    monitorEnd: Sun3_MonEnd,
                    clockPhysBase: Sun3_RTC_OBIO),

                Sun3MachineVariant.Sun3_75 => new Sun3MachineConfig(
                    Sun3MachineVariant.Sun3_75,
                    "Sun-3/75",
                    "75",
                    ramSizeBytes: 16 * 1024 * 1024,
                    cpuClockHz: 16_670_000,
                    hasVmeSlots: true,
                    idpromMachineType: 0x11,
                    promBase: Sun3_PROM_Base,
                    promSize: Sun3_PROM_Size,
                    monitorStart: Sun3_MonStart,
                    monitorEnd: Sun3_MonEnd,
                    clockPhysBase: Sun3_RTC_OBIO),

                Sun3MachineVariant.Sun3_110 => new Sun3MachineConfig(
                    Sun3MachineVariant.Sun3_110,
                    "Sun-3/110",
                    "110",
                    ramSizeBytes: 16 * 1024 * 1024,
                    cpuClockHz: 16_670_000,
                    hasVmeSlots: true,
                    idpromMachineType: 0x14,
                    promBase: Sun3_PROM_Base,
                    promSize: Sun3_PROM_Size,
                    monitorStart: Sun3_MonStart,
                    monitorEnd: Sun3_MonEnd,
                    clockPhysBase: Sun3_RTC_OBIO),

                Sun3MachineVariant.Sun3_140 => new Sun3MachineConfig(
                    Sun3MachineVariant.Sun3_140,
                    "Sun-3/140",
                    "140",
                    ramSizeBytes: 16 * 1024 * 1024,
                    cpuClockHz: 16_670_000,
                    hasVmeSlots: true,
                    idpromMachineType: 0x11,
                    promBase: Sun3_PROM_Base,
                    promSize: Sun3_PROM_Size,
                    monitorStart: Sun3_MonStart,
                    monitorEnd: Sun3_MonEnd,
                    clockPhysBase: Sun3_RTC_OBIO),

                Sun3MachineVariant.Sun3_160 => new Sun3MachineConfig(
                    Sun3MachineVariant.Sun3_160,
                    "Sun-3/160",
                    "160",
                    ramSizeBytes: 16 * 1024 * 1024,
                    // The Sun 3004 board, jumper J400: the same handbook, pages CPU-37 and CPU-39.
                    cpuClockHz: 16_670_000,
                    hasVmeSlots: true,
                    idpromMachineType: 0x11,
                    promBase: Sun3_PROM_Base,
                    promSize: Sun3_PROM_Size,
                    monitorStart: Sun3_MonStart,
                    monitorEnd: Sun3_MonEnd,
                    clockPhysBase: Sun3_RTC_OBIO),

                Sun3MachineVariant.Sun3_260 => new Sun3MachineConfig(
                    Sun3MachineVariant.Sun3_260,
                    "Sun-3/260",
                    "260",
                    ramSizeBytes: 16 * 1024 * 1024,
                    cpuClockHz: 25_000_000,
                    hasVmeSlots: true,
                    idpromMachineType: 0x13,
                    promBase: Sun3_PROM_Base,
                    promSize: Sun3_PROM_Size,
                    monitorStart: Sun3_MonStart,
                    monitorEnd: Sun3_MonEnd,
                    clockPhysBase: Sun3_RTC_OBIO),

                _ => throw new ArgumentOutOfRangeException(nameof(variant), variant, "Unknown Sun-3 variant."),
            };
        }

        /// <summary>
        /// Parse configId to <see cref="Sun3MachineVariant"/>. Throws
        /// <see cref="ArgumentException"/> for Sun-3x configIds (out of scope
        /// for this package; use the Sun3x package) and for unknown values.
        /// Accepts the same Sun-3 ids as the legacy emulator's parser
        /// (verified against <c>Emulated.Machines/Sun/Sun3/Sun3MachineConfig.cs</c>).
        /// </summary>
        /// <param name="configId">Variant identifier — one of <see cref="ValidConfigIds"/>.</param>
        public static Sun3MachineVariant ParseConfigId(string configId)
        {
            if (string.IsNullOrEmpty(configId))
                throw new ArgumentException("configId must not be null or empty.", nameof(configId));

            string upper = configId.Trim().ToUpperInvariant();

            if (IsSun3xConfigId(upper))
            {
                throw new ArgumentException(
                    $"configId '{configId}' names a Sun-3x variant; Sun-3x is out of scope for "
                    + "RetroCore.Machines.Sun3. Use the dedicated Sun-3x package instead.",
                    nameof(configId));
            }

            return upper switch
            {
                "50" => Sun3MachineVariant.Sun3_50,
                "60" => Sun3MachineVariant.Sun3_60,
                "75" => Sun3MachineVariant.Sun3_75,
                "110" => Sun3MachineVariant.Sun3_110,
                "140" => Sun3MachineVariant.Sun3_140,
                "160" => Sun3MachineVariant.Sun3_160,
                "260" => Sun3MachineVariant.Sun3_260,
                _ => throw new ArgumentException($"Unknown Sun-3 configId '{configId}'.", nameof(configId)),
            };
        }
    }
}
