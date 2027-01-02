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
    /// Bits of the interrupt register.
    /// </summary>
    [Flags]
    public enum Ncr53C90InterruptBits : byte
    {
        /// <summary>
        /// Another device selected this chip.
        /// </summary>
        [Description("Another device selected this chip")]
        Selected = 1 << 0,

        /// <summary>
        /// Another device selected this chip and has a message.
        /// </summary>
        [Description("Another device selected this chip and has a message")]
        SelectedWithAtn = 1 << 1,

        /// <summary>
        /// A device came back to this chip.
        /// </summary>
        [Description("A device came back to this chip")]
        Reselected = 1 << 2,

        /// <summary>
        /// The command is done.
        /// </summary>
        [Description("The command is done")]
        FunctionComplete = 1 << 3,

        /// <summary>
        /// The other device wants something else now.
        /// </summary>
        [Description("The other device wants something else now")]
        BusService = 1 << 4,

        /// <summary>
        /// The other device left the bus, or did not answer.
        /// </summary>
        [Description("The other device left the bus, or did not answer")]
        Disconnected = 1 << 5,

        /// <summary>
        /// The command is not known or not allowed now.
        /// </summary>
        [Description("The command is not known or not allowed now")]
        IllegalCommand = 1 << 6,

        /// <summary>
        /// The bus was reset.
        /// </summary>
        [Description("The bus was reset")]
        ScsiReset = 1 << 7,
    }
}
