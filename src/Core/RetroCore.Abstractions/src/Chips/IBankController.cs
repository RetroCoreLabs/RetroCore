//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// Contract for a chip that selects which bank is currently active inside
    /// a paged memory region. Implemented by chips such as the Dragon64 SAM
    /// (single region, 32K vs 64K mode) or the C64 CPU port (multiple
    /// regions — BASIC, KERNAL, CHARGEN — with independent bank selection).
    /// </summary>
    public interface IBankController
    {
        /// <summary>Returns the active bank ID for the supplied banking region.</summary>
        /// <remarks>
        /// <para>Examples:</para>
        /// <list type="bullet">
        ///   <item>
        ///     <description>Dragon64 SAM: <paramref name="regionName"/> ignored; returns 0 (32 KB mode) or 1 (64 KB mode).</description>
        ///   </item>
        ///   <item>
        ///     <description>C64 CPU port: <c>"BASIC"</c> returns 0 (RAM) or 1 (ROM) based on the LORAM / HIRAM latch bits.</description>
        ///   </item>
        /// </list>
        /// </remarks>
        /// <param name="regionName">Stable region identifier as registered with the bus (e.g. <c>"BASIC"</c>, <c>"KERNAL"</c>).</param>
        /// <returns>Zero-based bank index currently selected for that region.</returns>
        int GetActiveBankForRegion(string regionName);

        /// <summary>Forces a specific bank active for a region.</summary>
        /// <remarks>Used by the debugger <c>MAP BANK</c> command to override hardware state during inspection.</remarks>
        /// <param name="regionName">Stable region identifier as registered with the bus.</param>
        /// <param name="bankId">Zero-based bank index to make active.</param>
        void SetActiveBankForRegion(string regionName, int bankId);
    }
}
