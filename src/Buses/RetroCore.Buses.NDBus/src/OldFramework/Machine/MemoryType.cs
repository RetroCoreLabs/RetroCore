//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.NDBus.OldFramework.Machine
{
    // This list stood in the memory base class file of the old repository (MachineMemory.cs),
    // shared by every machine there, which is why it names ROMs of other machines. The Norsk Data
    // memory classes take it as the first argument of their LoadRom method, so it lives here,
    // word for word.
    public enum MemoryType
    {
        None,
        RAM, // for the memory mapper functionaliet

        Basic,
        Basic_High, // High part - only used by C128
        Character,
        IO,
        Kernal,

        Cartridge_LO, //c64 $8000-9FFF
        Cartridge_HI, //c64 $E000-FFFF

        BBC_ROM0,
        BBC_ROM1,
        BBC_ROM2,
        BBC_ROM3,
        BBC_ROM4,
        BBC_ROM5,
        BBC_ROM6,
        BBC_ROM7,
        BBC_ROM8,
        BBC_ROM9,
        BBC_ROM10,
        BBC_ROM11,
        BBC_ROM12,
        BBC_ROM13,
        BBC_ROM14,
        BBC_ROM15,

        // Z80 ROM's
        CpmKernel,
        CpmMonitor
    }
}
