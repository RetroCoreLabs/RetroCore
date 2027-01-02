//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Western Digital, WD33C93A SCSI Bus Interface Controller data sheet, 12-12-90, section 6.2 (p.29-7 to 29-16): 6.2.1 Auxiliary Status, 6.2.3 Own ID, 6.2.4 Control, 6.2.5 to 6.2.12 command block, 6.2.13 Target LUN, 6.2.15 Synchronous Transfer, 6.2.16 Transfer Count, 6.2.17 Destination ID, 6.2.18 Source ID, 6.2.19 SCSI Status, 6.2.20 Command
//

using System.ComponentModel;

namespace RetroCore.Chips.WesternDigital.SCSI.WD33C93
{
    /// <summary>
    /// The synchronous transfer register.
    /// </summary>
    [Flags]
    public enum WD33C93SynchronousBits : byte
    {
        /// <summary>
        /// OF3-OF0.
        /// </summary>
        [Description("OF3-OF0: bytes sent ahead of the acknowledge, 0 = asynchronous")]
        Offset = 15 << 0,

        /// <summary>
        /// TP2-TP0.
        /// </summary>
        [Description("TP2-TP0: transfer period in clock cycles, 0 and 1 = 8 cycles, 2 to 7 = that many")]
        TransferPeriod = 7 << 4,
    }
}
