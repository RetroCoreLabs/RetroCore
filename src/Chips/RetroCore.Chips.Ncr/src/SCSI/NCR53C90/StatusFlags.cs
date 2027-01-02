//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 53C90 Enhanced SCSI Processor data sheet, NCR Standard Products Data Book (04/88), pages 29 to 34 and 39 to 44
//   NCR 53C90A, 53C90B Advanced SCSI Controller data manual (1991), pages 12 to 31
//   NCR 53C94, 53C95, 53C96 Advanced SCSI Controller data sheet (02/90), pages 13 to 35
//

namespace RetroCore.Chips.Ncr.SCSI.NCR53C90
{
    /// <summary>
    /// Bits of the status register (read address 04).
    /// </summary>
    /// <remarks>
    /// 53C90 data sheet page 31; bit 7 is reserved there and is the interrupt bit from the
    /// 53C90A on (53C90A manual page 13).
    /// </remarks>
    [Flags]
    public enum StatusFlags : byte
    {
        /// <summary>
        /// I/O line of the bus.
        /// </summary>
        IO = 0x01,

        /// <summary>
        /// C/D line of the bus.
        /// </summary>
        CD = 0x02,

        /// <summary>
        /// MSG line of the bus.
        /// </summary>
        MSG = 0x04,

        /// <summary>
        /// The three phase lines.
        /// </summary>
        PhaseMask = 0x07,

        /// <summary>
        /// The command block received as target belongs to a known group.
        /// </summary>
        TransferComplete = 0x08,

        /// <summary>
        /// The transfer counter reached zero.
        /// </summary>
        TransferCountZero = 0x10,

        /// <summary>
        /// A byte came with wrong parity.
        /// </summary>
        ParityError = 0x20,

        /// <summary>
        /// The FIFO or the command register was overwritten, or DMA went the wrong way.
        /// </summary>
        GrossError = 0x40,

        /// <summary>
        /// The chip drives its interrupt output. Not on the first 53C90.
        /// </summary>
        InterruptPending = 0x80,
    }
}
