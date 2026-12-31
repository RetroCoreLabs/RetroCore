//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   SPARCstation 1 Programmer's Model, counter-timer section; the present text of Sun4cCounterTimer.cs cites it line by line
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// Bits of a counter or limit register.
    /// </summary>
    [Flags]
    public enum Sun4cCounterTimerBits : uint
    {
        /// <summary>
        /// Count or limit in microseconds.
        /// </summary>
        [Description("Count or limit in microseconds")]
        Microseconds = 0x7FFFFC00u,

        /// <summary>
        /// The counter reached its limit.
        /// </summary>
        [Description("The counter reached its limit")]
        LimitReached = 1u << 31,
    }
}
