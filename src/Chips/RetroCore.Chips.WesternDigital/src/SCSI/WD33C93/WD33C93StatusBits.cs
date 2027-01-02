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
    /// The SCSI status: upper half the kind of interrupt, lower half the detail.
    /// </summary>
    [Flags]
    public enum WD33C93StatusBits : byte
    {
        /// <summary>
        /// Detail of the interrupt.
        /// </summary>
        [Description("Detail of the interrupt; with bit 3 set, bits 2-0 are the bus lines MSG, C/D and I/O")]
        Detail = 15 << 0,

        /// <summary>
        /// A command ended well.
        /// </summary>
        [Description("A command ended well")]
        Completed = 1 << 4,

        /// <summary>
        /// A command paused, or was stopped by Abort.
        /// </summary>
        [Description("A command paused, or was stopped by Abort")]
        PausedOrAborted = 1 << 5,

        /// <summary>
        /// A command ended early on an error or something unexpected.
        /// </summary>
        [Description("A command ended early on an error or something unexpected")]
        Terminated = 1 << 6,

        /// <summary>
        /// Something on the SCSI bus wants attention.
        /// </summary>
        [Description("Something on the SCSI bus wants attention")]
        ServiceRequired = 1 << 7,
    }
}
