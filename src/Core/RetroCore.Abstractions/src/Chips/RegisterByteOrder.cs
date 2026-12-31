//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// The order in which the bytes of a register wider than one byte lie in the chip's window.
    /// </summary>
    public enum RegisterByteOrder
    {
        /// <summary>
        /// The register map does not say. An error for any register wider than one byte.
        /// </summary>
        NotStated = 0,

        /// <summary>
        /// The most significant byte is at the lowest address.
        /// </summary>
        BigEndian,

        /// <summary>
        /// The least significant byte is at the lowest address.
        /// </summary>
        LittleEndian,
    }
}
