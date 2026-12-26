//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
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

        /// <summary>Pending next VMLI, latched at the end of a tick.</summary>
        public byte next_vmli;

        /// <summary>
        /// 40-character line buffer, each entry 8+4 bits (character code + colour).
        /// Sized 64 because VMLI is a 6-bit counter.
        /// </summary>
        public ushort[] line = new ushort[64];

        /// <summary>Clear the buffer and indices.</summary>
        public void Reset()
        {
            vmli = 0;
            next_vmli = 0;
            for (int i = 0; i < 64; i++)
            {
                line[i] = 0;
            }
        }
    }
}
