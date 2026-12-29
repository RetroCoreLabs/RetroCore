//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base.Help;

namespace RetroCore.Machines.MacClassic
{
    // ── Compact Macintosh family members as unique catalogue machines ──────────
    //
    // Each member is its own [Machine] entry, following the same unsealed-base +
    // thin-sealed-subclass pattern BBC Micro and Apple II use. The base class
    // MacClassicMachine is itself the Macintosh Plus entry (id "macclassic", its
    // default configId); the subclasses below pin the other ids and pass their
    // configId to the base constructor, which does all the per-model wiring
    // (RAM size, SCSI presence, SCC/IWM address ranges, overlay behaviour) in
    // BuildComponents.
    //
    //   macclassic   Macintosh Plus  (the base class) — default, verified boot
    //   mac128       Macintosh 128K  — 128 KB, no SCSI
    //   mac512       Macintosh 512K  — 512 KB, no SCSI
    //   macse        Macintosh SE    — 4 MB max, SCSI, expansion slot, write-clears-overlay
    //
    // ROMs / disks / config are shared via the "Macintosh" folder (FolderName).
    // [MediaDirectory] is Inherited=true so the subclasses inherit the base's
    // disk / hard-disk folders (the 128K and 512K take the hard-disk one away with
    // [NoMediaDirectory], having no SCSI port). [MachineRom] is Inherited=false and each model
    // takes a ROM of its own, so each declares its slot.

    /// <summary>
    /// Apple Macintosh 128K (1984) — the original Macintosh: MC68000 @ 7.8336 MHz,
    /// 128 KB RAM, no SCSI, single-sided 400K IWM floppy.
    /// </summary>
    [Machine(
        CpuClockHz = 7_833_600,
        FolderName = "Macintosh",
        WindowTitle = "Macintosh 128K Emulator",
        Description = "Apple Macintosh 128K (1984) — the original Mac: MC68000 @ 7.8336 MHz, 128 KB RAM, 512x342 1-bit, VIA / SCC / IWM, single-sided 400K floppy, no SCSI.",
        ScreenWidth = 512, ScreenHeight = 342,
        XFactor = 1, YFactor = 1,   // square pixels; see MacClassicMachine
        Mouse = MouseType.MacQuadrature,
        Id = "mac128",
        DisplayName = "Macintosh 128K",
        Family = "MC68K",
        Vendor = "Apple Computer",
        Tags = new[] { "apple", "macintosh", "mac128", "mc68000", "compact-mac" })]
    [MachineRom("rom", Required = true,
        Description = "Macintosh 128K ROM, 64 KB (checksum 28BA61CE). Found by its contents under any name; pick a file here to force one.",
        Files = new[] { "28BA61CE - Macintosh-128k.ROM", "Mac128K.ROM", "mac128k.rom", "28BA61CE.ROM", "28ba61ce.rom" },
        Sizes = new[] { 65536 },
        TestedMd5 = "1d7f52d2d490524954f6afce083d9593")]
    [MachineOption(Name = FloppyOption, Default = "chip", Values = "chip",
        ValueDescriptions = "chip=Apple's 64 KB ROM untouched: its own floppy driver runs the emulated IWM chip and the 400K drive",
        Description = "How the floppy is served. The 128K has the chip path only: its 64 KB ROM has no floppy driver header the host-served patch knows, so Apple's ROM drives the emulated IWM and the drive turns at the speed the ROM sets.")]
    // No SCSI port on this model, so no hard-disk folder (the Plus base class declares one).
    [NoMediaDirectory(MachineMediaType.HardDisks)]
    [MachineHelp("CompactMac", "Macintosh")]
    public sealed class Mac128Machine : MacClassicMachine
    {
        /// <summary>Constructs a Macintosh 128K.</summary>
        public Mac128Machine() : base("128") { }
    }

