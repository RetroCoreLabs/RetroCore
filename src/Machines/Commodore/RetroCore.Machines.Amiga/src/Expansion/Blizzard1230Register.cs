//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.Amiga.Expansion
{
    /// <summary>
    /// The two write registers of the Blizzard 1230 IV, as offsets from $80F00000.
    /// </summary>
    /// <remarks>
    /// They act only on one value, written with the function code of a supervisor program, and keep nothing.
    /// </remarks>
    public enum Blizzard1230Register
    {
        /// <summary>
        /// $CAFE written here switches the card off.
        /// </summary>
        [Description("$CAFE written here switches the card off")]
        [ChipRegisterWidth(2)]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        CardOff = 0x00000,

        /// <summary>
        /// $42 written here puts the copy of Kickstart in the memory of the card in its place.
        /// </summary>
        [Description("$42 written here puts the copy of Kickstart in the memory of the card in its place")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        KickstartInMemory = 0xFFF00,
    }
}
