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
    /// Bits of the sequence step register.
    /// </summary>
    [Flags]
    public enum Ncr53C90SequenceBits : byte
    {
        /// <summary>
        /// Last step of the selection that worked.
        /// </summary>
        [Description("Last step of the selection that worked")]
        Step = 0x07,
    }
}
