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
    /// Bits of the initiator command register.
    /// </summary>
    [Flags]
    public enum Ncr5380InitiatorCommandBits : byte
    {
        /// <summary>
        /// The output byte is put on the data lines.
        /// </summary>
        [Description("The output byte is put on the data lines")]
        AssertDataBus = 1 << 0,

        /// <summary>
        /// Attention line is driven.
        /// </summary>
        [Description("Attention line is driven")]
        AssertAtn = 1 << 1,

        /// <summary>
        /// Select line is driven.
        /// </summary>
        [Description("Select line is driven")]
        AssertSel = 1 << 2,

        /// <summary>
        /// Busy line is driven.
        /// </summary>
        [Description("Busy line is driven")]
        AssertBsy = 1 << 3,

        /// <summary>
        /// Acknowledge line is driven.
        /// </summary>
        [Description("Acknowledge line is driven")]
        AssertAck = 1 << 4,

        /// <summary>
        /// Another device won the bus (read).
        /// </summary>
        [Description("Another device won the bus (read)")]
        LostArbitration = 1 << 5,

        /// <summary>
        /// Read: the contest for the bus is on. Write: test mode, all outputs off.
        /// </summary>
        [Description("Read: the contest for the bus is on. Write: test mode, all outputs off")]
        ArbitrationOrTest = 1 << 6,

        /// <summary>
        /// Reset line is driven.
        /// </summary>
        [Description("Reset line is driven")]
        AssertRst = 1 << 7,
    }
}
