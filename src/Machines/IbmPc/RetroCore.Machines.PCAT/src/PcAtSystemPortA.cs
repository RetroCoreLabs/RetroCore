//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.SystemBus;

namespace RetroCore.Machines.PCAT
{
    /// <summary>
    /// Port 92h of the system board: fast A20 gate and fast CPU reset.
    /// </summary>
    /// <remarks>
    /// The machine holds the values and gives what a read and a write do; this class gives them their ports and their
    /// register list.
    /// </remarks>
    [Chip(0,
        Name = "System control port A",
        Description = "Port 92h: fast A20 gate and fast CPU reset",
        Manufacturer = "IBM")]
    [ChipRegisterMap(typeof(PcAtFastResetRegister))]
    public sealed class PcAtSystemPortA : LambdaIOHandler
    {
        /// <summary>
        /// Builds the ports.
        /// </summary>
        /// <param name="readHandler">
        /// Gives the byte for a read, and for a look of the chip tools: it changes nothing.
        /// </param>
        /// <param name="writeHandler">
        /// Takes a byte the CPU writes.
        /// </param>
        public PcAtSystemPortA(LambdaIOReadHandler readHandler, LambdaIOWriteHandler writeHandler)
            : base(0x92, 0x92, readHandler, writeHandler, "AT Port-92h System Control A (fast A20/reset)")
        {
        }
    }
}
