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
    /// Bits of the status register.
    /// </summary>
    [Flags]
    public enum Ncr53C90StatusBits : byte
    {
        /// <summary>
        /// Phase of the bus: 0 data out, 1 data in, 2 command, 3 status, 6 message out, 7 message in.
        /// </summary>
        [Description("Phase of the bus: 0 data out, 1 data in, 2 command, 3 status, 6 message out, 7 message in")]
        Phase = 0x07,

        /// <summary>
        /// The command received belongs to a known group.
        /// </summary>
        [Description("The command received belongs to a known group")]
        TransferComplete = 1 << 3,

        /// <summary>
        /// The transfer counter reached zero.
        /// </summary>
        [Description("The transfer counter reached zero")]
        TerminalCount = 1 << 4,

        /// <summary>
        /// A byte came with wrong parity.
        /// </summary>
        [Description("A byte came with wrong parity")]
        ParityError = 1 << 5,

        /// <summary>
        /// The buffer or the command register was overrun, or the direction was wrong.
        /// </summary>
        [Description("The buffer or the command register was overrun, or the direction was wrong")]
        GrossError = 1 << 6,

        /// <summary>
        /// The chip asks for an interrupt; reserved in the plain 53C90.
        /// </summary>
        [Description("The chip asks for an interrupt; reserved in the plain 53C90")]
        Interrupt = 1 << 7,
    }
}
