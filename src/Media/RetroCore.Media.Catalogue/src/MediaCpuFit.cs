//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// Whether a release made for one CPU runs on a machine with another, as far as the CPU
    /// families in the shared metadata can say.
    /// </summary>
    public enum MediaCpuFit
    {
        /// <summary>
        /// One of the two CPUs is not known, or the two are in no listed family; nothing is claimed.
        /// </summary>
        Unknown,

        /// <summary>
        /// Same family, and the machine's CPU is the release's or a later one.
        /// </summary>
        Runs,

        /// <summary>
        /// The release needs a later CPU of the family than the machine has (a 68020 title on a 68000 Mac).
        /// </summary>
        NeedsLaterCpu,

        /// <summary>
        /// The two CPUs are in different listed families (a PowerPC title on a 68k Mac).
        /// </summary>
        OtherFamily,
    }
}
