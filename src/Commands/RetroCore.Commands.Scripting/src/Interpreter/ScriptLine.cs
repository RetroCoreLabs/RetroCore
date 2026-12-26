//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Commands.Scripting.Interpreter
{
    /// <summary>
    /// One classified line of a script. Produced by <see cref="ScriptLexer"/>.
    /// </summary>
    public sealed class ScriptLine
    {
        /// <summary>Construct a classified script line.</summary>
        /// <param name="directive">The directive kind.</param>
        /// <param name="argument">Directive argument (e.g. label name, file path) — may be empty.</param>
        /// <param name="raw">The original line text, trimmed.</param>
        /// <param name="lineNumber">Line number (1-based) for diagnostics.</param>
        public ScriptLine(ScriptDirective directive, string argument, string raw, int lineNumber)
        {
            Directive = directive;
            Argument = argument ?? string.Empty;
            Raw = raw ?? string.Empty;
            LineNumber = lineNumber;
        }

        /// <summary>Classification of the line.</summary>
        public ScriptDirective Directive { get; }

        /// <summary>Directive argument text (post-keyword remainder).</summary>
        public string Argument { get; }

        /// <summary>Raw line (trimmed) as it appeared in the source.</summary>
        public string Raw { get; }

        /// <summary>One-based line number in the original source.</summary>
        public int LineNumber { get; }
    }
}
