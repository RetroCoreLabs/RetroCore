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
    /// The target LUN register while it holds an Identify message; a target status byte uses all eight bits.
    /// </summary>
    [Flags]
    public enum WD33C93TargetLunBits : byte
    {
        /// <summary>
        /// TL2-TL0.
        /// </summary>
        [Description("TL2-TL0: the logical unit")]
        LogicalUnit = 7 << 0,

        /// <summary>
        /// DOK.
        /// </summary>
        [Description("DOK: the initiator allows disconnecting")]
        DisconnectOk = 1 << 6,

        /// <summary>
        /// TLV.
        /// </summary>
        [Description("TLV: an Identify message was received")]
        LunValid = 1 << 7,
    }
}
