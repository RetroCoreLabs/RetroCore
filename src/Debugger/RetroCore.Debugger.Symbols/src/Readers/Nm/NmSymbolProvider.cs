//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Debugger.Symbols.Internal;

namespace RetroCore.Debugger.Symbols.Readers.Nm
{
    /// <summary>
    /// <see cref="ISymbolProvider"/> backed by symbols parsed from BSD
    /// <c>nm(1)</c> output. Used for SunOS kernel (<c>vmunix</c>) symbol
    /// dumps, BSD a.out binaries, and any other tool that can emit the
    /// plain-text "address type name" format.
    /// </summary>
    /// <remarks>
    /// Inherits the standard <see cref="ISymbolProvider"/> lookup surface
    /// from <see cref="FrozenTableSymbolProviderBase"/>. The reader handles
    /// loading; this provider only carries identity + the synthesised
    /// module list. No source-file info is present (nm output carries no
    /// file/line metadata — use stabs for that).
    /// </remarks>
    public sealed class NmSymbolProvider : FrozenTableSymbolProviderBase
    {
        /// <summary>The empty provider — used when no symbols are loaded.</summary>
        public static readonly NmSymbolProvider Empty = new NmSymbolProvider(
            FrozenSymbolTable.Empty,
            Array.Empty<SymbolModule>());

        /// <summary>Construct from a frozen table + pre-built module list. Used by <see cref="NmSymbolReader"/> internally.</summary>
        public NmSymbolProvider(FrozenSymbolTable table, SymbolModule[] modules)
            : base(table, modules, Array.Empty<SourceFileEntry>())
        {
        }

        /// <inheritdoc/>
        public override string Name => "BSD nm symbols";
    }
}
