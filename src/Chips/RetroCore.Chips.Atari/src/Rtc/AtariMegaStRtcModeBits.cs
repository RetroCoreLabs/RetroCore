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
    /// Mode register of the Mega ST clock. New; the register map itself is good.
    /// </summary>
    [Flags]
    public enum AtariMegaStRtcModeBits : byte
    {
        /// <summary>
        /// 1 = the alarm and set-up registers, 0 = the clock.
        /// </summary>
        [Description("1 = the alarm and set-up registers, 0 = the clock")]
        Bank = 1 << 0,

        /// <summary>
        /// 1 = the alarm goes to the alarm pin.
        /// </summary>
        [Description("1 = the alarm goes to the alarm pin")]
        AlarmEnable = 1 << 2,

        /// <summary>
        /// 1 = the clock runs.
        /// </summary>
        [Description("1 = the clock runs")]
        TimerEnable = 1 << 3,
    }
}
