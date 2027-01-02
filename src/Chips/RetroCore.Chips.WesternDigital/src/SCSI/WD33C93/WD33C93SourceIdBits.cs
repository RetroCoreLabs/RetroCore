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
    /// The source ID register.
    /// </summary>
    [Flags]
    public enum WD33C93SourceIdBits : byte
    {
        /// <summary>
        /// SI2-SI0.
        /// </summary>
        [Description("SI2-SI0: the SCSI address of the device that selected this chip")]
        Id = 7 << 0,

        /// <summary>
        /// SIV.
        /// </summary>
        [Description("SIV: the device told its address")]
        IdValid = 1 << 3,

        /// <summary>
        /// DSP.
        /// </summary>
        [Description("DSP: answer to selection even with a parity error")]
        DisableSelectParity = 1 << 5,

        /// <summary>
        /// ES: answer when selected.
        /// </summary>
        [Description("ES: answer when selected")]
        EnableSelection = 1 << 6,

        /// <summary>
        /// ER: answer when reselected.
        /// </summary>
        [Description("ER: answer when reselected")]
        EnableReselection = 1 << 7,
    }
}
