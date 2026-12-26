//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// The widths of a CPU access, as a set. Each value equals the width in bytes.
    /// </summary>
    /// <remarks>
    /// Used by <see cref="ChipRegisterAccessWidthAttribute"/> to say which widths a register
    /// takes. Bit names count bits, not "words", because a word is 16 bits on some CPUs and 32
    /// on others.
    /// </remarks>
    [Flags]
    public enum AccessWidths
    {
        /// <summary>
        /// No width.
        /// </summary>
        None = 0,

        /// <summary>
        /// A 1-byte access.
        /// </summary>
        Bits8 = 1,

        /// <summary>
        /// A 2-byte access.
        /// </summary>
        Bits16 = 2,

        /// <summary>
        /// A 4-byte access.
        /// </summary>
        Bits32 = 4,
    }
}
