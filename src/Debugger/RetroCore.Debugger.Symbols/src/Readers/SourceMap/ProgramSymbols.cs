//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#nullable enable

using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Debugger.Symbols.Internal;

namespace RetroCore.Debugger.Symbols.Readers.SourceMap
{
    /// <summary>
    /// The names and source lines of one loaded program, made with <see cref="ProgramSymbolBuilder"/>.
    /// </summary>
    public sealed class ProgramSymbols : FrozenTableSymbolProviderBase
    {
        internal ProgramSymbols(string name, FrozenSymbolTable table, SymbolModule module, SourceFileEntry[] files)
            : base(table, new[] { module }, files)
        {
            Name = name;
        }

        /// <inheritdoc/>
        public override string Name { get; }
    }
}
