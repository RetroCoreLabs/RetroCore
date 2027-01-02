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
    /// The status byte a target sends at the end of a command.
    /// </summary>
    /// <remarks>
    /// S2 7.3, Table 27, p.72. Bits 5 to 1 carry the code; bits 7, 6 and 0 are reserved. S1
    /// section 14, Table 14-2, p.185 has the first seven of them; COMMAND TERMINATED and QUEUE
    /// FULL are S2 only.
    /// </remarks>
    public enum SCSIStatus : byte
    {
        /// <summary>
        /// GOOD: the command is done.
        /// </summary>
        Good = 0x00,

        /// <summary>
        /// CHECK CONDITION: sense data is kept for the initiator.
        /// </summary>
        CheckCondition = 0x02,

        /// <summary>
        /// CONDITION MET: a search found its data, or a pre-fetch fitted.
        /// </summary>
        ConditionMet = 0x04,

        /// <summary>
        /// BUSY: the target cannot take the command now.
        /// </summary>
        Busy = 0x08,

        /// <summary>
        /// INTERMEDIATE: a linked command is done.
        /// </summary>
        Intermediate = 0x10,

        /// <summary>
        /// INTERMEDIATE-CONDITION MET: a linked command is done and its condition was met.
        /// </summary>
        IntermediateConditionMet = 0x14,

        /// <summary>
        /// RESERVATION CONFLICT: the unit is reserved for another initiator.
        /// </summary>
        ReservationConflict = 0x18,

        /// <summary>
        /// COMMAND TERMINATED: the command was ended by a TERMINATE I/O PROCESS message.
        /// </summary>
        CommandTerminated = 0x22,

        /// <summary>
        /// QUEUE FULL: the queue of tagged commands is full.
        /// </summary>
        QueueFull = 0x28,
    }
}
