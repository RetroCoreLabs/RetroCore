//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base.Help;

namespace RetroCore.Machines.Coco
{
    // ─────────────────────────────────────────────────────────────────────────
    // Per-model catalogue entries. Each is a thin subclass that pins a CocoModel
    // via its parameterless constructor (the host attaches machines with
    // Activator.CreateInstance, so every entry needs a distinct type with a
    // no-arg ctor). They share the "Coco" FolderName, so every variant resolves
    // ROMs from the same  Machines\Coco\ROMs  folder; the [MachineRom] slots
    // differ per model (filenames + accepted sizes).
    //
    // ROMs are user-supplied (copyrighted Microsoft/Tandy BASIC) and resolved at
    // runtime by the generic RomManager — no ROM bytes ship in this package.
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// TRS-80 Color Computer (1980) — MC6809E, MC6847 VDG, Color BASIC, 16 KB RAM.
    /// </summary>
    [Machine(
        FolderName = "Coco",
        CpuClockHz = 894_886,
        WindowTitle = "TRS-80 Color Computer",
        Description = "TRS-80 Color Computer (1980) — MC6809E @ 0.895 MHz, MC6847 VDG, Color BASIC, 16 KB RAM.",
        ScreenWidth = 256, ScreenHeight = 192,
        XFactor = 2, YFactor = 2,
        Id = "coco1",
        DisplayName = "TRS-80 Color Computer",
        Family = "MC6809",
        Vendor = "Tandy / Radio Shack",
        Tags = new[] { "micro", "6809", "coco", "tandy", "home-computer", "1980" })]
    [MediaDirectory(MachineMediaType.Cartridges, "Cartridges", "CoCo cartridge ROMs (.rom, .ccc)")]
    [MediaDirectory(MachineMediaType.Tapes, "Tapes", "Cassette tapes (.cas)")]
    [MediaDirectory(MachineMediaType.Disks, "Disks", "Disk BASIC floppy images (.dsk, .vdk, .jvc)")]
    [MediaDirectory(MachineMediaType.Programs, "Programs", "Programs and BASIC source")]
    [MachineRom("basic", Required = true,
        Description = "Color BASIC ROM (8 KB) or a combined Extended+Color 16 KB image.",
        Files = new[] { "bas13.rom", "bas12.rom", "bas11.rom", "bas10.rom", "coco.rom", "colorbasic.rom", "COLORBAS.ROM" },
        Sizes = new[] { 0x2000, 0x4000 },
        TestedMd5 = "c2fc43556eb6b7b25bdf5955bd9df825")]
    [MachineRom("extbasic", Required = false,
        Description = "Extended Color BASIC ROM (8 KB). Optional — only present on Extended CoCos.",
        Files = new[] { "extbas11.rom", "extbas10.rom", "extbasic.rom", "EXTBAS.ROM" },
        Sizes = new[] { 0x2000 },
        TestedMd5 = "21070aa0496142b886c562bf76d7c113")]
    [MachineRom("disk", Required = false,
        Description = "Disk Extended Color BASIC ROM (8 KB) of the disk interface. Goes into the cartridge port with the first disk.",
        Files = new[] { "disk11.rom", "disk10.rom", "fd502.rom" },
        Sizes = new[] { 0x2000 },
        TestedMd5 = "8cab28f4b7311b8df63c07bb3b59bfd5")]
    // Cartridge ROM at $C000-$FEFF. No file names: a ROM in the shared Coco ROMs folder (disk11.rom is there for the
    // CoCo 3) must not change how this machine boots, so it is loaded only with --rom:cart=FILE or the ROM Manager.
    [MachineRom("cart", Required = false,
        Description = "Cartridge ROM (8 or 16 KB) at $C000-$FEFF, e.g. HDB-DOS for DriveWire over the Becker port (hdbdw3bck.rom, with --becker). Loaded only when given (--rom:cart=FILE).",
        Sizes = new[] { 0x2000, 0x4000 })]
    [MachineHelp("Coco")]
    public sealed class Coco1Machine : Coco12MachineBase
    {
        /// <summary>Construct a TRS-80 Color Computer (CoCo 1).</summary>
        public Coco1Machine() : base(CocoModel.Coco1) { }
    }

