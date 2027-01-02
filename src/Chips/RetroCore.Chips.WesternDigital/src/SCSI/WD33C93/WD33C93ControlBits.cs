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
    /// The control register.
    /// </summary>
    [Flags]
    public enum WD33C93ControlBits : byte
    {
        /// <summary>
        /// HSP.
        /// </summary>
        [Description("HSP: stop the command on a parity error from the SCSI bus")]
        HaltOnScsiParityError = 1 << 0,

        /// <summary>
        /// HA: as a target, stop when the initiator raises ATN.
        /// </summary>
        [Description("HA: as a target, stop when the initiator raises ATN")]
        HaltOnAttention = 1 << 1,

        /// <summary>
        /// IDI.
        /// </summary>
        [Description("IDI: interrupt when the target disconnects in the middle of a command")]
        IntermediateDisconnectInterrupt = 1 << 2,

        /// <summary>
        /// EDI.
        /// </summary>
        [Description("EDI: hold the end interrupt until the target has left the bus")]
        EndingDisconnectInterrupt = 1 << 3,

        /// <summary>
        /// HHP.
        /// </summary>
        [Description("HHP: stop the command on a parity error from the computer")]
        HaltOnHostParityError = 1 << 4,

        /// <summary>
        /// DM2-DM0.
        /// </summary>
        [Description("DM2-DM0: 0 = polled, 1 = burst, 2 = WD bus, 4 = DMA one byte at a time")]
        DmaMode = 7 << 5,
    }
}
