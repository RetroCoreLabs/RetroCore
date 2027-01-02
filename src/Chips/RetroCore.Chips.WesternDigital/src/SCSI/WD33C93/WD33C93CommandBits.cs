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
    /// The command register.
    /// </summary>
    [Flags]
    public enum WD33C93CommandBits : byte
    {
        /// <summary>
        /// The command code.
        /// </summary>
        [Description("The command code")]
        Code = 127 << 0,

        /// <summary>
        /// SBT.
        /// </summary>
        [Description("SBT: move one byte only, whatever the transfer count says")]
        SingleByteTransfer = 1 << 7,
    }
}
