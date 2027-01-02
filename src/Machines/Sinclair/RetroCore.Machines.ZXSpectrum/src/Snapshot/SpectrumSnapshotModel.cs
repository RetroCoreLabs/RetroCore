//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.ZXSpectrum.Snapshot
{
    /// <summary>
    /// The kind of machine a saved game file was made on, as far as this package builds them.
    /// </summary>
    public enum SpectrumSnapshotModel
    {
        /// <summary>
        /// A machine with 48 KB and no paging: ZX Spectrum 48K and ZX Spectrum+.
        /// </summary>
        Spectrum48K = 0,

        /// <summary>
        /// A machine with 128 KB, the paging port <c>$7FFD</c> and the sound chip: ZX Spectrum 128.
        /// </summary>
        Spectrum128K = 1,

        /// <summary>
        /// A machine with 16 KB, at <c>$4000</c> to <c>$7FFF</c> only: ZX Spectrum 16K.
        /// </summary>
        Spectrum16K = 2,

        /// <summary>
        /// A machine with the memory, the paging port and the sound chip of the 128 and its own two ROMs:
        /// ZX Spectrum +2.
        /// </summary>
        SpectrumPlus2 = 3,

        /// <summary>
        /// A machine with the memory and the sound chip of the 128, the second paging port <c>$1FFD</c> and four ROMs,
        /// without a disk drive: ZX Spectrum +2A.
        /// </summary>
        SpectrumPlus2A = 4,

        /// <summary>
        /// The +2A with a disk drive for 3 inch disks: ZX Spectrum +3.
        /// </summary>
        SpectrumPlus3 = 5,
    }
}
