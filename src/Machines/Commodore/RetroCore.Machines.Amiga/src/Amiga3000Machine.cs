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
    /// Commodore Amiga 3000, PAL, enhanced chip set, 68030 and 68882 at 25 MHz, 2 MB of chip memory, up to 16 MB of fast memory
    /// on the board, a battery clock and a SCSI port for disks, tapes and CDs.
    /// </summary>
    [Machine(
        Id = "amiga3000",
        DisplayName = "Amiga 3000",
        FolderName = "Amiga",
        WindowTitle = "Amiga 3000 Emulator",
        Description = "Commodore Amiga 3000 (PAL): MC68030 and MC68882 at 25 MHz, enhanced chip set, 2 MB chip memory, 16 MB fast memory, SCSI.",
        Vendor = "Commodore",
        Family = "MC68K",
        CpuClockHz = FatGaryClock.ProcessorHz,
        ScreenWidth = DeniseBase.PictureWidth,
        ScreenHeight = DeniseBase.PictureHeight,
        XFactor = 1,
        YFactor = 1,
        Tags = new[] { "commodore", "amiga", "amiga-3000", "mc68030", "home-computer", "1990" })]
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "Kickstart ROM files, 512 KB (kick-a3000.rom)")]
    [MediaDirectory(MachineMediaType.Disks, "Disks", "Floppy disk images, 880 KB (.adf)")]
    [MediaDirectory(MachineMediaType.HardDisks, "HardDisks", "Hard disk images for the SCSI port (.hdf, .img, .hda, .hdd, .dsk)")]
    [MediaDirectory(MachineMediaType.OpticalDisks, "CD", "CD images for a CD drive on the SCSI port (.iso)")]
    [MediaDirectory(MachineMediaType.Tapes, "Tapes", "Tapes for a tape drive on the SCSI port: .tap, or the index.tape of a folder with the files of a tape")]
    // The folder is shared with the other Amigas.
    [MachineRom("kickstart", Required = true,
        Description = "Kickstart for the Amiga 3000, 512 KB (2.0 and later), at $F80000-$FFFFFF.",
        Files = new[] { "kick-a3000.rom" },
        Sizes = new[] { 0x80000 })]
    // Checksums measured on the files, 31 December 2026. The first one present is used when there is no kick-a3000.rom.
    [MachineRomVariant("kickstart", "3.1", Label = "Kickstart 3.1 (40.68)",
        Sha1 = "f8e210d72b4c4853e0c9b85d223ba20e3d1b36ee",
        Description = "Kickstart 3.1 for the A3000. 512 KB.")]
    [MachineRomVariant("kickstart", "2.04", Label = "Kickstart 2.04 (37.175)",
        Sha1 = "d82ebb59afc53540ddf2d7187ecf239b7ea91590",
        Description = "Kickstart 2.04 for the A3000. 512 KB.")]
    [MachineRomVariant("kickstart", "3.1-40.55", Label = "Kickstart 3.1 (40.55)",
        Sha1 = "a268617888b2c8ffb10db85ea9b92d1129a0cd24",
        Description = "An earlier Kickstart 3.1 for the A3000. 512 KB.")]
    [MachineRomVariant("kickstart", "3.1.4", Label = "Kickstart 3.1.4 (46.143)",
        Sha1 = "1a34b25a25e260e38e879172850143c80b461a64",
        Description = "Hyperion's Kickstart 3.1.4 for the A3000. 512 KB.")]
    [MachineOption(Name = "rom", RomVariants = "kickstart", Default = RomVariantCatalogue.DefaultChoice,
        Description = "Which Kickstart the machine uses: the usual file, or another version found in the ROMs folder. In an .ini script: machine.start amiga3000 --args \"--rom=2.04\".")]
    [MachineOption(Name = "fastram", Values = "0|1024|2048|4096|8192|16384", ValueLabels = "0=None|1024=1 MB|2048=2 MB|4096=4 MB|8192=8 MB|16384=16 MB", Default = "16384",
        Description = "Fast memory on the board, which the chips cannot reach. In an .ini script: machine.start amiga3000 --args \"--fastram=4096\".")]
    [MachineOption(Name = FloppyDrivesOption, Values = "1|2|3|4", ValueLabels = "1=DF0|2=DF0 and DF1|3=DF0 to DF2|4=DF0 to DF3", Default = "1", Tab = MachineOptionTab.Media,
        Description = "How many floppy drives the machine has. In an .ini script: machine.start amiga3000 --args \"--floppy-drives=2\".")]
    [MachineOption(Name = "a2065", Values = "off|on", ValueLabels = "off=Not fitted|on=Fitted", Default = "off", Tab = MachineOptionTab.Cards,
        Description = "Commodore's A2065 Ethernet card. Choose what it is connected to with net. In an .ini script: machine.start amiga3000 --args \"--a2065=on --net=nat\".")]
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
        Description = "Which keyboard the on-screen keyboard shows. In an .ini script: machine.start amiga3000 --args \"--keyboard=no\".")]
    public sealed class Amiga3000Machine : AmigaMachineBase
    {
        /// <summary>
        /// Creates the machine with the Kickstart file from the ROM folder.
        /// </summary>
        public Amiga3000Machine()
            : this(null)
        {
        }

        /// <summary>
        /// Creates the machine.
        /// </summary>
        /// <param name="kickstart">
        /// A Kickstart image, or null for the file from the ROM folder.
        /// </param>
        public Amiga3000Machine(byte[]? kickstart)
            : base(AmigaModel.A3000, 0, kickstart)
        {
        }
    }
}
