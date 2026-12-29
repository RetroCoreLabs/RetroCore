//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Devices.IEC
{
    /// <summary>
    /// The status lines a Commodore drive gives on channel 15 that more than one part of the
    /// built-in drive uses. Measured on the 1541 and 1571 ROMs run by <c>LleGcrDriveBoard</c>
    /// on 2026-12-27 and 2026-12-28; the 1581 ROM gives the same lines.
    /// </summary>
    internal static class CbmDosStatus
    {
        /// <summary>All is well.</summary>
        public const string Ok = "00, OK,00,00";

        /// <summary>A file name with <c>*</c> or <c>?</c> for a new file.</summary>
        public const string PatternForNewFile = "33,SYNTAX ERROR,00,00";

        /// <summary>The file is open for writing on another channel.</summary>
        public const string WriteFileOpen = "60, WRITE FILE OPEN,00,00";

        /// <summary>No such file.</summary>
        public const string FileNotFound = "62, FILE NOT FOUND,00,00";

        /// <summary>The name is in use.</summary>
        public const string FileExists = "63, FILE EXISTS,00,00";

        /// <summary>The file has another type than the one asked for.</summary>
        public const string FileTypeMismatch = "64, FILE TYPE MISMATCH,00,00";

        /// <summary>No room for the file.</summary>
        public const string DiskFull = "72, DISK FULL,00,00";

        /// <summary>No disk in the drive.</summary>
        public const string DriveNotReady = "74,DRIVE NOT READY,00,00";
    }
}
