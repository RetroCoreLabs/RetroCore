//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The page table entry and the fault status register of the SPARC Reference MMU in words, for
    /// the debugger's view of the MMUs that follow it.
    /// </summary>
    /// <remarks>
    /// SPARC Architecture Manual Version 8, Appendix H: Figure H-8 with the ACC table (H.3.3) and
    /// Figure H-13 (H.5).
    /// </remarks>
    internal static class ReferenceMmuText
    {
        private const uint PteAccess = 7u << 2;
        private const uint PteReferenced = 1u << 5;
        private const uint PteModified = 1u << 6;
        private const uint PteCacheable = 1u << 7;

        // Indexed by the ACC field.
        private static readonly string[] s_access =
        {
            "user r--, supervisor r--",
            "user rw-, supervisor rw-",
            "user r-x, supervisor r-x",
            "user rwx, supervisor rwx",
            "user --x, supervisor --x",
            "user r--, supervisor rw-",
            "user ---, supervisor r-x",
            "user ---, supervisor rwx",
        };

        /// <summary>
        /// The bits of a page table entry that <see cref="Pte"/> shows for a whole run of pages:
        /// ACC and C. R and M differ from page to page.
        /// </summary>
        internal const uint RunBits = PteAccess | PteCacheable;

        /// <summary>
        /// What a page table entry allows, and which of C, R and M are set.
        /// </summary>
        /// <param name="pte">
        /// The entry.
        /// </param>
        /// <returns>
        /// The text.
        /// </returns>
        internal static string Pte(uint pte)
            => s_access[(pte & PteAccess) >> 2]
                + ((pte & PteCacheable) != 0 ? ", cacheable" : "")
                + ((pte & PteReferenced) != 0 ? ", referenced" : "")
                + ((pte & PteModified) != 0 ? ", modified" : "");

        /// <summary>
        /// A fault status register: the word and its L, AT, FT, FAV and OW fields.
        /// </summary>
        /// <param name="value">
        /// The register.
        /// </param>
        /// <returns>
        /// The text.
        /// </returns>
        internal static string FaultStatus(uint value)
            => Hex(value)
                + " L=" + ((value >> 8) & 3u)
                + " AT=" + ((value >> 5) & 7u)
                + " FT=" + ((value >> 2) & 7u)
                + ((value & 2u) != 0 ? " FAV" : "")
                + ((value & 1u) != 0 ? " OW" : "");

        /// <summary>
        /// A 32-bit word as <c>0x</c> and eight digits.
        /// </summary>
        /// <param name="value">
        /// The word.
        /// </param>
        /// <returns>
        /// The text.
        /// </returns>
        internal static string Hex(uint value) => "0x" + value.ToString("X8");
    }
}
