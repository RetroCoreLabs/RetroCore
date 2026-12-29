//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Devices.IEC
{
    /// <summary>What a program wants to do with a file it opens.</summary>
    public enum CbmOpenMode
    {
        /// <summary>The text gives no mode: the channel decides.</summary>
        None,

        /// <summary>Read (<c>,R</c>).</summary>
        Read,

        /// <summary>Write a new file (<c>,W</c>).</summary>
        Write,

        /// <summary>Write on at the end of a file (<c>,A</c>).</summary>
        Append
    }
}
