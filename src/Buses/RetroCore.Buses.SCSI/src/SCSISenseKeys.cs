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
    /// The sense key in the low four bits of byte 2 of the sense data.
    /// </summary>
    /// <remarks>
    /// S2 8.2.14.3, Tables 69 and 70, p.119-120. Key Fh is reserved. <see cref="SenseKey"/> holds
    /// the same keys as whole numbers, for the calls of the target base.
    /// </remarks>
    public enum SCSISenseKeys : byte
    {
        /// <summary>
        /// NO SENSE.
        /// </summary>
        NoSense = 0x0,

        /// <summary>
        /// RECOVERED ERROR.
        /// </summary>
        RecoveredError = 0x1,

        /// <summary>
        /// NOT READY.
        /// </summary>
        NotReady = 0x2,

        /// <summary>
        /// MEDIUM ERROR.
        /// </summary>
        MediumError = 0x3,

        /// <summary>
        /// HARDWARE ERROR.
        /// </summary>
        HardwareError = 0x4,

        /// <summary>
        /// ILLEGAL REQUEST.
        /// </summary>
        IllegalRequest = 0x5,

        /// <summary>
        /// UNIT ATTENTION.
        /// </summary>
        UnitAttention = 0x6,

        /// <summary>
        /// DATA PROTECT.
        /// </summary>
        DataProtect = 0x7,

        /// <summary>
        /// BLANK CHECK.
        /// </summary>
        BlankCheck = 0x8,

        /// <summary>
        /// VENDOR-SPECIFIC.
        /// </summary>
        VendorSpecific = 0x9,

        /// <summary>
        /// COPY ABORTED.
        /// </summary>
        CopyAborted = 0xA,

        /// <summary>
        /// ABORTED COMMAND.
        /// </summary>
        AbortedCommand = 0xB,

        /// <summary>
        /// EQUAL.
        /// </summary>
        Equal = 0xC,

        /// <summary>
        /// VOLUME OVERFLOW.
        /// </summary>
        VolumeOverflow = 0xD,

        /// <summary>
        /// MISCOMPARE.
        /// </summary>
        Miscompare = 0xE,
    }
}
