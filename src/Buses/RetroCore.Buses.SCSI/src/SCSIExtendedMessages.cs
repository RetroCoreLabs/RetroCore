//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Codes of the SCSI standard, by the names the standard gives them.
//
// Sources, by the short names used in the comments below:
//   S1 = ANSI X3.131-1986, Small Computer System Interface.
//   S2 = ANSI X3.131-1994, Small Computer System Interface - 2.
// The comment on an enum names the table it was taken from and the printed page.
//
// Names: the name of the standard with every word starting in a capital and nothing between the
// words; the comment on a member gives the standard's own writing. A number in brackets in the
// standard's name, as in READ(10), is the number of command bytes and follows the name.

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// The code in the third byte of an extended message.
    /// </summary>
    /// <remarks>
    /// S2 6.5, Table 12, p.54. The base of a target answers every extended message with MESSAGE
    /// REJECT and uses no member of this list itself. Code 02h was EXTENDED IDENTIFY in S1 and is
    /// reserved in S2 (note under Table 12).
    /// </remarks>
    public enum SCSIExtendedMessages : byte
    {
        /// <summary>
        /// MODIFY DATA POINTER.
        /// </summary>
        ModifyDataPointer = 0x00,

        /// <summary>
        /// SYNCHRONOUS DATA TRANSFER REQUEST.
        /// </summary>
        SynchronousDataTransferRequest = 0x01,

        /// <summary>
        /// WIDE DATA TRANSFER REQUEST.
        /// </summary>
        WideDataTransferRequest = 0x03,
    }
}
