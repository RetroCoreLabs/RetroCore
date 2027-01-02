//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.ComponentModel;

namespace RetroCore.Chips.WesternDigital.SCSI.WD33C93
{
    /// <summary>
    /// The bits of the auxiliary status (data sheet, section 6.2.1).
    /// </summary>
    [Flags]
    public enum WD33C93AuxiliaryStatus : byte
    {
        /// <summary>
        /// Nothing to tell.
        /// </summary>
        [Description("Nothing to tell")]
        None = 0,

        /// <summary>
        /// DBR: the data register has a byte, or takes one.
        /// </summary>
        [Description("DBR: the data register has a byte, or takes one")]
        DataReady = 0x01,

        /// <summary>
        /// PE: a byte with a parity error. The buses here carry no parity, so it is never set.
        /// </summary>
        [Description("PE: a byte came with wrong parity; never set here, the buses carry no parity")]
        ParityError = 0x02,

        /// <summary>
        /// CIP: the chip is still reading the last command.
        /// </summary>
        [Description("CIP: the chip is still reading the last command")]
        CommandInProgress = 0x10,

        /// <summary>
        /// BSY: a level II command is running.
        /// </summary>
        [Description("BSY: a level II command is running")]
        Busy = 0x20,

        /// <summary>
        /// LCI: the last command came together with an interrupt and was ignored.
        /// </summary>
        [Description("LCI: the last command came together with an interrupt and was ignored")]
        LastCommandIgnored = 0x40,

        /// <summary>
        /// INT: the interrupt pin is up.
        /// </summary>
        [Description("INT: the interrupt pin is up; reading the SCSI status takes it down")]
        Interrupt = 0x80
    }
}
