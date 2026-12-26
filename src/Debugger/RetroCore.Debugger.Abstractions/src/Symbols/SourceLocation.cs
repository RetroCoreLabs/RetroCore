//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Abstractions.Symbols
{
    /// <summary>
    /// (file, line, column) tuple returned by
    /// <see cref="ISymbolProvider.TryGetSourceLocation"/>. Used by DAP
    /// <c>stackTrace</c> for the per-frame <c>source</c>/<c>line</c>
    /// fields and by the IDE gutter highlight at the paused PC.
    /// </summary>
    public readonly struct SourceLocation
    {
        /// <summary>Absolute source-file path (matches DAP <c>Source.path</c>).</summary>
        public string Path { get; }

        /// <summary>1-based line number. <c>0</c> when no line info is available.</summary>
        public int Line { get; }

        /// <summary>1-based column number. <c>0</c> when not known.</summary>
        public int Column { get; }

        /// <summary>Construct a source location.</summary>
        public SourceLocation(string path, int line, int column)
        {
            Path = path;
            Line = line;
            Column = column;
        }
    }
}