    /// <summary>
    /// Apple Macintosh 512K (1984, "Fat Mac") — MC68000 @ 7.8336 MHz, 512 KB RAM,
    /// no SCSI, single-sided 400K IWM floppy.
    /// </summary>
    [Machine(
        CpuClockHz = 7_833_600,
        FolderName = "Macintosh",
        WindowTitle = "Macintosh 512K Emulator",
        Description = "Apple Macintosh 512K (1984, \"Fat Mac\") — MC68000 @ 7.8336 MHz, 512 KB RAM, 512x342 1-bit, VIA / SCC / IWM, single-sided 400K floppy, no SCSI.",
        ScreenWidth = 512, ScreenHeight = 342,
        XFactor = 1, YFactor = 1,   // square pixels; see MacClassicMachine
        Mouse = MouseType.MacQuadrature,
        Id = "mac512",
        DisplayName = "Macintosh 512K",
        Family = "MC68K",
        Vendor = "Apple Computer",
        Tags = new[] { "apple", "macintosh", "mac512", "mc68000", "compact-mac" })]
    [MachineRom("rom", Required = true,
        Description = "Macintosh 512K ROM, 64 KB (checksum 28BA4E50). Found by its contents under any name; pick a file here to force one.",
        Files = new[] { "28BA4E50 - Macintosh-512k.ROM", "Mac512K.ROM", "mac512k.rom", "28BA4E50.ROM", "28ba4e50.rom" },
        Sizes = new[] { 65536 },
        TestedMd5 = "db7e6d3205a2b48023fba5aa867ac6d6")]
    [MachineOption(Name = FloppyOption, Default = "chip", Values = "chip",
        ValueDescriptions = "chip=Apple's 64 KB ROM untouched: its own floppy driver runs the emulated IWM chip and the 400K drive",
        Description = "How the floppy is served. The 512K has the chip path only: its 64 KB ROM has no floppy driver header the host-served patch knows, so Apple's ROM drives the emulated IWM and the drive turns at the speed the ROM sets.")]
    // No SCSI port on this model, so no hard-disk folder (the Plus base class declares one).
    [NoMediaDirectory(MachineMediaType.HardDisks)]
    [MachineHelp("CompactMac", "Macintosh")]
    public sealed class Mac512Machine : MacClassicMachine
    {
        /// <summary>Constructs a Macintosh 512K.</summary>
        public Mac512Machine() : base("512") { }
    }

    /// <summary>
    /// Apple Macintosh SE (1987) — MC68000 @ 7.8336 MHz, up to 4 MB RAM, NCR5380
    /// SCSI, a single expansion slot, and the write-clears-overlay memory behaviour.
    /// </summary>
    [Machine(
        CpuClockHz = 7_833_600,
        FolderName = "Macintosh",
        WindowTitle = "Macintosh SE Emulator",
        Description = "Apple Macintosh SE (1987) — MC68000 @ 7.8336 MHz, up to 4 MB RAM, 512x342 1-bit, VIA / SCC / IWM, NCR5380 SCSI, expansion slot, write-clears-overlay. Narrower SCC/IWM decode than the 128/512/Plus.",
        ScreenWidth = 512, ScreenHeight = 342,
        XFactor = 1, YFactor = 1,   // square pixels; see MacClassicMachine
        Mouse = MouseType.MacQuadrature,
        Id = "macse",
        DisplayName = "Macintosh SE",
        Family = "MC68K",
        Vendor = "Apple Computer",
        Tags = new[] { "apple", "macintosh", "macse", "mc68000", "compact-mac" })]
    [MachineRom("rom", Required = true,
        Description = "Macintosh SE ROM, 256 KB (checksum B2E362A8). Found by its contents under any name; pick a file here to force one.",
        Files = new[] { "B2E362A8 - Mac SE.ROM", "MacSE.ROM", "macse.rom", "B2E362A8.ROM", "b2e362a8.rom" },
        Sizes = new[] { 262144 },
        TestedMd5 = "9fb38bdcc0d53d9d380897ee53dc1322")]
    [MachineHelp("CompactMac", "Macintosh")]
    public sealed class MacSEMachine : MacClassicMachine
    {
        /// <summary>Constructs a Macintosh SE.</summary>
        public MacSEMachine() : base("SE") { }
    }
}
