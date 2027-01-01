//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines;
using RetroCore.Chips.Commodore.Denise;
using RetroCore.Machines.Amiga.Board;

namespace RetroCore.Machines.Amiga
{
    /// <summary>
    /// Commodore Amiga 1200, PAL, advanced chip set, 2 MB of chip memory, up to 8 MB of fast
    /// memory on a card, and an IDE port for a hard disk. It can also have 4 or 8 MB of chip memory, which no
    /// real Amiga has.
    /// </summary>
    [Machine(
        Id = "amiga1200",
        DisplayName = "Amiga 1200",
        FolderName = "Amiga",
        WindowTitle = "Amiga 1200 Emulator",
        Description = "Commodore Amiga 1200 (PAL): MC68EC020 at 14.19 MHz, advanced chip set, 2 MB chip memory, IDE.",
        Vendor = "Commodore",
        Family = "MC68K",
        CpuClockHz = (long)PalClockHz * 2,
        ScreenWidth = DeniseBase.PictureWidth,
        ScreenHeight = DeniseBase.PictureHeight,
        XFactor = 1,
        YFactor = 1,
        Tags = new[] { "commodore", "amiga", "amiga-1200", "mc68020", "home-computer", "1992" })]
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "Kickstart ROM files, 512 KB (kick-a1200.rom)")]
    [MediaDirectory(MachineMediaType.Disks, "Disks", "Floppy disk images, 880 KB (.adf)")]
    [MediaDirectory(MachineMediaType.HardDisks, "HardDisks", "Hard disk images for the IDE port (.hdf, .img, .vhd, .hda, .hdd, .dsk)")]
    [MediaDirectory(MachineMediaType.OpticalDisks, "CD", "CD images for the IDE CD drive (.iso, .cue)")]
    // The folder is shared with the Amiga 500, whose usual file is kickstart.rom, so this one has another name.
    [MachineRom("kickstart", Required = true,
        Description = "Kickstart for the Amiga 1200, 512 KB (3.0 and later), at $F80000-$FFFFFF.",
        Files = new[] { "kick-a1200.rom" },
        Sizes = new[] { 0x80000 })]
    // Checksums measured on the files, 29 December 2026. The first one present is used when there is no
    // kick-a1200.rom.
    [MachineRomVariant("kickstart", "3.1", Label = "Kickstart 3.1 (40.68)",
        Sha1 = "e21545723fe8374e91342617604f1b3d703094f1",
        Description = "Kickstart 3.1 for the A1200. 512 KB.")]
    [MachineRomVariant("kickstart", "3.0", Label = "Kickstart 3.0 (39.106)",
        Sha1 = "70033828182fffc7ed106e5373a8b89dda76faa5",
        Description = "The ROM the A1200 was first sold with. 512 KB.")]
    [MachineRomVariant("kickstart", "3.1.4", Label = "Kickstart 3.1.4 (46.143)",
        Sha1 = "6355a9ed5dc840422f9b73308a91be0d0bb506bd",
        Description = "Hyperion's Kickstart 3.1.4 for the A1200. 512 KB.")]
    [MachineRom("blizzard1230", Required = false,
        Description = "ROM of the Blizzard 1230 IV processor card, 32 KB.",
        Files = new[] { "blizzard-1230-iv.rom" },
        Sizes = new[] { 0x8000 })]
    [MachineRomVariant("blizzard1230", "iv", Label = "Blizzard 1230 IV", Sha1 = "4d3e7fd0a1a4c3aee17c5de3cbe1af03447aff92")]
    // The chip on the card holds 32 KB; copies read by a program on the Amiga can be shorter or longer.
    [MachineRom("blizzard1230iii", Required = false,
        Description = "ROM of the Blizzard 1230 III processor card. The card works without it.",
        Files = new[] { "blizzard-1230-iii.rom" },
        Sizes = new[] { 0x4000, 0x8000, 0x10000 })]
    [MachineOption(Name = "rom", RomVariants = "kickstart", Default = RomVariantCatalogue.DefaultChoice,
        Description = "Which Kickstart the machine uses: the usual file, or another version found in the ROMs folder. In an .ini script: machine.start amiga1200 --args \"--rom=3.0\".")]
    [MachineOption(Name = "chipram", Values = "2048|4096|8192", ValueLabels = "2048=2 MB|4096=4 MB (not possible on a real Amiga)|8192=8 MB (not possible on a real Amiga)", Default = "2048",
        Description = "Chip memory. No real Amiga has more than 2 MB. 4 and 8 MB leave no room for fast memory on a card. In an .ini script: machine.start amiga1200 --args \"--chipram=8192\".")]
    [MachineOption(Name = "fastram", Values = "0|1024|2048|4096|6144|8192", ValueLabels = "0=None|1024=1 MB|2048=2 MB|4096=4 MB|6144=6 MB|8192=8 MB", Default = "0",
        Description = "Fast memory on a card in the trapdoor, which the chips cannot reach. Not together with a processor card. In an .ini script: machine.start amiga1200 --args \"--fastram=8192\".")]
    [MachineOption(Name = "cpucard", Values = "none|blizzard1230-1|blizzard1230-2|blizzard1230-4|blizzard1230-8|blizzard1230-16|blizzard1230-32|blizzard1230-64|blizzard1230-128|blizzard1230iii-4|blizzard1230iii-8|blizzard1230iii-16|blizzard1230iii-32",
        ValueLabels = "none=None|blizzard1230-1=Blizzard 1230 IV, 1 MB|blizzard1230-2=Blizzard 1230 IV, 2 MB|blizzard1230-4=Blizzard 1230 IV, 4 MB|blizzard1230-8=Blizzard 1230 IV, 8 MB|blizzard1230-16=Blizzard 1230 IV, 16 MB|blizzard1230-32=Blizzard 1230 IV, 32 MB|blizzard1230-64=Blizzard 1230 IV, 64 MB|blizzard1230-128=Blizzard 1230 IV, 128 MB|blizzard1230iii-4=Blizzard 1230 III, 4 MB|blizzard1230iii-8=Blizzard 1230 III, 8 MB|blizzard1230iii-16=Blizzard 1230 III, 16 MB|blizzard1230iii-32=Blizzard 1230 III, 32 MB", Default = "none",
        Description = "A processor card in the trapdoor, in place of the fast memory: 68030 at 50 MHz with its own memory. The 1230 IV needs its ROM. The memory of the 1230 III is where Amiga Unix can use it. In an .ini script: machine.start amiga1200 --args \"--cpucard=blizzard1230-64\".")]
    [MachineOption(Name = "fpu", Values = "none|68882", ValueLabels = "none=None (as sold)|68882=68882", Default = "none",
        Description = "The floating point chip in the socket of the processor card. Needs the card. In an .ini script: machine.start amiga1200 --args \"--cpucard=blizzard1230-64 --fpu=68882\".")]
    [MachineOption(Name = FloppyDrivesOption, Values = "1|2|3|4", ValueLabels = "1=DF0|2=DF0 and DF1|3=DF0 to DF2|4=DF0 to DF3", Default = "1", Tab = MachineOptionTab.Media,
        Description = "How many floppy drives the machine has. In an .ini script: machine.start amiga1200 --args \"--floppy-drives=2\".")]
    [MachineOption(Name = "cdrom", Values = "off|on", ValueLabels = "off=Not fitted|on=Fitted", Default = "off", Tab = MachineOptionTab.Media,
        Description = "A CD drive as slave on the IDE cable, in the place of the second hard disk. Kickstart does not start from it. In an .ini script: machine.start amiga1200 --args \"--cdrom=on\".")]
    [MachineOption(Name = "keyboard", Values = "us|gb|no|dk|se",
        ValueLabels = "us=American|gb=British|no=Norwegian|dk=Danish|se=Swedish and Finnish", Default = "us",
        Description = "Which keyboard the on-screen keyboard shows. In an .ini script: machine.start amiga1200 --args \"--keyboard=no\".")]
    public sealed class Amiga1200Machine : AmigaMachineBase
    {
        /// <summary>
        /// Creates the machine with the Kickstart file from the ROM folder.
        /// </summary>
        public Amiga1200Machine()
            : this(null)
        {
        }

        /// <summary>
        /// Creates the machine.
        /// </summary>
        /// <param name="kickstart">
        /// A Kickstart image, or null for the file from the ROM folder.
        /// </param>
        public Amiga1200Machine(byte[]? kickstart)
            : base(AmigaModel.A1200, 0, kickstart)
        {
        }
    }
}
