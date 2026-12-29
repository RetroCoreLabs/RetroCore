//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.Sun4m
{
    // ============================================================================
    //  Sun-4m Machine Family — Variant Definitions
    // ============================================================================
    //
    //  Six within-family variants on the SuperSPARC / microSPARC silicon with
    //  the SRMMU (SPARC Reference MMU v8, 3-level page walk) and the SLAVIO
    //  chipset. Differ in CPU clock, RAM ceiling, default framebuffer, IDPROM
    //  byte and max-CPU count. Sun4mMicroSparcMachine is the board of the LX and
    //  the Classic, Sun4mMicroSparc2Machine of the SS5 and SS4, Sun4mMachine of the SS10
    //  and SS20 and of the OpenBIOS entry, which is no real Sun.
    //
    //  Sun-4c (SS1, SS1+, SS2, IPC, IPX, ELC, SLC) is out of scope here —
    //  use RetroCore.Machines.Sun4c instead. Parsing a sun4c
    //  configId throws a clear ArgumentException.
    //
    //  Memory map (per SunOS sys/sun4m/):
    //    0x00000000+    RAM (up to 256 MiB on SS10/SS20, 32–64 MiB on others)
    //    0x10000000     IOMMU registers          — Sun4mIommu (TODO)
    //    0x50000000     TCX framebuffer          — SunTcx on the SPARCstation 4
    //    0x70000000     SLAVIO misc / system ctl — SlavioMisc (TODO)
    //    0x71000000     SCC keyboard / mouse     — Z8530 (have)
    //    0x71100000     SCC serial (ttya / ttyb) — Z8530 (have)
    //    0x71200000     MK48T08 NVRAM + TOD      — MK48T08 (TODO; MK48T02 placeholder)
    //    0x71400000     i82077 floppy            — (deferred)
    //    0x71800000     SLAVIO AUX1              — SlavioMisc (TODO)
    //    0x71900000     SLAVIO AUX2              — SlavioMisc (TODO)
    //    0x71D00000     SLAVIO Timer             — SlavioTimer (TODO)
    //    0x71E00000     SLAVIO Interrupt Ctrl    — SlavioIntCtl (TODO)
    //    0x78400000     SPARC32 DMA              — Sparc32Dma (TODO)
    //    0x78800000     NCR 53C90 ESP SCSI       — SunESPBoard (have, DMA not wired)
    //    0x78C00000     AMD Am7990 LANCE         — SunLance (have)
    //    0xFFD00000     OpenBIOS PROM (1 MiB)    — placeholder bytes
    //
    //  IDPROM machine-type bytes (per SunOS sys/machine/idprom.h):
    //    0x80 = SS5, SS4, LX              0x72 = SS10
    //    0x72 = SS20 too (real SS20 IDPROM, kernel.org prtconfs)     0x73 = Classic
    //    (LX: real banners print Host ID 80bcb0bf, the machine type byte then the serial number)
    //
    //  References:
    //    SunOS 4.1.x sys/sun4m/
    //    NCR89C105 SLAVIO data sheet, TMS390S10 (microSPARC) guide, SPARC Reference MMU specification
    // ============================================================================

    /// <summary>
    /// Sun-4m silicon variants — six SPARCstation models that share the
    /// SuperSPARC / microSPARC + SRMMU + IOMMU + SLAVIO chipset.
    /// </summary>
    public enum Sun4mMachineVariant
    {
        /// <summary>SPARCstation 5 — microSPARC II @ 70/85/110 MHz, 32 MiB default, TCX framebuffer. Simplest sun4m.</summary>
        SS5,

        /// <summary>SPARCstation 4 — microSPARC II @ 110 MHz, single SBus slot. Budget variant of SS5.</summary>
        SS4,

        /// <summary>SPARCstation 10 — SuperSPARC @ 36/40/50 MHz, up to 4 CPUs via MBus.</summary>
        SS10,

        /// <summary>SPARCstation 20 — SuperSPARC II @ 50/60/75 MHz, up to 4 CPUs.</summary>
        SS20,

        /// <summary>SPARCstation LX (Sun-4/30) — microSPARC @ 50 MHz, CG6 framebuffer.</summary>
        LX,

        /// <summary>SPARCclassic — microSPARC @ 50 MHz, CG3 framebuffer.</summary>
        Classic,

        /// <summary>No real Sun: the board OpenBIOS runs on, with the SPARCstation 5's addresses and a cgthree.</summary>
        OpenBios,
    }

    /// <summary>
    /// The frame buffer a Sun-4m model has on its board, as its own boot PROM names it. The
    /// cgfourteen is not built.
    /// </summary>
    public enum Sun4mDisplayType
    {
        /// <summary>TCX: 8-bit or 24-bit colour. The SPARCstation 4's PROM names it. The 8-bit one is built.</summary>
        Tcx,

        /// <summary>
        /// cgfourteen: the frame buffer the SPARCstation 10 and 20 PROMs name (Sun OBP 2.25,
        /// "cgfourteen" at offset 190098 of the SS10's and 190090 of the SS20's). Not built.
        /// </summary>
        CgFourteen,

        /// <summary>cgthree: 8-bit colour, Bt458 RAMDAC. Stands in for the TCX and the cgfourteen.</summary>
        CgThree,

        /// <summary>cgsix — 8-bit accelerated color (GX), Bt458. Default for LX.</summary>
        CgSix,

        /// <summary>No framebuffer (headless / netboot). Construction-time only.</summary>
        None,
    }

    /// <summary>
    /// Configuration record for a single Sun-4m machine variant.
    /// </summary>
    public sealed class Sun4mMachineConfig
    {
        /// <summary>Which silicon variant this config row describes.</summary>
        public Sun4mMachineVariant Variant { get; init; }

        /// <summary>Lower-case configId string. Matches the public ctor parameter on <c>Sun4mMachine</c>.</summary>
        public string ConfigId { get; init; } = "";

        /// <summary>Human-readable name shown in launcher UIs and trace output.</summary>
        public string DisplayName { get; init; } = "";

        /// <summary>Nominal CPU clock frequency in hertz.</summary>
        public uint CpuClockHz { get; init; }

        /// <summary>
        /// The SBus clock in hertz on the SPARCstation 4, 5, 10 and 20; 0 on the others, which have their own rule.
        /// </summary>
        /// <remarks>
        /// SPARCstation 4 and 5: the CPU clock divided by <see cref="SbusClockDivisor"/>.
        /// SPARCstation 10 and 20:
        /// The clock-frequency of the sbus node in the prtconf of a real machine: 0x01312D00 on an
        /// SS10 with a 40 MHz MBus, 0x017D7840 on an SS20 with a 50 MHz MBus.
        /// </remarks>
        public uint SbusClockHz { get; init; }

        /// <summary>
        /// The board's divide control jumpers on a microSPARC-II: CPU clocks to an SBus clock.
        /// </summary>
        /// <remarks>
        /// The prtconf of real machines: sbus clock-frequency 0x014FB180 (22 MHz) on a 110 MHz SS4,
        /// so 5; 0x016409D5 (23.3 MHz) on a 70 MHz SS5, so 3. The 85 MHz SS5 has 4: 85 MHz / 3 would
        /// be above the SBus's 25 MHz, and its jumper table gives 21.25 MHz.
        /// </remarks>
        public int SbusClockDivisor { get; init; }

        /// <summary>
        /// The board's memory speed jumpers on a microSPARC-II, as TRCR MEMSP shows them: 0 to 3 for
        /// 70, 85, 100 and 125 MHz. A 110 MHz board is set to 100 MHz.
        /// </summary>
        public int MemorySpeedSelect { get; init; }

        /// <summary>Default RAM size in bytes when the host doesn't override.</summary>
        public uint RamSizeBytes { get; init; }

        /// <summary>Default framebuffer pixel width.</summary>
        public int ScreenWidth { get; init; } = 1152;

        /// <summary>Default framebuffer pixel height.</summary>
        public int ScreenHeight { get; init; } = 900;

        /// <summary>The frame buffer on the model's board. Nothing reads it yet.</summary>
        public Sun4mDisplayType DefaultDisplay { get; init; } = Sun4mDisplayType.Tcx;

        /// <summary>IDPROM machine-type byte (stored at IDPROM[1]; PROM reads it during POST).</summary>
        public byte IdpromMachineType { get; init; }

        /// <summary>PROM image size in bytes. OpenBIOS / OBP 2.x PROMs are 1 MiB.</summary>
        public uint PromSize { get; init; } = 1024 * 1024;

        /// <summary>Maximum number of CPUs this variant supports. 1 on SS5 / SS4 / LX / Classic; 4 on SS10 / SS20.</summary>
        public int MaxCpus { get; init; } = 1;

        /// <summary>
        /// Ordered fallback chain of PROM filenames the host probes when loading
        /// this variant's PROM. Empty until a real PROM is identified per
        /// variant; in the meantime the placeholder PROM is all 0xFF.
        /// </summary>
        public string[] PromFileNames { get; init; } = System.Array.Empty<string>();

        /// <summary>Every accepted configId string for the sun4m subset (plus legacy 4/30 alias for LX).</summary>
        public static readonly string[] ValidConfigIds =
        {
            "ss5", "ss4", "ss10", "ss20", "lx", "4/30", "classic", "scls", "openbios",
        };

        /// <summary>True when <paramref name="configId"/> names a Sun-4c model — these belong to <c>Machines.Sun4c</c>.</summary>
        public static bool IsSun4cConfigId(string configId)
        {
            if (string.IsNullOrEmpty(configId)) return false;
            string lower = configId.ToLowerInvariant();
            return lower == "ss1"
                || lower == "ss1+"
                || lower == "ss2"
                || lower == "ipc" || lower == "4/40"
                || lower == "ipx" || lower == "4/50"
                || lower == "elc" || lower == "4/25"
                || lower == "slc" || lower == "4/20"
                || lower == "4/60" || lower == "4/65" || lower == "4/75";
        }

        /// <summary>
        /// Parse a configId into a <see cref="Sun4mMachineVariant"/>. Throws
        /// <see cref="ArgumentException"/> for Sun-4c or unknown ids.
        /// </summary>
        public static Sun4mMachineVariant ParseConfigId(string configId)
        {
            if (string.IsNullOrEmpty(configId))
                throw new ArgumentException("configId must not be null or empty.", nameof(configId));

            string lower = configId.ToLowerInvariant();

            if (IsSun4cConfigId(lower))
            {
                throw new ArgumentException(
                    $"configId '{configId}' names a Sun-4c variant; use RetroCore.Machines.Sun4c.",
                    nameof(configId));
            }

            return lower switch
            {
                "ss5" => Sun4mMachineVariant.SS5,
                "ss4" => Sun4mMachineVariant.SS4,
                "ss10" => Sun4mMachineVariant.SS10,
                "ss20" => Sun4mMachineVariant.SS20,
                "lx" or "4/30" => Sun4mMachineVariant.LX,
                "classic" or "scls" => Sun4mMachineVariant.Classic,
                "openbios" => Sun4mMachineVariant.OpenBios,
                _ => throw new ArgumentException($"Unknown Sun-4m configId '{configId}'.", nameof(configId)),
            };
        }

        /// <summary>
        /// Static config row per variant.
        /// </summary>
        public static Sun4mMachineConfig ForVariant(Sun4mMachineVariant variant)
        {
            return variant switch
            {
                Sun4mMachineVariant.SS5 => new Sun4mMachineConfig
                {
                    Variant = Sun4mMachineVariant.SS5,
                    ConfigId = "ss5",
                    DisplayName = "Sun SPARCstation 5",
                    CpuClockHz = 85_000_000,
                    SbusClockHz = 21_250_000,
                    SbusClockDivisor = 4,
                    MemorySpeedSelect = 1,
                    RamSizeBytes = 32u * 1024u * 1024u,
                    DefaultDisplay = Sun4mDisplayType.Tcx,
                    IdpromMachineType = 0x80,
                    PromFileNames = new[] { "ss5.bin" },
                },

                Sun4mMachineVariant.SS4 => new Sun4mMachineConfig
                {
                    Variant = Sun4mMachineVariant.SS4,
                    ConfigId = "ss4",
                    DisplayName = "Sun SPARCstation 4",
                    CpuClockHz = 110_000_000,
                    SbusClockHz = 22_000_000,
                    SbusClockDivisor = 5,
                    MemorySpeedSelect = 2,
                    RamSizeBytes = 32u * 1024u * 1024u,
                    DefaultDisplay = Sun4mDisplayType.Tcx,
                    // The idprom of a real SS4 (prtconf): 01 80 08 00 20 ...
                    IdpromMachineType = 0x80,
                    // Its own Sun PROM (Sun4mSS4Machine); the dump in hand says "SPARCstation 4".
                    PromFileNames = new[] { "ss4.bin" },
                },

                Sun4mMachineVariant.SS10 => new Sun4mMachineConfig
                {
                    Variant = Sun4mMachineVariant.SS10,
                    ConfigId = "ss10",
                    DisplayName = "Sun SPARCstation 10",
                    CpuClockHz = 40_000_000,
                    SbusClockHz = 20_000_000,
                    RamSizeBytes = 64u * 1024u * 1024u,
                    DefaultDisplay = Sun4mDisplayType.CgFourteen,
                    IdpromMachineType = 0x72,
                    MaxCpus = 4,
                    // ss10_v2.25_rom is the name the real Sun OBP 2.25 dump carries (512 KB,
                    // SHA-1 db13d85b02f181eb7fce4c38b11996ff64116619, see README); it comes first so
                    // the real PROM wins over the other SS10 file names. No OpenBIOS: without the
                    // real Sun PROM the machine shows the missing-ROM notice (Ronny, 2026-11-17).
                    PromFileNames = new[] { "ss10_v2.25_rom", "ss10.bin", "ss10-rom.bin" },
                },

                Sun4mMachineVariant.SS20 => new Sun4mMachineConfig
                {
                    Variant = Sun4mMachineVariant.SS20,
                    ConfigId = "ss20",
                    DisplayName = "Sun SPARCstation 20",
                    CpuClockHz = 50_000_000,
                    SbusClockHz = 25_000_000,
                    RamSizeBytes = 64u * 1024u * 1024u,
                    DefaultDisplay = Sun4mDisplayType.CgFourteen,
                    // 0x72, the same byte as the SS10: the IDPROM of a real SS20 (kernel.org
                    // prtconfs tree, file ss20, idprom 01720800.20213d63...) has format 01 and
                    // machine type 72. 0x71 (the old value) is not an SS20.
                    IdpromMachineType = 0x72,
                    MaxCpus = 4,
                    // ss20_v2.25_rom is the name the real Sun OBP 2.25 dump carries (512 KB,
                    // SHA-1 ee78312069522094950884d5bcb21f691eb6f31e, see README); it comes first so
                    // the real PROM wins over any other SS20 file name. No OpenBIOS: without the
                    // real Sun PROM the machine shows the missing-ROM notice (Ronny, 2026-11-17).
                    PromFileNames = new[] { "ss20_v2.25_rom", "ss20.bin", "ss20-rom.bin" },
                },

                Sun4mMachineVariant.LX => new Sun4mMachineConfig
                {
                    Variant = Sun4mMachineVariant.LX,
                    ConfigId = "lx",
                    DisplayName = "Sun SPARCstation LX (4/30)",
                    CpuClockHz = 50_000_000,
                    RamSizeBytes = 32u * 1024u * 1024u,
                    DefaultDisplay = Sun4mDisplayType.CgSix,
                    // Real LX banners print Host ID 80bcb0bf with Ethernet address 8:0:20:bc:b0:bf, and the
                    // host ID is the machine type byte followed by the serial number.
                    IdpromMachineType = 0x80,
                    PromFileNames = new[] { "lx.bin" },
                },

                Sun4mMachineVariant.Classic => new Sun4mMachineConfig
                {
                    Variant = Sun4mMachineVariant.Classic,
                    ConfigId = "classic",
                    DisplayName = "Sun SPARCclassic",
                    CpuClockHz = 50_000_000,
                    RamSizeBytes = 32u * 1024u * 1024u,
                    // 801-3137-10 Part One, Table 5-1: slot 3 is "Sun CG3 Video".
                    DefaultDisplay = Sun4mDisplayType.CgThree,
                    IdpromMachineType = 0x73,
                    PromFileNames = new[] { "classic.bin" },
                },

                Sun4mMachineVariant.OpenBios => new Sun4mMachineConfig
                {
                    Variant = Sun4mMachineVariant.OpenBios,
                    ConfigId = "openbios",
                    DisplayName = "Sun-4m with OpenBIOS",
                    CpuClockHz = 85_000_000,
                    RamSizeBytes = 32u * 1024u * 1024u,
                    DefaultDisplay = Sun4mDisplayType.CgThree,
                    IdpromMachineType = 0x80,
                    PromFileNames = new[] { "openbios-sparc32" },
                },

                _ => throw new ArgumentOutOfRangeException(nameof(variant), variant, "Unknown Sun-4m variant."),
            };
        }
    }
}
