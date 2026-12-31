//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   C64-Wiki, page GeoRAM, as cited in GeoRam.cs; not read again for this list
//

using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Devices.CommodoreExpansion
{
    /// <summary>
    /// The two registers of a geoRAM, by their offset from DFFEh.
    /// </summary>
    public enum GeoRamRegister
    {
        /// <summary>
        /// DFFEh.
        /// </summary>
        [Description("DFFEh: which page of 256 bytes of the block shows at DE00h, 0 to 63")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Page = 0,

        /// <summary>
        /// DFFFh.
        /// </summary>
        [Description("DFFFh: which 16 KB block, 0 to 31 (512 KB), 63 (1 MB) or 127 (2 MB)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Block = 1,
    }
}
