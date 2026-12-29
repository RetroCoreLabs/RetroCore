//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines;
using RetroCore.Chips.Commodore.Denise;
using RetroCore.Machines.Amiga.Board;
using RetroCore.Machines.Base.Help;

namespace RetroCore.Machines.Amiga
{
    /// <summary>
    /// Commodore Amiga 500, PAL, original chip set.
    /// </summary>
    [Machine(
        Id = "amiga500",
        DisplayName = "Amiga 500",
        FolderName = "Amiga",
        WindowTitle = "Amiga 500 Emulator",
        Description = "Commodore Amiga 500 (PAL): MC68000 at 7.09 MHz, original chip set, 512 KB chip memory.",
        Vendor = "Commodore",
        Family = "MC68K",
        CpuClockHz = (long)PalClockHz,
        ScreenWidth = Denise8362.PictureWidth,
        ScreenHeight = Denise8362.PictureHeight,
        XFactor = 1,
        YFactor = 1,
        Tags = new[] { "commodore", "amiga", "amiga-500", "mc68000", "home-computer", "1987" })]
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "Kickstart ROM files, 256 KB or 512 KB (kickstart.rom)")]
    [MediaDirectory(MachineMediaType.Disks, "Disks", "Floppy disk images, 880 KB (.adf)")]
    [MediaDirectory(MachineMediaType.HardDisks, "HardDisks", "Hard disk images, for the SCSI and the IDE unit (.hdf, .img, .vhd, .hda, .hdd, .dsk)")]
    [MachineRom("kickstart", Required = true,
        Description = "Kickstart, 256 KB (1.2, 1.3) or 512 KB (2.0 and later), at $F80000-$FFFFFF.",
        Files = new[] { "kickstart.rom" },
        Sizes = new[] { 0x40000, 0x80000 })]
    // Checksums measured on the files, 26 December 2026. The first one present is used when there is no
    // kickstart.rom.
    [MachineRomVariant("kickstart", "3.1", Label = "Kickstart 3.1 (40.63)",
        Sha1 = "3b7f1493b27e212830f989f26ca76c02049f09ca",
        Description = "Kickstart 3.1 for the A500, A600 and A2000. 512 KB.")]
    [MachineRomVariant("kickstart", "3.1.4", Label = "Kickstart 3.1.4 (46.143)",
        Sha1 = "8a2405087ce182225656dd0b93069c45743f9e34",
        Description = "Hyperion's Kickstart 3.1.4 for the A500 and A600. 512 KB.")]
    [MachineRomVariant("kickstart", "1.3", Label = "Kickstart 1.3 (34.5)",
        Sha1 = "891e9a547772fe0c6c19b610baf8bc4ea7fcb785",
        Description = "The ROM most Amiga 500 machines were sold with. 256 KB; needs 512 KB of memory.")]
    [MachineRomVariant("kickstart", "2.04", Label = "Kickstart 2.04 (37.175)",
        Sha1 = "c5839f5cb98a7a8947065c3ed2f14f5f42e334a1",
        Description = "The ROM of the A500 Plus. 512 KB.")]
    [MachineRomVariant("kickstart", "1.2", Label = "Kickstart 1.2 (33.180)",
        Sha1 = "11f9e62cf299f72184835b7b2a70a16333fc0d88",
        Description = "Kickstart 1.2 for the A500, A1000 and A2000. 256 KB.")]
    [MachineRomVariant("kickstart", "1.1", Label = "Kickstart 1.1 PAL, from an A1000",
        Sha1 = "16df8b5fd524c5a1c7584b2457ac15aff9e3ad6d",
        Description = "Made for the A1000, which loads it from a floppy. 256 KB.")]
    [MachineRomVariant("kickstart", "1.0", Label = "Kickstart 1.0 NTSC, from an A1000",
        Sha1 = "00c15406beb4b8ab1a16aa66c05860e1a7c1ad79",
        Description = "Made for the A1000, which loads it from a floppy. 256 KB.")]
    [MachineRom("a590", Required = false,
        Description = "Boot ROM of the A590 hard disk unit, 16 KB.",
        Files = new[] { "a590.rom" },
        Sizes = new[] { 0x4000 })]
    // Checksums measured on the files by the scsi work, 26 December 2026.
    [MachineRomVariant("a590", "7.0", Label = "A590 7.0", Sha1 = "e50f01baf28998928554786372a82c333c91276e")]
    [MachineRomVariant("a590", "6.6", Label = "A590 6.6", Sha1 = "739bb828e874f0649360f59d26b5ed3fbc99bb66")]
    [MachineRomVariant("a590", "6.0", Label = "A590 6.0", Sha1 = "5e03bc618c862abe7bf79723b4eef4d21859a0f2")]
    [MachineOption(Name = "rom", RomVariants = "kickstart", Default = RomVariantCatalogue.DefaultChoice,
        Description = "Which Kickstart the machine uses: the usual file, or another version found in the ROMs folder. In an .ini script: machine.start amiga500 --args \"--rom=1.3\".")]
    [MachineOption(Name = "slowram", Values = "0|512|1024|1536", ValueLabels = "0=None|512=512 KB|1024=1 MB|1536=1.5 MB", Default = "1536",
        Description = "Memory in the trapdoor, at $C00000. In an .ini script: machine.start amiga500 --args \"--slowram=512\".")]
    [MachineOption(Name = "clock", Values = "on|off", ValueLabels = "on=Fitted|off=Not fitted", Default = "on",
        Description = "Battery clock, as on the A501 memory card: the Amiga knows the date and time when it starts. In an .ini script: machine.start amiga500 --args \"--clock=off\".")]
    [MachineOption(Name = FloppyDrivesOption, Values = "1|2|3|4", ValueLabels = "1=DF0|2=DF0 and DF1|3=DF0 to DF2|4=DF0 to DF3", Default = "1", Tab = MachineOptionTab.Media,
        Description = "How many floppy drives the machine has. In an .ini script: machine.start amiga500 --args \"--floppy-drives=2\".")]
    [MachineOption(Name = "a590", Values = "off|on|7.0|6.6|6.0", ValueLabels = "off=Not fitted|on=Fitted|7.0=Fitted, ROM 7.0|6.6=Fitted, ROM 6.6|6.0=Fitted, ROM 6.0", Default = "off", Tab = MachineOptionTab.Cards,
        Description = "A590 SCSI hard disk unit. In an .ini script: machine.start amiga500 --args \"--a590=on\".")]
    [MachineOption(Name = "a590ram", Values = "0|512|1024|2048", ValueLabels = "0=None|512=512 KB|1024=1 MB|2048=2 MB", Default = "0", Tab = MachineOptionTab.Cards,
        Description = "Fast memory in the A590.")]
    [MachineOption(Name = "ide", Values = "off|on", ValueLabels = "off=Not fitted|on=Fitted", Default = "off", Tab = MachineOptionTab.Cards,
        Description = "IDE hard disk port, for Kickstart 3.1.4. In an .ini script: machine.start amiga500 --args \"--ide=on\".")]
    [MachineOption(Name = "keyboard", Values = "us|gb|no|dk|se",
        ValueLabels = "us=American|gb=British|no=Norwegian|dk=Danish|se=Swedish and Finnish", Default = "us",
        Description = "Which keyboard the on-screen keyboard shows. In an .ini script: machine.start amiga500 --args \"--keyboard=no\".")]
    [MachineHelp("Amiga")]
    public sealed class Amiga500Machine : AmigaMachineBase
    {
        /// <summary>
        /// Slow memory of a new machine in kilobytes. With the 512 KB of chip memory it makes the 2 MB
        /// that AmigaOS 3.1.4 asks for.
        /// </summary>
        public const int DefaultSlowRamKilobytes = 1536;

        /// <summary>
        /// Creates the machine with the Kickstart file from the ROM folder.
        /// </summary>
        public Amiga500Machine()
            : this(DefaultSlowRamKilobytes)
        {
        }

        /// <summary>
        /// Creates the machine.
        /// </summary>
        /// <param name="slowRamKilobytes">
        /// Memory at <c>$C00000</c>: 0, 512, 1024 or 1536.
        /// </param>
        /// <param name="kickstart">
        /// A Kickstart image, or null for the file from the ROM folder.
        /// </param>
        public Amiga500Machine(int slowRamKilobytes, byte[]? kickstart = null)
            : base(AmigaModel.A500, slowRamKilobytes, kickstart)
        {
        }
    }
}
