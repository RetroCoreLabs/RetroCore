//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND100
{
    /// <summary>
    /// What the ND-100 CPU asks about its physical memory besides reading and writing it: is
    /// there memory at an address, and what kind is it.
    /// </summary>
    /// <remarks>
    /// The ND-100's card crate answers (the machine's memory class), because a card that carries
    /// memory of its own (Ethernet II, ND-500 interface, octobus) is asked before main memory, and
    /// the kind of memory decides things in the CPU: only local memory has error correction, and
    /// SINTRAN tells local memory from the memory shared with an ND-500 by it. The bus's own
    /// answers do not know that order. A CPU with no crate around it (a test with a plain bus)
    /// has none of this set and takes every address inside the address range as present.
    /// </remarks>
    public interface INd100PhysicalMemory
    {
        /// <summary>
        /// Reports whether a byte address has memory behind it, without reading it.
        /// </summary>
        /// <param name="address">Byte address.</param>
        /// <returns>True when a card's memory or main memory is there.</returns>
        bool IsAddressMapped(uint address);

        /// <summary>
        /// The ND-100 memory type code at an address (0x08 local RAM, 0x04 memory shared with an
        /// ND-500, 0x10 Ethernet card memory; 0 when unknown or nothing is there).
        /// </summary>
        /// <param name="address">Byte address.</param>
        /// <returns>The type code.</returns>
        ushort GetMemoryTypeCode(uint address);
    }
}
