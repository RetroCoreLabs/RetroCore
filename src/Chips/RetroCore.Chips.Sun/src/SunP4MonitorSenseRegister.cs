//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The monitor sense register of a P4 screen card, as an offset from the place of the register.
    /// </summary>
    public enum SunP4MonitorSenseRegister
    {
        /// <summary>
        /// Which monitor is connected.
        /// </summary>
        [Description("Which monitor is connected")]
        [ChipRegisterBits(typeof(SunP4MonitorSenseBits), Access = RegisterAccess.ReadOnly)]
        MonitorSense = 0,
    }

    /// <summary>
    /// Bits of the monitor sense register.
    /// </summary>
    [Flags]
    public enum SunP4MonitorSenseBits : byte
    {
        /// <summary>
        /// 1 = standard monitor, 1152 x 900; 0 = high resolution, 1600 x 1280.
        /// </summary>
        [Description("1 = standard monitor, 1152 x 900; 0 = high resolution, 1600 x 1280")]
        Standard = 1 << 7,
    }
}
