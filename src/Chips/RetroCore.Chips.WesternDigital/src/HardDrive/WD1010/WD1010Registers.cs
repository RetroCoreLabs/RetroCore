//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Western Digital, 1986 Storage Management Products Handbook, WD1010-05 Winchester Disk Controller: Task File p.3-8, SDH byte p.3-9, Status Register and Command Register p.3-10
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.WesternDigital.HardDrive.WD1010
{
    /// <summary>
    /// The error flags, valid after a command that ended with the error bit of the status set.
    /// </summary>
    [Flags]
    public enum WD1010ErrorBits : byte
    {
        /// <summary>
        /// DM: the data address mark was not found after the right sector ID.
        /// </summary>
        [Description("DM: the data address mark was not found after the right sector ID")]
        DataAddressMarkNotFound = 1 << 0,

        /// <summary>
        /// TK: Restore gave 1024 steps and track 0 was not reached.
        /// </summary>
        [Description("TK: Restore gave 1024 steps and track 0 was not reached")]
        TrackZeroError = 1 << 1,

        /// <summary>
        /// AC: the command does not exist, or the drive was not ready or had a write fault.
        /// </summary>
        [Description("AC: the command does not exist, or the drive was not ready or had a write fault")]
        AbortedCommand = 1 << 2,

        /// <summary>
        /// ID: no ID field with this cylinder, head, sector and size, or its check bytes were wrong.
        /// </summary>
        [Description("ID: no ID field with this cylinder, head, sector and size, or its check bytes were wrong")]
        IdNotFound = 1 << 4,

        /// <summary>
        /// CRC.
        /// </summary>
        [Description("CRC: the check bytes of the data field were wrong")]
        CrcDataField = 1 << 6,

        /// <summary>
        /// BB: the ID field carries a bad block mark.
        /// </summary>
        [Description("BB: the ID field carries a bad block mark")]
        BadBlock = 1 << 7,
    }

    /// <summary>
    /// The SDH byte.
    /// </summary>
    [Flags]
    public enum WD1010SdhBits : byte
    {
        /// <summary>
        /// Head number, 0 to 7.
        /// </summary>
        [Description("Head number, 0 to 7")]
        Head = 7 << 0,

        /// <summary>
        /// Drive, 0 to 3 for drive select 1 to 4.
        /// </summary>
        [Description("Drive, 0 to 3 for drive select 1 to 4")]
        Drive = 3 << 3,

        /// <summary>
        /// Sector size.
        /// </summary>
        [Description("Sector size: 0 = 256, 1 = 512, 2 = 1024, 3 = 128 bytes")]
        SectorSize = 3 << 5,

        /// <summary>
        /// EXT.
        /// </summary>
        [Description("EXT: the data field is 7 bytes longer for an error correction code, and the chip writes no check bytes")]
        Extended = 1 << 7,
    }
}
