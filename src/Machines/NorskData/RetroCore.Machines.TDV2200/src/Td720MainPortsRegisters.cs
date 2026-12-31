//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   src/docs/tdv2200-9s-hardware-facts.md, link between main board and graphics board (firmware at 96D6 and 96E9)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.TDV2200
{
    /// <summary>
    /// Offsets of the main board's link ports from I/O port 0x80.
    /// </summary>
    public enum Td720MainRegister
    {
        /// <summary>
        /// Read.
        /// </summary>
        [Description("Read: byte from the graphics board, the read empties the latch. Write: byte to the graphics board")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        LinkData = 0x00,

        /// <summary>
        /// Link status as the main board sees it.
        /// </summary>
        [Description("Link status as the main board sees it")]
        [ChipRegisterBits(typeof(Td720MainStatusBits), Access = RegisterAccess.ReadOnly)]
        LinkStatus = 0x10,
    }

    /// <summary>
    /// Link status, a read of I/O port 0x90.
    /// </summary>
    [Flags]
    public enum Td720MainStatusBits : byte
    {
        /// <summary>
        /// A byte from the graphics board is waiting.
        /// </summary>
        [Description("A byte from the graphics board is waiting")]
        ByteWaiting = 1 << 0,

        /// <summary>
        /// The graphics board can take a byte.
        /// </summary>
        [Description("The graphics board can take a byte")]
        CanSend = 1 << 1,
    }
}
