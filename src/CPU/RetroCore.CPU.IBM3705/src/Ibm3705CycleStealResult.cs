//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.IBM3705
{
    /// <summary>How a cycle-steal access of an adapter ended (GC30-3004-6 pages 5-10 and 5-11).</summary>
    public enum Ibm3705CycleStealResult : byte
    {
        /// <summary>Done.</summary>
        Ok = 0,

        /// <summary>The address is not installed.</summary>
        AddressException,

        /// <summary>The keys do not match; told to the adapter as an addressing error.</summary>
        ProtectionException,
    }
}
