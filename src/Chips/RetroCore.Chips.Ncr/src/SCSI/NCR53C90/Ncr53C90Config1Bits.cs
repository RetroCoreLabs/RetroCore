//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 53C90A, 53C90B Advanced SCSI Controller data manual (1991), table 6, figures 5 to 9 and the command table
//

using System.ComponentModel;

namespace RetroCore.Chips.Ncr.SCSI.NCR53C90
{
    /// <summary>
    /// Bits of configuration register 1.
    /// </summary>
    [Flags]
    public enum Ncr53C90Config1Bits : byte
    {
        /// <summary>
        /// SCSI number of this chip.
        /// </summary>
        [Description("SCSI number of this chip")]
        BusId = 0x07,

        /// <summary>
        /// Test mode of the manufacturer.
        /// </summary>
        [Description("Test mode of the manufacturer")]
        ChipTest = 1 << 3,

        /// <summary>
        /// Parity of received bytes is checked.
        /// </summary>
        [Description("Parity of received bytes is checked")]
        CheckParity = 1 << 4,

        /// <summary>
        /// Sends bad parity on purpose.
        /// </summary>
        [Description("Sends bad parity on purpose")]
        ParityTest = 1 << 5,

        /// <summary>
        /// A bus reset gives no interrupt.
        /// </summary>
        [Description("A bus reset gives no interrupt")]
        QuietReset = 1 << 6,

        /// <summary>
        /// Data is held longer, for long cables.
        /// </summary>
        [Description("Data is held longer, for long cables")]
        SlowCable = 1 << 7,
    }
}
