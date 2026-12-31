//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Buses.ATA;
using RetroCore.Chips.Commodore.Agnus;
using RetroCore.Chips.Commodore.Bus;
using RetroCore.Chips.Commodore.Denise;
using RetroCore.Chips.Commodore.Paula;
using RetroCore.Chips.MOS.CIA.MOS6526;
using RetroCore.CPU.MC68K;
using RetroCore.Machines.Amiga.Expansion;
using RetroCore.Machines.Amiga.Ide;
using RetroCore.Machines.Amiga.Scsi;
using RetroCore.Machines.Base;
using RetroCore.SystemBus;

namespace RetroCore.Machines.Amiga.Board
{
    // The chips and memories of one Amiga and where they answer. The wires between them are in
    // AmigaMachineBase.
    internal sealed class AmigaBoard
    {
        public const string RomOverlay = "Kickstart at 0";
        public const int RomBytes = 0x80000;
        private const int OverlayBytes = 0x200000;

        public readonly byte[] Rom = new byte[RomBytes];
        public readonly byte[] RomAtZero = new byte[OverlayBytes];
        public readonly MOS6526 CiaA = new MOS6526("CIA-A", DeviceType.CIA8520);
        public readonly MOS6526 CiaB = new MOS6526("CIA-B", DeviceType.CIA8520);
        public readonly Paula8364 Paula = new Paula8364();
        public readonly AgnusBase Agnus;
        public readonly DeniseBase Denise;
        public readonly AmigaRegisterBus Registers;
        public readonly AmigaCiaDecoder Cias;
        public readonly IAmigaIdePort Ide;
        public readonly AutoconfigChain Expansion = new AutoconfigChain();
        public readonly OkiBatteryClock Clock = new OkiBatteryClock();
        public readonly RicohBatteryClock? Ricoh;
        public readonly FatGaryRegisters? Gary;
        public readonly Sdmac? Scsi;
        public readonly EmptyAddresses Empty;
        public readonly SystemBus.SystemBus Bus;

        public byte[] ChipRam { get; private set; }

        public AmigaBoard(AmigaModel model)
        {
            ChipRam = new byte[model.ChipRamBytes];
            RegisterWriter toRegisters = (offset, value) => Registers!.WriteFromChip(offset, value);
            switch (model.Chips)
            {
                case AmigaChipGeneration.Original:
                    Agnus = new Agnus8371(ChipRam, toRegisters);
                    Denise = new Denise8362(Agnus.Beam);
                    break;
                case AmigaChipGeneration.Enhanced:
                    Agnus = new Agnus8372B(ChipRam, toRegisters);
                    Denise = new Denise8373(Agnus.Beam);
                    break;
                default:
                    Lisa? lisa = null;
                    Agnus = new Alice8374(ChipRam, toRegisters, (offset, data) => lisa!.WriteWide(offset, data));
                    Denise = lisa = new Lisa(Agnus.Beam);
                    break;
            }

            IAmigaRegisterTarget[] chips = { Agnus, Denise, Paula };
            bool isGayle = model.BoardChip == AmigaBoardChip.Gayle;
            bool isFatGary = model.BoardChip == AmigaBoardChip.FatGary;
            if (isFatGary)
            {
                Gary = new FatGaryRegisters(model.HasScsiPort ? FatGaryRegisters.Ramsey4 : FatGaryRegisters.Ramsey7);
                Ricoh = new RicohBatteryClock();
            }
            if (model.HasScsiPort) Scsi = new Sdmac();
            Empty = new EmptyAddresses { Gary = Gary };
            Registers = isGayle ? new AmigaRegisterBus(chips, (0xDF0000, 0xDFFFFF))
                : isFatGary ? new AmigaRegisterBus(chips, (0xDF0000, 0xDFFFFF), (0xC00000, 0xCFFFFF))
                // $DE0000-$DFFFFF always; $C00000-$D7FFFF where no slow memory lies in front of it (the
                // board logic selects the registers there; Kickstart uses that to find the memory).
                : new AmigaRegisterBus(chips, (0xDE0000, 0xDFFFFF), (0xC00000, 0xD7FFFF));
            Cias = new AmigaCiaDecoder(CiaA, CiaB, isGayle || isFatGary ? 0xBF0000u : 0xA00000u);
            Ide = isFatGary ? new A4000IdePort(new AtaBus()) : new GayleIdePort(new AtaBus(), isGayle ? GayleIdePort.AaGayle : GayleIdePort.Gayle);
            Bus = isGayle ? Amiga1200Map() : model.HasScsiPort ? Amiga3000Map() : isFatGary ? Amiga4000Map() : Amiga500Map();
            Bus.SetAddressBusMask(isFatGary ? 32 : 24);
            Scsi?.ConnectMemory(Bus);
        }

        // Other chip memory for the Amiga 1200, one block from address 0. The machine must be reset afterwards.
        public void FitChipRam(int bytes)
        {
            ChipRam = new byte[bytes];
            Agnus.FitChipMemory(ChipRam);
            Bus.RemoveFastMemory(0);
            Bus.InstallFastMemory(0, (uint)bytes - 1, ChipRam, false, "Chip RAM");
            Empty.ChipRamEnd = (uint)bytes;
        }

