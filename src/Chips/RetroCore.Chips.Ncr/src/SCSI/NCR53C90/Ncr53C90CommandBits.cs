//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 53C90A, 53C90B Advanced SCSI Controller data manual (1991), table 6, figures 5 to 9 and the command table
//

using System.ComponentModel;

namespace RetroCore.Chips.Ncr.SCSI.NCR53C90
{
    /// <summary>
    /// Bits of the command register.
    /// </summary>
    [Flags]
    public enum Ncr53C90CommandBits : byte
    {
        /// <summary>
        /// Number of the command.
        /// </summary>
        [Description("Number of the command")]
        Code = 0x7F,

        /// <summary>
        /// Data goes by DMA.
        /// </summary>
        [Description("Data goes by DMA")]
        Dma = 1 << 7,
    }
}
