//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Abstractions.Symbols
{
    /// <summary>
    /// Result of <see cref="ISymbolProvider.FindAddress"/>. Carries the
    /// resolved PC, whether the line was an exact match, and the actual
    /// line where the breakpoint landed (which may differ from the
    /// requested line when the user clicked on a comment or blank line).
    /// Three-outcome shape (None / Exact / Nearest) is why it's a struct
    /// return rather than a <c>Try*</c> pattern.
    /// </summary>
    public readonly struct AddressLookupResult
    {
        /// <summary>Whether and how precisely the line resolved.</summary>
        public SymbolMatchKind MatchKind { get; }

        /// <summary>Resolved PC — meaningful when <see cref="MatchKind"/> is not <see cref="SymbolMatchKind.None"/>.</summary>
        public uint Address { get; }

        /// <summary>The actual line where the breakpoint landed. The DAP handler emits this directly as <c>Breakpoint.line</c> in the response — no callsite arithmetic.</summary>
        public int ResolvedLine { get; }

        /// <summary><see cref="ResolvedLine"/> minus the requested line. Zero when <see cref="MatchKind"/> = <see cref="SymbolMatchKind.Exact"/>; positive when the BP landed on a later line; negative would indicate a preceding line.</summary>
        public int LineDiff { get; }

        /// <summary>Construct a lookup result.</summary>
        public AddressLookupResult(SymbolMatchKind matchKind, uint address, int resolvedLine, int lineDiff)
        {
            MatchKind = matchKind;
            Address = address;
            ResolvedLine = resolvedLine;
            LineDiff = lineDiff;
        }

        /// <summary>The "no match" sentinel.</summary>
        public static AddressLookupResult NoMatch => default;
    }
}
