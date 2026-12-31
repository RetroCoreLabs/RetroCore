//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Western Digital, FD 179X-02 Floppy Disk Formatter/Controller Family data sheet, May 1980: Processor Interface p.6, Status Description p.16, Table 6 Status Register Summary p.23
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.WesternDigital.Floppy.FD179X
{
    /// <summary>
    /// The status byte. Type I commands are Restore, Seek and the Steps; types II and III read and write.
    /// </summary>
    [Flags]
    public enum Wd17xxStatusBits : byte
    {
        /// <summary>
        /// S0 BUSY.
        /// </summary>
        [Description("S0 BUSY: a command is running")]
        Busy = 1 << 0,

        /// <summary>
        /// S1: after a type I command INDEX, the index hole is at the sensor; after a read or write DRQ, the data register wants attention.
        /// </summary>
        [Description("S1: after a type I command INDEX, the index hole is at the sensor; after a read or write DRQ, the data register wants attention")]
        IndexOrDataRequest = 1 << 1,

        /// <summary>
        /// S2: after a type I command TRACK 0, the head is over track 0; after a read or write LOST DATA, the computer was too late for a byte.
        /// </summary>
        [Description("S2: after a type I command TRACK 0, the head is over track 0; after a read or write LOST DATA, the computer was too late for a byte")]
        TrackZeroOrLostData = 1 << 2,

        /// <summary>
        /// S3 CRC ERROR.
        /// </summary>
        [Description("S3 CRC ERROR: the check bytes were wrong, in an ID field if S4 is also set, else in the data field")]
        CrcError = 1 << 3,

        /// <summary>
        /// S4: after a type I command SEEK ERROR, the track was not verified; after a read or write RECORD NOT FOUND.
        /// </summary>
        [Description("S4: after a type I command SEEK ERROR, the track was not verified; after a read or write RECORD NOT FOUND")]
        SeekErrorOrNotFound = 1 << 4,

        /// <summary>
        /// S5: after a type I command HEAD LOADED; after a sector read RECORD TYPE, 1 = deleted data mark; after a write WRITE FAULT.
        /// </summary>
        [Description("S5: after a type I command HEAD LOADED; after a sector read RECORD TYPE, 1 = deleted data mark; after a write WRITE FAULT")]
        HeadLoadedOrRecordType = 1 << 5,

        /// <summary>
        /// S6 WRITE PROTECT.
        /// </summary>
        [Description("S6 WRITE PROTECT: the disk is write protected; 0 after a read")]
        WriteProtect = 1 << 6,

        /// <summary>
        /// S7 NOT READY.
        /// </summary>
        [Description("S7 NOT READY: the drive is not ready (FD179X); on the WD177x, which has no ready input, this is the motor")]
        NotReady = 1 << 7,
    }
}
