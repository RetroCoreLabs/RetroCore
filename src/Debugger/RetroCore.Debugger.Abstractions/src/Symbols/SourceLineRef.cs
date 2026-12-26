//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Abstractions.Symbols
{
    /// <summary>
    /// One (line, column[, endLine, endColumn]) tuple returned by
    /// <see cref="ISymbolProvider.GetExecutableLines"/>. Feeds DAP
    /// <c>breakpointLocations</c> so the IDE can draw gutter dots only
    /// on lines that have executable code. Multiple entries may share
    /// a line when that line has multiple basic blocks.
    /// </summary>
    public readonly struct SourceLineRef
    {
        /// <summary>1-based line number.</summary>
        public int Line { get; }

        /// <summary>1-based column number. <c>0</c> when not known.</summary>
        public int Column { get; }

        /// <summary>1-based end-line for multi-line ranges. <c>0</c> when single-line.</summary>
        public int EndLine { get; }

        /// <summary>1-based end-column. <c>0</c> when not known.</summary>
        public int EndColumn { get; }

        /// <summary>Construct a line reference.</summary>
        public SourceLineRef(int line, int column, int endLine, int endColumn)
        {
            Line = line;
            Column = column;
            EndLine = endLine;
            EndColumn = endColumn;
        }
    }
}
