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
    /// What a device type tells the sense store about a failure, besides key and code.
    /// </summary>
    /// <remarks>
    /// The fields are those of the extended sense data, S2 8.2.14, Table 65, p.114: the valid bit
    /// and the error code of byte 0, the three bits at the top of byte 2, and the information field
    /// of bytes 3 to 6.
    /// </remarks>
    internal sealed class SenseDetails
    {
        /// <summary>
        /// True when the information field holds nothing the standard defines: the valid bit is
        /// then sent as 0.
        /// </summary>
        internal bool InformationInvalid { get; set; }

        /// <summary>
        /// True for a deferred error (error code 71h), false for an error of the present command
        /// (error code 70h).
        /// </summary>
        internal bool Deferred { get; set; }

        /// <summary>
        /// The filemark bit: a tape read met a filemark.
        /// </summary>
        internal bool Filemark { get; set; }

        /// <summary>
        /// The end-of-medium bit.
        /// </summary>
        internal bool EndOfMedium { get; set; }

        /// <summary>
        /// The incorrect length indicator: the block was not as long as asked.
        /// </summary>
        internal bool IncorrectLength { get; set; }

        /// <summary>
        /// A sense key, for a device type that carries one along with the flags.
        /// </summary>
        internal byte SenseKey { get; set; }

        /// <summary>
        /// The information field: 32 bits, signed, since a tape reports a difference that can be
        /// negative (S2 8.2.14, p.115).
        /// </summary>
        internal int Information { get; set; }

        /// <summary>
        /// An additional sense code and qualifier, for a device type that carries them along with
        /// the flags.
        /// </summary>
        internal ushort AdditionalSenseCode { get; set; }
    }
}
