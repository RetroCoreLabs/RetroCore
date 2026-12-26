//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.Sun2
{
    // ============================================================================
    //  Sun-2 Machine Family — Variant Definitions
    // ============================================================================
    //
    //  Two within-family variants — Sun-2/50 (VMEbus desktop) and Sun-2/120
    //  (Multibus deskside). Both run an MC68010 @ 10 MHz with the proprietary
    //  Sun-2 MMU (24-bit VA, 2 KB pages, 8 contexts × 512 segments, 256 PMEGs).
    //  Differ only in system bus type and boot ROM image — single Sun2Machine
    //  [Machine] class covers both per the Layer-6 enum-variant pattern
    //  documented in src/docs/architecture/sun2-machine-port-briefing.md.
    //
    //  MMU:       Hardware segmap → PMEG → PTE (Sun2MMU, Chips.Sun)
    //  CPU:       Motorola MC68010 @ 10 MHz
    //  Display:   SunBwTwo monochrome (Multibus variant, 1152x900 @ 66 Hz)
    //  Serial:    Z8530 SCC × 2 (keyboard/mouse + serial console)
    //  RTC:       National Semi MM58167B
    //  SCSI:      NCR5380 via Sun-2 SCSI host adapter (Multibus only by default)
    //  Ethernet:  3C400 (optional Multibus card)
    //
    //  Variant table:
    //    "50"  — Sun-2/50 (VMEbus desktop, BootRomVersion VME_Q,    ROM @ 0x40_0000)
    //    "120" — Sun-2/120 (Multibus deskside, BootRomVersion Multi_10f, ROM @ 0x7F_0000)
    //             [default for new Sun2Machine()]
    //
    //  References:
    //    src/docs/architecture/sun2-machine-port-briefing.md (authoritative)
    //    Emulated.Machines/Sun/Sun2/MachineSun2.cs (lines 140-205, variant info)
    //    Emulated.Machines/Sun/Sun2/MachineSun2Memory.cs (chip addresses)
    // ============================================================================

    /// <summary>
    /// Sun-2 silicon variants — two MC68010-based workstation models that
    /// share the same Sun-2 MMU and OBIO chipset but differ in expansion-bus
    /// type (VMEbus vs Multibus) and boot ROM image.
    /// </summary>
    public enum Sun2MachineVariant
    {
        /// <summary>Sun-2/50 — VMEbus desktop debut (1983), 5.25" disk + QIC tape, BootRomVersion VME_Q.</summary>
        Sun2_50,

        /// <summary>Sun-2/120 — Multibus deskside, boots NetBSD/SunOS in the legacy emulator. Default for <c>Sun2Machine</c>.</summary>
        Sun2_120,
    }

    /// <summary>
    /// Expansion-bus type carried by a Sun-2 variant. Drives boot-ROM
    /// selection and any per-bus MBMEM/MBIO device install in the
    /// <c>Sun2Machine</c> constructor.
    /// </summary>
    public enum Sun2BusType
    {
        /// <summary>Intel Multibus — Sun-2/120 / 2/170.</summary>
        Multibus,

        /// <summary>VMEbus / Eurocard — Sun-2/50 and later.</summary>
        VMEbus,
    }

    /// <summary>
    /// Configuration record for a single Sun-2 machine variant. Each variant
    /// is a static row in <see cref="ForVariant"/>; the <c>Sun2Machine</c>
    /// ctor consumes one of these to wire up its bus, CPU, MMU, and chips.
    /// </summary>
    public sealed class Sun2MachineConfig
    {
        /// <summary>Which silicon variant this config row describes.</summary>
        public Sun2MachineVariant Variant { get; init; }

        /// <summary>Lower-case configId string. Matches the public ctor parameter on <c>Sun2Machine</c>.</summary>
        public string ConfigId { get; init; } = "";

        /// <summary>Human-readable name shown in launcher UIs and trace output.</summary>
        public string DisplayName { get; init; } = "";

        /// <summary>Nominal CPU clock frequency in hertz. Always 10 MHz on Sun-2.</summary>
        public uint CpuClockHz { get; init; } = 10_000_000;

        /// <summary>Default RAM size in bytes when the host doesn't override. 4 MB ceiling on Sun-2; legacy default is 7 MB which exceeds the documented 4 MB but matches the working legacy emulator.</summary>
        public uint RamSizeBytes { get; init; } = 4u * 1024u * 1024u;

        /// <summary>Default framebuffer pixel width.</summary>
        public int ScreenWidth { get; init; } = 1152;

        /// <summary>Default framebuffer pixel height.</summary>
        public int ScreenHeight { get; init; } = 900;

        /// <summary>Bus type — drives ROM selection and per-bus device install.</summary>
        public Sun2BusType BusType { get; init; }

        /// <summary>PROM base address in OBMEM space (legacy bus mapping). Multibus = 0x7F_0000, VMEbus = 0x40_0000.</summary>
        public uint PromBaseAddress { get; init; }

        /// <summary>PROM length in bytes (32 KB ROM image on all Sun-2 variants).</summary>
        public uint PromSize { get; init; } = 0x8000;

        /// <summary>BwTwo framebuffer base address in OBMEM. Multibus puts it at 0x70_0000; VMEbus at 0x00_0000.</summary>
        public uint BwTwoBaseAddress { get; init; }

        /// <summary>Keyboard/mouse SCC base address. Multibus = 0x78_0000, VMEbus = 0x08_0000.</summary>
        public uint Scc1BaseAddress { get; init; }

        /// <summary>Every accepted configId string (case-insensitive on parse).</summary>
        public static readonly string[] ValidConfigIds = { "50", "120" };

        /// <summary>
        /// Parse a configId into a <see cref="Sun2MachineVariant"/>. Throws
        /// <see cref="ArgumentException"/> for unknown ids — the caller
        /// (typically the <c>Sun2Machine</c> ctor) should surface the
        /// exception, not silently default.
        /// </summary>
        /// <param name="configId">Variant identifier — one of <see cref="ValidConfigIds"/>.</param>
        public static Sun2MachineVariant ParseConfigId(string configId)
        {
            if (string.IsNullOrEmpty(configId))
                throw new ArgumentException("configId must not be null or empty.", nameof(configId));

            string lower = configId.ToLowerInvariant();
            return lower switch
            {
                "50" => Sun2MachineVariant.Sun2_50,
                "120" => Sun2MachineVariant.Sun2_120,
                _ => throw new ArgumentException($"Unknown Sun-2 configId '{configId}'. Valid values: 50, 120.", nameof(configId)),
            };
        }

        /// <summary>
        /// Static config row per variant. Address constants lifted verbatim
        /// from <c>Emulated.Machines/Sun/Sun2/MachineSun2Memory.cs</c> (the
        /// chip selection — NOT the bus class shape, which is replaced by
        /// canonical SystemBus + MachineBuilder).
        /// </summary>
        public static Sun2MachineConfig ForVariant(Sun2MachineVariant variant)
        {
            return variant switch
            {
                Sun2MachineVariant.Sun2_50 => new Sun2MachineConfig
                {
                    Variant = Sun2MachineVariant.Sun2_50,
                    ConfigId = "50",
                    DisplayName = "Sun-2/50",
                    BusType = Sun2BusType.VMEbus,
                    // VMEbus Sun-2/50 legacy memory layout:
                    //   PROM at 0x40_0000-0x4F_FFFF (32KB image, 0x40_0000+0x8000-1 = 0x40_7FFF used)
                    //   bwtwo at obmem 0x00_0000, SCC1 at obmem 0x08_0000
                    PromBaseAddress = 0x40_0000,
                    BwTwoBaseAddress = 0x00_0000,
                    Scc1BaseAddress = 0x08_0000,
                },

                Sun2MachineVariant.Sun2_120 => new Sun2MachineConfig
                {
                    Variant = Sun2MachineVariant.Sun2_120,
                    ConfigId = "120",
                    DisplayName = "Sun-2/120",
                    BusType = Sun2BusType.Multibus,
                    // Multibus Sun-2/120 legacy memory layout:
                    //   PROM at 0x7F_0000-0x7F_7FFF (32KB image)
                    //   bwtwo at obmem 0x70_0000, SCC1 at obmem 0x78_0000
                    PromBaseAddress = 0x7F_0000,
                    BwTwoBaseAddress = 0x70_0000,
                    Scc1BaseAddress = 0x78_0000,
                },

                _ => throw new ArgumentOutOfRangeException(nameof(variant), variant, "Unknown Sun-2 variant."),
            };
        }
    }
}
