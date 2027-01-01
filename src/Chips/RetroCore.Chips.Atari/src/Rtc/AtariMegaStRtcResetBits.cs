//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;

namespace RetroCore.Chips.Atari.Rtc
{
    /// <summary>
    /// The bits of the reset register, address F (Ricoh data sheet, page 7).
    /// </summary>
    [Flags]
    public enum AtariMegaStRtcResetBits : byte
    {
        /// <summary>
        /// Resets the alarm registers.
        /// </summary>
        [Description("Reset all alarm registers")]
        AlarmReset = 1 << 0,

        /// <summary>
        /// Resets the dividers below one second.
        /// </summary>
        [Description("Reset the divider stages below one second")]
        TimerReset = 1 << 1,

        /// <summary>
        /// Takes the 16 Hz signal off the alarm output.
        /// </summary>
        [Description("16 Hz on the alarm output: 0 = on")]
        SixteenHzOff = 1 << 2,

        /// <summary>
        /// Takes the 1 Hz signal off the alarm output.
        /// </summary>
        [Description("1 Hz on the alarm output: 0 = on")]
        OneHzOff = 1 << 3,
    }
}
