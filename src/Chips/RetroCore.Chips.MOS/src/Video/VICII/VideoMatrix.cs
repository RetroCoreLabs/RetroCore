//
// SPDX-License-Identifier: MIT AND Zlib
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from chips, chips/m6569.h:
//   https://github.com/floooh/chips
//   Copyright (c) 2018 Andre Weissflog, Zlib licence
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// The 40-entry video-matrix line buffer (the "VM" cache) and its 6-bit line
    /// index "VMLI". Filled by c-accesses on a Bad Line and consumed by the
    /// graphics sequencer's g-accesses across the same line.
    /// </summary>
    public sealed class VideoMatrix
    {
        /// <summary>6-bit video-matrix line-buffer index (VMLI).</summary>
        public byte vmli;

        /// <summary>
        /// 40-character line buffer, each entry 8+4 bits (character code + colour).
        /// Sized 64 because VMLI is a 6-bit counter.
        /// </summary>
        public ushort[] line = new ushort[64];

        /// <summary>Clear the buffer and indices.</summary>
        public void Reset()
        {
            vmli = 0;
            for (int i = 0; i < 64; i++)
            {
                line[i] = 0;
            }
        }
    }
}
