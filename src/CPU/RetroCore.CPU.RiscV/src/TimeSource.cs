//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.RiscV
{
    /// <summary>
    /// Returns the platform's real-time counter (mtime): what the <c>time</c> CSR reads.
    /// </summary>
    /// <remarks>
    /// The counter lives in a platform timer such as the CLINT, not in the hart
    /// (Vol I, "Zicntr"; Vol II, "Machine Timer Registers").
    /// </remarks>
    /// <returns>
    /// The current mtime value.
    /// </returns>
    public delegate ulong TimeSource();
}
