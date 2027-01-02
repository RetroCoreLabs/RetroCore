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
    /// The own ID register as Reset takes it.
    /// </summary>
    [Flags]
    public enum WD33C93OwnIdBits : byte
    {
        /// <summary>
        /// ID2-ID0.
        /// </summary>
        [Description("ID2-ID0: the chip's own SCSI address")]
        Id = 7 << 0,

        /// <summary>
        /// EAF.
        /// </summary>
        [Description("EAF: advanced features on")]
        EnableAdvancedFeatures = 1 << 3,

        /// <summary>
        /// EHP.
        /// </summary>
        [Description("EHP: check the parity of bytes from the computer")]
        EnableHostParity = 1 << 4,

        /// <summary>
        /// FS1-FS0.
        /// </summary>
        [Description("FS1-FS0: input clock divider, 0 = by 2 (8-10 MHz), 1 = by 3 (12-15 MHz), 2 = by 4 (16 MHz)")]
        FrequencySelect = 3 << 6,
    }
}
