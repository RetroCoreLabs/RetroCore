//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Apple-1 Cassette Interface manual (1977): the board and its schematic
//

using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.AppleI
{
    /// <summary>
    /// Addresses of the Apple-1 Cassette Interface that do something, as offsets from $C000.
    /// </summary>
    public enum AppleICassetteRegister
    {
        /// <summary>
        /// Any access to $C000-$C0FF flips the tape output, shown at $C000.
        /// </summary>
        [Description("Any access to $C000-$C0FF flips the tape output, shown at $C000; the byte is from the PROM")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        TapeOutput = 0x000,

        /// <summary>
        /// Any access to $C080-$C0FF also puts the tape input on address line 0 of the PROM, shown at $C081.
        /// </summary>
        [Description("Any access to $C080-$C0FF also puts the tape input on address line 0 of the PROM, shown at $C081")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        TapeInput = 0x081,
    }
}