        // amiga-internals, machines/a4000/index.md. The machine adds the fast memory of the board.
        private SystemBus.SystemBus Amiga4000Map()
        {
            return new MachineBuilder()
                .WithCpuType(CpuArchitecture.MC68000)
                .Memory()
                    .ROM(0x000000, 0x1FFFFF, RomOverlay).LoadArrayAsOverlay(RomAtZero, enabledAtBoot: true, dropsWrites: true)
                    .Ram(0x000000, 0x1FFFFF, ChipRam, "Chip RAM")
                    .Device(Cias, "CIA-A and CIA-B")                                            // $BF0000-$BFFFFF
                    .Device(Ricoh!, "Battery clock")                                           // $DC0000-$DC7FFF, odd bytes
                    .Device(Ide, "IDE port")                                                   // $DD2000-$DDFFFF
                    .Device(Gary!, "Fat Gary and RAMSEY")                                       // $DE0000-$DE7FFF
                    .Device(Registers, "Custom chip registers")                                 // $C00000-$CFFFFF and $DF0000-$DFFFFF
                    .Device(Expansion, "Expansion slots")                                       // $E80000-$EFFFFF, and where Kickstart puts a card
                    .Device(Empty, "Nothing")                                                   // what is left from $200000 up; must be the last device
                    .ROM(0xF80000, 0xFFFFFF, "Kickstart").LoadArray(Rom)
                .Build();
        }

        // amiga-internals, machines/a3000/index.md. The machine adds the fast memory of the board.
        private SystemBus.SystemBus Amiga3000Map()
        {
            return new MachineBuilder()
                .WithCpuType(CpuArchitecture.MC68000)
                .Memory()
                    .ROM(0x000000, 0x1FFFFF, RomOverlay).LoadArrayAsOverlay(RomAtZero, enabledAtBoot: true, dropsWrites: true)
                    .Ram(0x000000, 0x1FFFFF, ChipRam, "Chip RAM")
                    .Device(Cias, "CIA-A and CIA-B")                                            // $BF0000-$BFFFFF
                    .Device(Ricoh!, "Battery clock")                                           // $DC0000-$DC7FFF, odd bytes
                    .Chip(Scsi!, "SDMAC")                                                      // $DD0000-$DD3FFF
                    .Memory()
                    .Device(Gary!, "Fat Gary and RAMSEY")                                       // $DE0000-$DE7FFF
                    .Device(Registers, "Custom chip registers")                                 // $C00000-$CFFFFF and $DF0000-$DFFFFF
                    .Device(Expansion, "Expansion slots")                                       // $E80000-$EFFFFF, and where Kickstart puts a card
                    .Device(Empty, "Nothing")                                                   // what is left from $200000 up; must be the last device
                    .ROM(0xF80000, 0xFFFFFF, "Kickstart").LoadArray(Rom)
                .Build();
        }

        private SystemBus.SystemBus Amiga500Map()
        {
            return new MachineBuilder()
                .WithCpuType(CpuArchitecture.MC68000)
                .Memory()
                    .ROM(0x000000, 0x1FFFFF, RomOverlay).LoadArrayAsOverlay(RomAtZero, enabledAtBoot: true, dropsWrites: true)
                    .Ram(0x000000, 0x07FFFF, ChipRam, "Chip RAM")
                    .Ram(0x080000, 0x1FFFFF, ChipRam, "Chip RAM, repeated")
                    .Device(Cias, "CIA-A and CIA-B")                                            // $A00000-$BFFFFF
                    .Device(Ide, "Gayle IDE port")                                             // $DA0000-$DBFFFF and $DD0000-$DEFFFF, when fitted
                    .Device(Clock, "Battery clock")                                            // $DC0000-$DCFFFF, odd bytes, when fitted
                    .Device(Registers, "Custom chip registers")                                 // $C00000-$DFFFFF
                    .Device(Expansion, "Expansion slot")                                        // $E80000-$EFFFFF, and where Kickstart puts a card
                    .Device(Empty, "Nothing")                                                   // $200000-$F7FFFF, what is left; must be the last device
                    .ROM(0xF80000, 0xFFFFFF, "Kickstart").LoadArray(Rom)
                .Build();
        }

        // amiga-internals, machines/a1200/index.md. The card slot is empty.
        private SystemBus.SystemBus Amiga1200Map()
        {
            return new MachineBuilder()
                .WithCpuType(CpuArchitecture.MC68000)
                .Memory()
                    .ROM(0x000000, 0x1FFFFF, RomOverlay).LoadArrayAsOverlay(RomAtZero, enabledAtBoot: true, dropsWrites: true)
                    .Ram(0x000000, 0x1FFFFF, ChipRam, "Chip RAM")
                    .ROM(0xA80000, 0xAFFFFF, "Kickstart, repeated").LoadArray(Rom)
                    .ROM(0xB00000, 0xB7FFFF, "Kickstart, repeated again").LoadArray(Rom)
                    .Device(Cias, "CIA-A and CIA-B")                                            // $BF0000-$BFFFFF
                    .Device(Ide, "Gayle")                                                      // $DA0000-$DBFFFF and $DD0000-$DEFFFF
                    .Device(Registers, "Custom chip registers")                                 // $DF0000-$DFFFFF
                    .ROM(0xE00000, 0xE7FFFF, "Kickstart, repeated below the slot").LoadArray(Rom)
                    .Device(Expansion, "Expansion slot")                                        // $E80000-$EFFFFF, and where Kickstart puts a card
                    .Device(Empty, "Nothing")                                                   // $200000-$F7FFFF, what is left; must be the last device
                    .ROM(0xF80000, 0xFFFFFF, "Kickstart").LoadArray(Rom)
                .Build();
        }
    }
}
