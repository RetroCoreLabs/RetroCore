//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// Contract for a chip that selects which physical 64 KB RAM bank a plain
    /// (non-relocated, non-ROM) CPU address lands on — a bank OFFSET added to the
    /// address before the base-RAM access, honouring any "common RAM" window that
    /// must always resolve to bank 0. Implemented by the C128 MOS 8722 MMU, whose
    /// configuration register (<c>$D500/$FF00</c>) bits 6-7 pick the active RAM bank
    /// and whose RAM-configuration register (<c>$D506</c>) declares the common-RAM
    /// bottom/top windows.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is distinct from <see cref="IBankController"/> (which SELECTS one of
    /// several pre-declared ROM/RAM views of a region) and from
    /// <see cref="IPageTranslator"/> (which REWRITES a fixed page window's physical
    /// address). RAM banking simply moves the whole 64 KB address space into a
    /// different physical 64 KB block of a &gt;64 KB base-RAM array, except for the
    /// common-RAM sub-windows which stay in block 0 so the banks share low/high
    /// memory (vectors, stack, KERNAL work area).
    /// </para>
    /// <para>
    /// The paged mapper consults this hook when resolving a base-RAM access that no
    /// page-relocation region already claimed (page 0 / page 1 carry their own bank
    /// via the block pointers). Reference for the exact semantics: VICE
    /// <c>c128mmu.c</c> <c>mmu_set_ram_bank</c> (<c>ram_bank = mem_ram + (bank&lt;&lt;16)</c>)
    /// and <c>c128mem.c</c> <c>READ_TOP_SHARED</c> / <c>READ_BOTTOM_SHARED</c>
    /// (common-RAM windows). Cited behaviourally, never copied.
    /// </para>
    /// </remarks>
    public interface IRamBankController
    {
        /// <summary>
        /// Map a plain CPU address to the physical base-RAM address for the currently
        /// selected RAM bank. Returns <paramref name="cpuAddress"/> unchanged when the
        /// active bank is 0 or the address falls inside a common-RAM window; otherwise
        /// returns the address with the active bank's <c>bank&lt;&lt;16</c> offset added.
        /// </summary>
        /// <param name="cpuAddress">The 16-bit CPU address being accessed (0x0000-0xFFFF).</param>
        /// <returns>The physical index into the base-RAM array.</returns>
        uint MapRamAddress(uint cpuAddress);
    }
}
