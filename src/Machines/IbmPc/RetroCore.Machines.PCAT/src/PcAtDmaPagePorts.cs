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
    /// The DMA page registers of the PC/AT system board, ports 81h to 8Fh.
    /// </summary>
    /// <remarks>
    /// The machine holds the values and gives what a read and a write do; this class gives them their ports and their
    /// register list.
    /// </remarks>
    [Chip(0,
        Name = "DMA page registers",
        Description = "High address bits of the DMA channels, ports 81h to 8Fh",
        Manufacturer = "IBM")]
    [ChipRegisterMap(typeof(PcAtDmaPageRegister))]
    public sealed class PcAtDmaPagePorts : LambdaIOHandler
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
        public PcAtDmaPagePorts(LambdaIOReadHandler readHandler, LambdaIOWriteHandler writeHandler)
            : base(0x81, 0x8F, readHandler, writeHandler, "DMA Page Registers")
        {
        }
    }
}
