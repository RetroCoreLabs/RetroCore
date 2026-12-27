//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.MOS.Video.VICII;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// What a C64 read gives where nothing answers (an empty expansion port address): the byte
    /// the VIC-II read in the first half of the cycle stays on the data bus
    /// (C64IoBlock.ReadOpenBus). One place for the tests that expect it.
    /// </summary>
    internal static class C64OpenBus
    {
        /// <summary>Gives the byte now on the open data bus of a machine.</summary>
        /// <param name="c64">The machine.</param>
        /// <returns>The byte the VIC-II read last.</returns>
        public static byte Byte(C64Machine c64)
        {
            return ((Vic2Base)((IGraphicsMachine)c64).Display).FirstHalfByte();
        }
    }
}
