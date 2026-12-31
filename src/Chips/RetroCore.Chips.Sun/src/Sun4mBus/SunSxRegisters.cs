//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   No document found for the SX pixel processor. The offset is the one the boot PROM uses, as cited in SunSx.cs
//

using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun.Sun4mBus
{
    /// <summary>
    /// Registers of the SX window that work.
    /// </summary>
    public enum SunSxRegister
    {
        /// <summary>
        /// A write resets the pixel processor.
        /// </summary>
        [Description("A write resets the pixel processor")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        SoftwareReset = 0x30,
    }
}