    /// <summary>
    /// TRS-80 Color Computer 2 (1983) — MC6809E, MC6847T1 VDG (lowercase) or
    /// MC6847, Extended Color BASIC, 64 KB RAM.
    /// </summary>
    /// <remarks>
    /// The MC6847T1 is in the last models: 26-3127B, 26-3134B and 26-3136B (Radio Shack
    /// Technical Bulletin CC:28, 1984). The others have the MC6847: <c>--vdg=mc6847</c>.
    /// </remarks>
    [Machine(
        FolderName = "Coco",
        CpuClockHz = 894_886,
        WindowTitle = "TRS-80 Color Computer 2",
        Description = "TRS-80 Color Computer 2 (1983) — MC6809E @ 0.895 MHz, MC6847T1 VDG, Extended Color BASIC, 64 KB RAM.",
        ScreenWidth = 256, ScreenHeight = 192,
        XFactor = 2, YFactor = 2,
        Id = "coco2",
        DisplayName = "TRS-80 Color Computer 2",
        Family = "MC6809",
        Vendor = "Tandy / Radio Shack",
        Tags = new[] { "micro", "6809", "coco", "coco2", "tandy", "home-computer", "1983" })]
    [MachineOption(Name = VdgOption, Kind = MachineOptionKind.Enum, Default = VdgT1, Values = VdgT1 + "|" + VdgFirst,
        ValueLabels = VdgT1 + "=With small letters|" + VdgFirst + "=Capital letters only",
        ValueDescriptions = VdgT1 + "=The MC6847T1 of the last models (26-3127B, 26-3134B, 26-3136B)|" + VdgFirst + "=The MC6847 of the first models, the same as in the Color Computer 1",
        Description = "The video chip. The last Color Computer 2 models can show small letters; the first ones show capital letters only.")]
    [MediaDirectory(MachineMediaType.Cartridges, "Cartridges", "CoCo cartridge ROMs (.rom, .ccc)")]
    [MediaDirectory(MachineMediaType.Tapes, "Tapes", "Cassette tapes (.cas)")]
    [MediaDirectory(MachineMediaType.Disks, "Disks", "Disk BASIC floppy images (.dsk, .vdk, .jvc)")]
    [MediaDirectory(MachineMediaType.Programs, "Programs", "Programs and BASIC source")]
    [MachineRom("basic", Required = true,
        Description = "Color BASIC ROM (8 KB) or a combined Extended+Color 16 KB image.",
        Files = new[] { "bas13.rom", "bas12.rom", "coco2.rom", "coco2b.rom", "colorbasic.rom", "COLORBAS.ROM" },
        Sizes = new[] { 0x2000, 0x4000 },
        TestedMd5 = "c2fc43556eb6b7b25bdf5955bd9df825")]
    [MachineRom("extbasic", Required = false,
        Description = "Extended Color BASIC ROM (8 KB). Optional — folded into a 16 KB 'basic' image when supplied combined.",
        Files = new[] { "extbas11.rom", "extbas10.rom", "extbasic.rom", "EXTBAS.ROM" },
        Sizes = new[] { 0x2000 },
        TestedMd5 = "21070aa0496142b886c562bf76d7c113")]
    [MachineRom("disk", Required = false,
        Description = "Disk Extended Color BASIC ROM (8 KB) of the disk interface. Goes into the cartridge port with the first disk.",
        Files = new[] { "disk11.rom", "disk10.rom", "fd502.rom" },
        Sizes = new[] { 0x2000 },
        TestedMd5 = "8cab28f4b7311b8df63c07bb3b59bfd5")]
    // Cartridge ROM at $C000-$FEFF. No file names: a ROM in the shared Coco ROMs folder (disk11.rom is there for the
    // CoCo 3) must not change how this machine boots, so it is loaded only with --rom:cart=FILE or the ROM Manager.
    [MachineRom("cart", Required = false,
        Description = "Cartridge ROM (8 or 16 KB) at $C000-$FEFF, e.g. HDB-DOS for DriveWire over the Becker port (hdbdw3bck.rom, with --becker). Loaded only when given (--rom:cart=FILE).",
        Sizes = new[] { 0x2000, 0x4000 })]
    [MachineHelp("Coco")]
    public sealed class Coco2Machine : Coco12MachineBase
    {
        /// <summary>Construct a TRS-80 Color Computer 2 (CoCo 2).</summary>
        public Coco2Machine() : base(CocoModel.Coco2) { }
    }
}
