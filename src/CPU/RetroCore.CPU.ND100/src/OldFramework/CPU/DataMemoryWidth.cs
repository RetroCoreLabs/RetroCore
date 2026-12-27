//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND100.OldFramework.CPU
{
    // This list stood in the CPU base class file of the old repository (CpuBase.cs). The CPU base
    // class of this repository has no such value, so the list lives here, with its old comment,
    // for the two Norsk Data CPU classes that set it.

    /// <summary>	
    /// Memory addressing for read/Write
    /// Some CPU has 8 bit data (all 8 bits cpu), some has 16 (ND/PDP) and some has 32 (RiscV in 32 bit mode) and some has 64.
    /// </summary>
    public enum DataMemoryWidth
    {
        Bit8,
        Bit16,
        Bit32,
        Bit64,

    }
}
