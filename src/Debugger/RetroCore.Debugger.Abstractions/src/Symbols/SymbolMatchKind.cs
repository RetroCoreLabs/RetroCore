//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Abstractions.Symbols
{
    /// <summary>
    /// How precise a <see cref="ISymbolProvider.FindAddress"/> lookup was.
    /// Distinguishes "the requested line had executable code" from "the
    /// nearest preceding/following line did" so the DAP <c>setBreakpoints</c>
    /// handler can report the line where the BP actually landed.
    /// </summary>
    public enum SymbolMatchKind
    {
        /// <summary>No symbol matched the request.</summary>
        None,

        /// <summary>Exact name / address / line match.</summary>
        Exact,

        /// <summary>Nearest-line match — <c>LineDiff</c> on <see cref="AddressLookupResult"/> is non-zero.</summary>
        Nearest,
    }
}
