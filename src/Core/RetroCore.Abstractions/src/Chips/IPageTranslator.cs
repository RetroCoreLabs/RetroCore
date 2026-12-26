//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// Contract for a chip that relocates fixed CPU page windows to arbitrary
    /// physical RAM pages — an address TRANSLATION applied before the RAM access,
    /// not a bank index. Implemented by the C128 MOS 8722 MMU, which relocates
    /// CPU page 0 (zero page) and page 1 (the stack) via its page/block pointers
    /// at <c>$D507-$D50A</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is distinct from <see cref="IBankController"/>: banking SELECTS one of
    /// several pre-declared views of a region, whereas page relocation REWRITES
    /// the physical address a fixed window lands on. The 8722 makes
    /// <c>$0000-$00FF</c> read/write some other 256-byte RAM page (and, on real
    /// hardware, SWAPS the two pages so the displaced physical page 0 remains
    /// reachable at the relocation target). The paged mapper consults this hook on
    /// every access inside a relocatable region and, when the controller returns a
    /// hit, redirects the access to the translated physical RAM address.
    /// </para>
    /// <para>
    /// Reference for the exact semantics: VICE <c>c128mmu.c</c>
    /// <c>mmu_update_page01_pointers()</c> (page = pointer&lt;&lt;8, bank =
    /// block&lt;&lt;16) and <c>c128mem.c</c> <c>z80_mem_mmu_wrap_read_zero()</c>
    /// (the page-0/relocation-target swap). Cited in the C128 machine + paged
    /// mapper, never copied.
    /// </para>
    /// </remarks>
    public interface IPageTranslator
    {
        /// <summary>
        /// Translate a CPU access inside a relocatable region to a physical RAM
        /// address. Returns <c>true</c> when the controller wants the access
        /// redirected (writing the physical target into
        /// <paramref name="physicalAddress"/>); <c>false</c> to leave the access
        /// at its original address (no relocation in effect for this byte).
        /// </summary>
        /// <param name="regionName">Stable region identifier (e.g. <c>"PAGE0"</c>, <c>"PAGE1"</c>).</param>
        /// <param name="cpuAddress">The CPU address being accessed.</param>
        /// <param name="physicalAddress">Receives the translated physical RAM address when the method returns <c>true</c>.</param>
        /// <returns><c>true</c> when the access should be redirected; otherwise <c>false</c>.</returns>
        bool TryTranslatePage(string regionName, uint cpuAddress, out uint physicalAddress);
    }
}
