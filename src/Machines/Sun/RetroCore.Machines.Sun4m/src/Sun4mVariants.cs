//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines;

namespace RetroCore.Machines.Sun4m
{
    // ── Sun-4m family members as their own catalogue machines ─────────────────
    //
    // Same unsealed-base plus thin-sealed-subclass pattern as Sun4cVariants.cs. Sun4mMachine itself
    // is the SPARCstation 5 entry (id "sun4m"), and Sun4mLxMachine is the LX (id "sun4m-lx"). Each
    // subclass below pins one more model and passes it to the base constructor, which does all the
    // per-model wiring from Sun4mMachineConfig and loads the PROM the config names:
    //
    //   sun4m-ss4      SPARCstation 4     ss5.bin, ss5-rom.bin, openbios-sparc32
    //   sun4m-ss10     SPARCstation 10    ss10_v2.25_rom, ss10.bin, ss10-rom.bin (no OpenBIOS)
    //   sun4m-ss20     SPARCstation 20    ss20_v2.25_rom, ss20.bin, ss20-rom.bin (no OpenBIOS)
    //
    // The SS10 and SS20 need the real Sun PROM: their slot is Required and lists no OpenBIOS, so
    // without it the host shows the missing-ROM notice (Ronny's decision of 2026-11-17,
    // Sun4mMachine.PromSlotReport). The SS5 keeps OpenBIOS.
    //   sun4m-classic  SPARCclassic       classic.bin, ss5.bin, openbios-sparc32
    //
    // What the files on hand are, checked by their bytes on 2026-10-29: openbios-sparc32 holds the
    // text "OpenBIOS"; ss5.bin holds neither "OpenBIOS" nor "Sun Microsystems" in plain text (the SS5
    // test reads it as Sun's own PROM); ss4.bin holds "Sun Microsystems" but no config lists it.
    // So today the SS4 and the SPARCclassic boot ss5.bin, the SS10 loads Sun's OBP 2.25 from
    // ss10_v2.25_rom (the name that dump carries), and the SS20 loads Sun's OBP 2.25 from
    // ss20_v2.25_rom. Like the SS5 entry these are work in progress (TODO.md).
    //
    // [Machine] and [MachineRom] are not inherited, so each subclass declares both. The
    // [MediaDirectory] folders are inherited, so every model shares the "Sun4m" folder.

    /// <summary>
    /// Sun SPARCstation 4: microSPARC II at 110 MHz, one SBus slot, TCX frame buffer.
    /// </summary>
    /// <remarks>
    /// Built on <see cref="Sun4mSs5Machine"/>: the SS4 has the SS5's microSPARC-II, and runs its own
    /// Sun PROM (<c>ss4.bin</c>, 512 KB, "SPARCstation 4" in its banner text). What the SS4 board has
    /// that the SS5 board does not (one SBus slot, the on-board TCX) is not built; the PROM stops
    /// with a named exception where it reaches one.
    /// </remarks>
    [Machine(
        // The Sun abort key, shown in a host's window title (text kept beside the key mapping).
        KeyHints = new[] { RetroCore.Chips.Sun.SunKeyboardMapper.AbortKeyHint },
        // F11 is the Sun L1 (Stop) key: a host window gives it to the machine and keeps it off full screen.
        ClaimedHostKeys = new[] { RetroCore.Abstractions.Input.HostKey.F11 },
        CpuClockHz = 110_000_000,
        FolderName = "Sun4m",
        WindowTitle = "SPARCstation 4 Emulator (WIP)",
        Description = "Sun SPARCstation 4, Sun-4m: microSPARC II at 110 MHz, run from the real Sun boot PROM (ss4.bin) on the SPARCstation 5 board model. WORK IN PROGRESS: does not reach the ok prompt yet and has no screen; the console is ttya. See TODO.md.",
        Id = "sun4m-ss4",
        DisplayName = "Sun SPARCstation 4 (WIP)",
        Family = "SPARC",
        Vendor = "Sun Microsystems",
        ScreenWidth = 1024,
        ScreenHeight = 768,
        XFactor = 1,
        YFactor = 1,
        Tags = new[] { "sun", "sun-4m", "sparc", "v8", "workstation", "sparcstation", "ss4", "wip" })]
    [MachineRom("prom", Required = true,
        Description = "SPARCstation 4 boot PROM (512 KB).",
        Files = new[] { "ss4.bin" })]
    public sealed class Sun4mSS4Machine : Sun4mSs5Machine
    {
        /// <summary>
        /// Constructs a SPARCstation 4 with an empty PROM, for a host that loads <c>ss4.bin</c> afterwards.
        /// </summary>
        public Sun4mSS4Machine() : base(Sun4mMachineVariant.SS4) { }

        /// <summary>
        /// Constructs a SPARCstation 4 from a boot PROM image.
        /// </summary>
        /// <param name="promImage">
        /// The raw PROM image (<c>ss4.bin</c>); it is placed at physical address <c>0x70000000</c>.
        /// </param>
        public Sun4mSS4Machine(byte[] promImage) : base(Sun4mMachineVariant.SS4, promImage) { }
    }

