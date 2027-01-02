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
    /// Bits of the target command register.
    /// </summary>
    [Flags]
    public enum Ncr5380TargetCommandBits : byte
    {
        /// <summary>
        /// Input/output line.
        /// </summary>
        [Description("Input/output line")]
        AssertIo = 1 << 0,

        /// <summary>
        /// Control/data line.
        /// </summary>
        [Description("Control/data line")]
        AssertCd = 1 << 1,

        /// <summary>
        /// Message line.
        /// </summary>
        [Description("Message line")]
        AssertMsg = 1 << 2,

        /// <summary>
        /// Request line, only as target.
        /// </summary>
        [Description("Request line, only as target")]
        AssertReq = 1 << 3,

        /// <summary>
        /// The last DMA byte has left the chip (53C80 only, read only).
        /// </summary>
        [Description("The last DMA byte has left the chip (53C80 only, read only)")]
        LastByteSent = 1 << 7,
    }
}
