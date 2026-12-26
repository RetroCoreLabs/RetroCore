//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Abstractions.Symbols
{
    /// <summary>
    /// One inlined frame in a stack-walk. PC may live inside zero or more
    /// inlining sites; <see cref="ISymbolProvider.GetInlineFrames"/> returns
    /// the chain outer-to-inner (index 0 = enclosing real function,
    /// last = innermost inlined). DAP <c>stackTrace</c> emits each as a
    /// separate frame with <c>presentationHint = "subtle"</c>.
    /// </summary>
    /// <remarks>
    /// v1 (no DWARF) — provider always returns an empty list. DWARF
    /// readers (v2) populate from <c>DW_TAG_inlined_subroutine</c> with
    /// names resolved via <c>DW_AT_abstract_origin</c>.
    /// </remarks>
    public readonly struct InlineFrame
    {
        /// <summary>Name of the original (inlined) function — what the source code wrote, not what the optimiser produced.</summary>
        public string FunctionName { get; }

        /// <summary>Source-file path of the call site, or null when unknown.</summary>
        public string? SourcePath { get; }

        /// <summary>1-based line of the call site. <c>0</c> when unknown.</summary>
        public int Line { get; }

        /// <summary>1-based column of the call site. <c>0</c> when unknown.</summary>
        public int Column { get; }

        /// <summary>Construct an inlined frame entry.</summary>
        public InlineFrame(string functionName, string? sourcePath, int line, int column)
        {
            FunctionName = functionName;
            SourcePath = sourcePath;
            Line = line;
            Column = column;
        }
    }
}
