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
    /// State of the chip on the SCSI bus.
    /// </summary>
    /// <remarks>
    /// The three mode groups of the command register, 53C90 data sheet page 29: a command of a
    /// group is taken only in the matching state.
    /// </remarks>
    public enum ChipMode
    {
        /// <summary>
        /// Not connected to another device.
        /// </summary>
        Disconnected = 0,

        /// <summary>
        /// Connected as target.
        /// </summary>
        Target = 1,

        /// <summary>
        /// Connected as initiator.
        /// </summary>
        Initiator = 2,
    }
}
