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
    /// Bits of configuration register 1 (address 08).
    /// </summary>
    /// <remarks>
    /// 53C90 data sheet page 34.
    /// </remarks>
    [Flags]
    public enum Config1Flags : byte
    {
        /// <summary>
        /// The chip's own bus ID.
        /// </summary>
        BusIdMask = 0x07,

        /// <summary>
        /// Chip test mode.
        /// </summary>
        ChipTestEnable = 0x08,

        /// <summary>
        /// Check the parity of received bytes.
        /// </summary>
        ParityEnable = 0x10,

        /// <summary>
        /// Send bit 7 as the parity bit.
        /// </summary>
        ParityTestMode = 0x20,

        /// <summary>
        /// A SCSI bus reset makes no interrupt.
        /// </summary>
        ResetInterruptDisable = 0x40,

        /// <summary>
        /// One more clock between data and REQ or ACK.
        /// </summary>
        SlowCableMode = 0x80,
    }
}