    /// <summary>
    /// Sun SPARCstation 10: SuperSPARC, up to four CPUs on the MBus, cgfourteen frame buffer (not built).
    /// </summary>
    [Machine(
        // The Sun abort key, shown in a host's window title (text kept beside the key mapping).
        KeyHints = new[] { RetroCore.Chips.Sun.SunKeyboardMapper.AbortKeyHint },
        // F11 is the Sun L1 (Stop) key: a host window gives it to the machine and keeps it off full screen.
        ClaimedHostKeys = new[] { RetroCore.Abstractions.Input.HostKey.F11 },
        CpuClockHz = 40_000_000,
        FolderName = "Sun4m",
        WindowTitle = "SPARCstation 10 Emulator (WIP)",
        Description = "Sun SPARCstation 10, Sun-4m: SuperSPARC at 40 MHz, SRMMU, IOMMU and SLAVIO, 64 MB RAM. Needs the real Sun PROM (ss10_v2.25_rom); without it the machine shows the missing-ROM notice. WORK IN PROGRESS: the Sun-4m family does not boot yet; see TODO.md.",
        Id = "sun4m-ss10",
        DisplayName = "Sun SPARCstation 10 (WIP)",
        Family = "SPARC",
        Vendor = "Sun Microsystems",
        ScreenWidth = 1024,
        ScreenHeight = 768,
        XFactor = 1,
        YFactor = 1,
        Tags = new[] { "sun", "sun-4m", "sparc", "v8", "workstation", "sparcstation", "ss10", "wip" })]
    [MachineRom("prom", Required = true,
        Description = "SPARCstation 10 PROM (Sun OBP 2.25, ss10_v2.25_rom or ss10.bin).",
        Files = new[] { "ss10_v2.25_rom", "ss10.bin", "ss10-rom.bin" })]
    public sealed class Sun4mSS10Machine : Sun4mMachine
    {
        /// <summary>
        /// Constructs a SPARCstation 10.
        /// </summary>
        public Sun4mSS10Machine() : base(Sun4mMachineVariant.SS10) { }
    }

    /// <summary>
    /// Sun SPARCstation 20: SuperSPARC II, up to four CPUs on the MBus, cgfourteen frame buffer (not built).
    /// </summary>
    /// <remarks>
    /// About the real machine:
    /// https://oldcomputer.info/pc/sun20/index.htm
    /// </remarks>
    [Machine(
        // The Sun abort key, shown in a host's window title (text kept beside the key mapping).
        KeyHints = new[] { RetroCore.Chips.Sun.SunKeyboardMapper.AbortKeyHint },
        // F11 is the Sun L1 (Stop) key: a host window gives it to the machine and keeps it off full screen.
        ClaimedHostKeys = new[] { RetroCore.Abstractions.Input.HostKey.F11 },
        CpuClockHz = 50_000_000,
        FolderName = "Sun4m",
        WindowTitle = "SPARCstation 20 Emulator (WIP)",
        Description = "Sun SPARCstation 20, Sun-4m: SuperSPARC II at 50 MHz, SRMMU, IOMMU and SLAVIO, 64 MB RAM. Needs the real Sun PROM (ss20_v2.25_rom); without it the machine shows the missing-ROM notice. WORK IN PROGRESS: the Sun-4m family does not boot yet; see TODO.md. About the real machine: https://oldcomputer.info/pc/sun20/index.htm",
        Id = "sun4m-ss20",
        DisplayName = "Sun SPARCstation 20 (WIP)",
        Family = "SPARC",
        Vendor = "Sun Microsystems",
        ScreenWidth = 1024,
        ScreenHeight = 768,
        XFactor = 1,
        YFactor = 1,
        Tags = new[] { "sun", "sun-4m", "sparc", "v8", "workstation", "sparcstation", "ss20", "wip" })]
    [MachineRom("prom", Required = true,
        Description = "SPARCstation 20 PROM (Sun OBP 2.25, ss20_v2.25_rom or ss20.bin).",
        Files = new[] { "ss20_v2.25_rom", "ss20.bin", "ss20-rom.bin" })]
    public sealed class Sun4mSS20Machine : Sun4mMachine
    {
        /// <summary>
        /// Constructs a SPARCstation 20.
        /// </summary>
        public Sun4mSS20Machine() : base(Sun4mMachineVariant.SS20) { }
    }

    /// <summary>
    /// Sun SPARCclassic: microSPARC at 50 MHz, CG6 frame buffer.
    /// </summary>
    [Machine(
        // The Sun abort key, shown in a host's window title (text kept beside the key mapping).
        KeyHints = new[] { RetroCore.Chips.Sun.SunKeyboardMapper.AbortKeyHint },
        // F11 is the Sun L1 (Stop) key: a host window gives it to the machine and keeps it off full screen.
        ClaimedHostKeys = new[] { RetroCore.Abstractions.Input.HostKey.F11 },
        CpuClockHz = 50_000_000,
        FolderName = "Sun4m",
        WindowTitle = "SPARCclassic Emulator (WIP)",
        Description = "Sun SPARCclassic, Sun-4m: microSPARC at 50 MHz, SRMMU, IOMMU and SLAVIO, 32 MB RAM. Boots the SS5 PROM (ss5.bin) until a SPARCclassic PROM image is present. WORK IN PROGRESS: the Sun-4m family does not boot yet; see TODO.md.",
        Id = "sun4m-classic",
        DisplayName = "Sun SPARCclassic (WIP)",
        Family = "SPARC",
        Vendor = "Sun Microsystems",
        ScreenWidth = 1024,
        ScreenHeight = 768,
        XFactor = 1,
        YFactor = 1,
        Tags = new[] { "sun", "sun-4m", "sparc", "v8", "workstation", "sparcclassic", "classic", "wip" })]
    [MachineRom("prom", Required = false,
        Description = "SPARCclassic PROM (classic.bin); the SS5 PROM (ss5.bin), else OpenBIOS (openbios-sparc32), when it is missing.",
        Files = new[] { "classic.bin", "ss5.bin", "openbios-sparc32" })]
    public sealed class Sun4mClassicMachine : Sun4mMachine
    {
        /// <summary>
        /// Constructs a SPARCclassic.
        /// </summary>
        public Sun4mClassicMachine() : base(Sun4mMachineVariant.Classic) { }
    }
}
