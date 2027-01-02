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
    /// The page control field of MODE SENSE: which values of a page are asked for.
    /// </summary>
    /// <remarks>
    /// S2 8.2.10, the page control field of the MODE SENSE command.
    /// </remarks>
    public enum SCSIModeSense : byte
    {
        /// <summary>
        /// Current values.
        /// </summary>
        CurrentValues = 0,

        /// <summary>
        /// Changeable values.
        /// </summary>
        ChangeableValues = 1,

        /// <summary>
        /// Default values.
        /// </summary>
        DefaultValues = 2,

        /// <summary>
        /// Saved values.
        /// </summary>
        SavedValues = 3,
    }
}
