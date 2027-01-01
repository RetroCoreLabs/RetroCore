//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines;
using RetroCore.Chips.Commodore.Denise;
using RetroCore.Machines.Amiga.Board;
using RetroCore.Machines.Base.Network;

namespace RetroCore.Machines.Amiga
{
    /// <summary>
    /// Commodore Amiga 4000/030, PAL, advanced chip set, 2 MB of chip memory, up to 16 MB of fast memory on the
    /// board, a battery clock and an IDE port for a hard disk.
    /// </summary>
    [Machine(
        Id = "amiga4000",
        DisplayName = "Amiga 4000/030",
        FolderName = "Amiga",
        WindowTitle = "Amiga 4000/030 Emulator",
        Description = "Commodore Amiga 4000/030 (PAL): MC68EC030 at 25 MHz, advanced chip set, 2 MB chip memory, 16 MB fast memory, IDE.",
        Vendor = "Commodore",
        Family = "MC68K",
        CpuClockHz = FatGaryClock.ProcessorHz,
        ScreenWidth = DeniseBase.PictureWidth,
        ScreenHeight = DeniseBase.PictureHeight,
        XFactor = 1,
        YFactor = 1,
        Tags = new[] { "commodore", "amiga", "amiga-4000", "mc68030", "home-computer", "1992" })]
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "Kickstart ROM files, 512 KB (kick-a4000.rom)")]
    [MediaDirectory(MachineMediaType.Disks, "Disks", "Floppy disk images, 880 KB (.adf)")]
    [MediaDirectory(MachineMediaType.HardDisks, "HardDisks", "Hard disk images for the IDE port (.hdf, .img, .vhd, .hda, .hdd, .dsk)")]
    [MediaDirectory(MachineMediaType.OpticalDisks, "CD", "CD images for the IDE CD drive (.iso, .cue)")]
    // The folder is shared with the other Amigas.
    [MachineRom("kickstart", Required = true,
        Description = "Kickstart for the Amiga 4000, 512 KB (3.0 and later), at $F80000-$FFFFFF.",
        Files = new[] { "kick-a4000.rom" },
        Sizes = new[] { 0x80000 })]
    // Checksums measured on the files, 31 December 2026. The first one present is used when there is no kick-a4000.rom.
    [MachineRomVariant("kickstart", "3.1", Label = "Kickstart 3.1 (40.68)",
        Sha1 = "5fe04842d04a489720f0f4bb0e46948199406f49",
        Description = "Kickstart 3.1 for the A4000. 512 KB.")]
    [MachineRomVariant("kickstart", "3.1-40.70", Label = "Kickstart 3.1 (40.70)",
        Sha1 = "81c631dd096bbb31d2af90299c76b774db74076c",
        Description = "A later Kickstart 3.1 for the A4000. 512 KB.")]
    [MachineRomVariant("kickstart", "3.0", Label = "Kickstart 3.0 (39.106)",
        Sha1 = "f0b4e9e29e12218c2d5bd7020e4e785297d91fd7",
        Description = "The ROM the A4000 was first sold with. 512 KB.")]
    [MachineRomVariant("kickstart", "3.1.4", Label = "Kickstart 3.1.4 (46.143)",
        Sha1 = "bad0ae388442db02eaeb6a5363ef43eb4e308ae6",
        Description = "Hyperion's Kickstart 3.1.4 for the A4000. 512 KB.")]
    [MachineOption(Name = "rom", RomVariants = "kickstart", Default = RomVariantCatalogue.DefaultChoice,
        Description = "Which Kickstart the machine uses: the usual file, or another version found in the ROMs folder. In an .ini script: machine.start amiga4000 --args \"--rom=3.0\".")]
    [MachineOption(Name = "cpu", Values = "68ec030|68030|68040|68060",
        ValueLabels = "68ec030=68EC030, no MMU (as sold)|68030=68030 with MMU|68040=68040 (Amiga 4000/040)|68060=68060", Default = "68ec030",
        Description = "The processor, at 25 MHz; the 68060 at 50 MHz. The Amiga 4000/030 was sold with a 68EC030, which has no MMU; the Amiga 4000/040 with a 68040. The 68040 and the 68060 have the MMU and the floating point unit inside. In an .ini script: machine.start amiga4000 --args \"--cpu=68040\".")]
    [MachineOption(Name = "fpu", Values = "none|68882", ValueLabels = "none=None (as sold)|68882=68882", Default = "none",
        Description = "The floating point chip in the socket beside a 68EC030 or 68030. Unix needs it. A 68040 or 68060 has its own. In an .ini script: machine.start amiga4000 --args \"--cpu=68030 --fpu=68882\".")]
    [MachineOption(Name = "fastram", Values = "0|1024|2048|4096|8192|16384", ValueLabels = "0=None|1024=1 MB|2048=2 MB|4096=4 MB|8192=8 MB|16384=16 MB", Default = "16384",
        Description = "Fast memory on the board, which the chips cannot reach. In an .ini script: machine.start amiga4000 --args \"--fastram=4096\".")]
    [MachineOption(Name = FloppyDrivesOption, Values = "1|2|3|4", ValueLabels = "1=DF0|2=DF0 and DF1|3=DF0 to DF2|4=DF0 to DF3", Default = "1", Tab = MachineOptionTab.Media,
        Description = "How many floppy drives the machine has. In an .ini script: machine.start amiga4000 --args \"--floppy-drives=2\".")]
    [MachineOption(Name = "cdrom", Values = "off|on", ValueLabels = "off=Not fitted|on=Fitted", Default = "off", Tab = MachineOptionTab.Media,
        Description = "A CD drive as slave on the IDE cable, in the place of the second hard disk. Kickstart does not start from it. In an .ini script: machine.start amiga4000 --args \"--cdrom=on\".")]
    [MachineOption(Name = "a2065", Values = "off|on", ValueLabels = "off=Not fitted|on=Fitted", Default = "off", Tab = MachineOptionTab.Cards,
        Description = "Commodore's A2065 Ethernet card. Choose what it is connected to with net. In an .ini script: machine.start amiga4000 --args \"--a2065=on --net=nat\".")]
    [MachineOption(Name = HostNetworkOptions.Net, Default = HostNetworkOptions.None, Tab = MachineOptionTab.Ports, RequiresReset = false,
        Values = HostNetworkOptions.NetValues, ValueLabels = HostNetworkOptions.NetValueLabels,
        ValueDescriptions = HostNetworkOptions.NetValueDescriptions, ValueParameters = HostNetworkOptions.NetValueParameters,
        Description = "What the cable of the A2065 network card is connected to." + HostNetworkOptions.PcapHelp)]
    [MachineOption(Name = HostNetworkOptions.NetDevice, Default = "", Tab = MachineOptionTab.Ports, RequiresReset = false,
        DynamicValues = "ethernet-adapters",
        Description = "With net=pcap: the network card of this computer to use. Empty takes the first one.")]
    [MachineOption(Name = HostNetworkOptions.NetForward, Default = "", Tab = MachineOptionTab.Ports, RequiresReset = false,
        Repeatable = true, Kind = MachineOptionKind.PortForwards, ValueCheck = typeof(PortForwardRuleCheck),
        Description = HostNetworkOptions.NetForwardHelp)]
    [MachineOption(Name = "keyboard", Values = "us|gb|no|dk|se",
        ValueLabels = "us=American|gb=British|no=Norwegian|dk=Danish|se=Swedish and Finnish", Default = "us",
        Description = "Which keyboard the on-screen keyboard shows. In an .ini script: machine.start amiga4000 --args \"--keyboard=no\".")]
    public sealed class Amiga4000Machine : AmigaMachineBase
    {
        /// <summary>
        /// Creates the machine with the Kickstart file from the ROM folder.
        /// </summary>
        public Amiga4000Machine()
            : this(null)
        {
        }

        /// <summary>
        /// Creates the machine.
        /// </summary>
        /// <param name="kickstart">
        /// A Kickstart image, or null for the file from the ROM folder.
        /// </param>
        public Amiga4000Machine(byte[]? kickstart)
            : base(AmigaModel.A4000, 0, kickstart)
        {
        }
    }
}
