//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// One of the small types a SCSI target is built from: a store of bytes, the stores a target can send
// from and take into, the line of steps that answer a command, and the working state of a target.
//
// Sources, by the short names used in the comments below:
//   S1 = ANSI X3.131-1986, Small Computer System Interface.
//   S2 = ANSI X3.131-1994, Small Computer System Interface - 2.

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// The kinds of step a target can line up as the answer to a command.
    /// </summary>
    internal enum StepKind
    {
        /// <summary>
        /// No step.
        /// </summary>
        None = 0,

        /// <summary>
        /// STATUS phase: one status byte.
        /// </summary>
        Status = 1,

        /// <summary>
        /// MESSAGE IN phase: one message byte.
        /// </summary>
        MessageIn = 2,

        /// <summary>
        /// DATA IN phase: a number of bytes from a store.
        /// </summary>
        DataIn = 3,

        /// <summary>
        /// DATA OUT phase: a number of bytes into a store.
        /// </summary>
        DataOut = 4,

        /// <summary>
        /// BUS FREE phase: the target lets go of the bus.
        /// </summary>
        BusFree = 5,
    }
}
