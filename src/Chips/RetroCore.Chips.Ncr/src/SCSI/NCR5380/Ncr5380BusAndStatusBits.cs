//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 5380 SCSI Interface Chip Design Manual, sections 6.1 to 6.9
//   NCR 53C80 data sheet for the last-byte-sent bit, which only that version of the chip has
//

using System.ComponentModel;

namespace RetroCore.Chips.Ncr.SCSI.NCR5380
{
    /// <summary>
    /// Bits of the bus and status register.
    /// </summary>
    [Flags]
    public enum Ncr5380BusAndStatusBits : byte
    {
        /// <summary>
        /// Acknowledge line.
        /// </summary>
        [Description("Acknowledge line")]
        Acknowledge = 1 << 0,

        /// <summary>
        /// Attention line.
        /// </summary>
        [Description("Attention line")]
        Attention = 1 << 1,

        /// <summary>
        /// The busy line was lost.
        /// </summary>
        [Description("The busy line was lost")]
        BusyError = 1 << 2,

        /// <summary>
        /// The bus is in the phase the target command register names.
        /// </summary>
        [Description("The bus is in the phase the target command register names")]
        PhaseMatch = 1 << 3,

        /// <summary>
        /// The chip asks for an interrupt.
        /// </summary>
        [Description("The chip asks for an interrupt")]
        InterruptRequest = 1 << 4,

        /// <summary>
        /// A byte came with wrong parity.
        /// </summary>
        [Description("A byte came with wrong parity")]
        ParityError = 1 << 5,

        /// <summary>
        /// The chip wants a DMA transfer.
        /// </summary>
        [Description("The chip wants a DMA transfer")]
        DmaRequest = 1 << 6,

        /// <summary>
        /// The DMA transfer has ended.
        /// </summary>
        [Description("The DMA transfer has ended")]
        EndOfDma = 1 << 7,
    }
}
