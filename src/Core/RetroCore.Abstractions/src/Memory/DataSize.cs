//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Memory
{
    /// <summary>
    /// Data size for Read and Write operations
    /// </summary>
    public enum DataSize
    {
        /// <summary>
        /// 8 bit data
        /// </summary>
        Byte,

        /// <summary>
        /// 16 bit data
        /// </summary>
        Word,

        /// <summary>
        /// 32 bit data
        /// </summary>
        Long,
    }
}
