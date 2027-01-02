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
    /// Bits of the current bus status register.
    /// </summary>
    [Flags]
    public enum Ncr5380BusStatusBits : byte
    {
        /// <summary>
        /// Parity line.
        /// </summary>
        [Description("Parity line")]
        Parity = 1 << 0,

        /// <summary>
        /// Select line.
        /// </summary>
        [Description("Select line")]
        Select = 1 << 1,

        /// <summary>
        /// Input/output line.
        /// </summary>
        [Description("Input/output line")]
        InputOutput = 1 << 2,

        /// <summary>
        /// Control/data line.
        /// </summary>
        [Description("Control/data line")]
        ControlData = 1 << 3,

        /// <summary>
        /// Message line.
        /// </summary>
        [Description("Message line")]
        Message = 1 << 4,

        /// <summary>
        /// Request line.
        /// </summary>
        [Description("Request line")]
        Request = 1 << 5,

        /// <summary>
        /// Busy line.
        /// </summary>
        [Description("Busy line")]
        Busy = 1 << 6,

        /// <summary>
        /// Reset line.
        /// </summary>
        [Description("Reset line")]
        Reset = 1 << 7,
    }
}
