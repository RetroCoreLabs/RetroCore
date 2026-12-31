//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;

namespace RetroCore.Chips.Rictor.Spi65
{
    /// <summary>
    /// The clock divisor register, read. New; the register map itself is good.
    /// </summary>
    [Flags]
    public enum Spi65DivisorBits : byte
    {
        /// <summary>
        /// Divisor of the serial clock.
        /// </summary>
        [Description("Divisor of the serial clock")]
        Divisor = 0x0F,

        /// <summary>
        /// Levels on the interrupt inputs INT0 to INT3.
        /// </summary>
        [Description("Levels on the interrupt inputs INT0 to INT3")]
        Interrupts = 0xF0,
    }
}
