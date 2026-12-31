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
    /// The bits of the mode register, address D (Ricoh data sheet, page 7).
    /// </summary>
    [Flags]
    public enum AtariMegaStRtcModeBits : byte
    {
        /// <summary>
        /// The bank at addresses 0 to C.
        /// </summary>
        [Description("Bank: 0 = time, 1 = alarm and settings")]
        Bank1 = 1 << 0,

        /// <summary>
        /// The alarm output is on.
        /// </summary>
        [Description("Alarm output enabled")]
        AlarmEnable = 1 << 2,

        /// <summary>
        /// The clock runs.
        /// </summary>
        [Description("Timer enabled: 0 stops the seconds and everything above")]
        TimerEnable = 1 << 3,
    }
}
