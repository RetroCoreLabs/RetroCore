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
    /// The stores a target sends bytes from and takes bytes into.
    /// </summary>
    /// <remarks>
    /// A step in a target's line names one of these, and the target asks its device type for each
    /// byte by store and position. The base of a target holds the main store, the sense store and
    /// the sense answer itself; the others belong to the device type. No document gives these
    /// numbers: they are this program's own.
    /// </remarks>
    public enum TargetStore
    {
        /// <summary>
        /// The main store: the command bytes come in here, and short answers are sent from here.
        /// </summary>
        Main = 0,

        /// <summary>
        /// The sense store: the 18 bytes of sense data kept for the initiator.
        /// </summary>
        Sense = 1,

        /// <summary>
        /// The data of a disk: blocks read or written. Held by the device type.
        /// </summary>
        DiskData = 2,

        /// <summary>
        /// The data of a tape: records read or written. Held by the device type.
        /// </summary>
        TapeData = 2,

        /// <summary>
        /// The parameter list of a tape. Held by the device type.
        /// </summary>
        TapeParameterList = 3,

        /// <summary>
        /// The sense answer: the copy of the sense data that a REQUEST SENSE is sending.
        /// </summary>
        SenseAnswer = 4,
    }
}
