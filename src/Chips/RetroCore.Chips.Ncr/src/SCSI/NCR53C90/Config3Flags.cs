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
    /// Bits of configuration register 3 (address 0C; 53C94 only).
    /// </summary>
    /// <remarks>
    /// 53C94 data sheet pages 26 and 27.
    /// </remarks>
    [Flags]
    public enum Config3Flags : byte
    {
        /// <summary>
        /// The DMA request waits until eight bytes can move.
        /// </summary>
        BurstSize8 = 0x01,

        /// <summary>
        /// Other strobe timing for a DMA controller in demand mode.
        /// </summary>
        ModifyDMAMode = 0x02,

        /// <summary>
        /// No DMA request for a single last byte of a 16-bit transfer.
        /// </summary>
        LastByteTransferMode = 0x04,
    }
}
