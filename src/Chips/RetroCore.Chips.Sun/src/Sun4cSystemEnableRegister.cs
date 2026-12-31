//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The one register of <see cref="Sun4cSystemEnable"/>.
    /// </summary>
    /// <remarks>
    /// S4 Chip Set, S4-Cache System Enable Register.
    /// </remarks>
    public enum Sun4cSystemEnableRegister
    {
        /// <summary>
        /// Boot mode, device access to memory, cache and reset.
        /// </summary>
        [Description("Boot mode, device access to memory, cache and reset")]
        [ChipRegisterBits(typeof(Sun4cSystemEnableBits), Access = RegisterAccess.ReadWrite)]
        SystemEnable = 0,
    }
}
