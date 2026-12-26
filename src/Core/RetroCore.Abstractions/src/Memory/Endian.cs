//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Memory
{
    /// <summary>
    /// Byte order for multi-byte memory operations.
    /// </summary>
    public enum Endian
    {
        /// <summary>
        /// Little Endian meaning in memory the first byte is the lower 8 bit, then the next 8 bite is the high 8 bit
        /// </summary>
        LittleEndian,

        /// <summary>
        /// Big Endian meaning in memory the first byte is the lower 8 bit, then the next 8 bite is the high 8 bit
        /// </summary>
        BigEndian
    }
}
