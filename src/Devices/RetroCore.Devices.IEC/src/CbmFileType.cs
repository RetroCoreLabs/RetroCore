//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Devices.IEC
{
    /// <summary>
    /// CBM DOS file types (the low nibble of a directory entry's type byte).
    /// </summary>
    public enum CbmFileType
    {
        /// <summary>Deleted / scratched entry.</summary>
        DEL = 0,

        /// <summary>Sequential data file.</summary>
        SEQ = 1,

        /// <summary>Program file.</summary>
        PRG = 2,

        /// <summary>User file.</summary>
        USR = 3,

        /// <summary>Relative (random-access) file.</summary>
        REL = 4,

        /// <summary>1581 partition: a run of sectors one after the other.</summary>
        CBM = 5
    }
}
