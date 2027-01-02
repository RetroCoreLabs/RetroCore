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
    /// The code field of the SPACE command of a sequential-access device.
    /// </summary>
    /// <remarks>
    /// S2 10.2.12, Table 189, p.240.
    /// </remarks>
    public enum SCSISpace : byte
    {
        /// <summary>
        /// Blocks.
        /// </summary>
        Blocks = 0,

        /// <summary>
        /// Filemarks.
        /// </summary>
        Filemarks = 1,

        /// <summary>
        /// Sequential filemarks.
        /// </summary>
        SequentialFilemarks = 2,

        /// <summary>
        /// End-of-data.
        /// </summary>
        EndOfData = 3,

        /// <summary>
        /// Setmarks.
        /// </summary>
        Setmarks = 4,

        /// <summary>
        /// Sequential setmarks.
        /// </summary>
        SequentialSetmarks = 5,
    }
}
