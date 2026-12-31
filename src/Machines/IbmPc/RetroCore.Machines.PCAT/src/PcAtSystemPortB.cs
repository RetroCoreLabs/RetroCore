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
    /// Port 61h of the PC/AT system board.
    /// </summary>
    /// <remarks>
    /// The machine holds the values and gives what a read and a write do; this class gives them their ports and their
    /// register list.
    /// </remarks>
    [Chip(0,
        Name = "System control port B",
        Description = "Port 61h: timer 2 gate, speaker, error checks",
        Manufacturer = "IBM")]
    [ChipRegisterMap(typeof(PcAtPortBRegister))]
    public sealed class PcAtSystemPortB : LambdaIOHandler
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
        public PcAtSystemPortB(LambdaIOReadHandler readHandler, LambdaIOWriteHandler writeHandler)
            : base(0x61, 0x61, readHandler, writeHandler, "AT Port-61h System Control")
        {
        }
    }
}
