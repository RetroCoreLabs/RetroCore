//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.IEC
{
    /// <summary>What a machine did with a file without using the serial bus.</summary>
    public enum IecShortcut
    {
        /// <summary>A program was read from the drive straight into memory.</summary>
        Load = 0,

        /// <summary>A program was written from memory straight to the drive.</summary>
        Save = 1,
    }
}
