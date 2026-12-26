//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Commands.Parsing
{
    /// <summary>
    /// Result of tokenising one command line. The dispatcher consumes this to
    /// resolve the command path (longest-match against registered commands),
    /// then hands the remaining tokens to the binder.
    /// </summary>
    public sealed class ParsedLine
    {
        private static readonly Token[] s_noTokens = Array.Empty<Token>();

        /// <summary>Construct a parsed line.</summary>
        /// <param name="source">The original source text.</param>
        /// <param name="tokens">Tokens in source order.</param>
        /// <param name="parseError">Parse error when the tokenizer failed; <see langword="null"/> on success.</param>
        public ParsedLine(string source, Token[]? tokens, string? parseError)
        {
            Source = source ?? string.Empty;
            Tokens = tokens ?? s_noTokens;
            ParseError = parseError;
        }

        /// <summary>The original source line (without trailing newline).</summary>
        public string Source { get; }

        /// <summary>Tokens in source order. Empty when the line was empty or only a comment.</summary>
        public IReadOnlyList<Token> Tokens { get; }

        /// <summary><see langword="null"/> on success; otherwise a diagnostic message.</summary>
        public string? ParseError { get; }

        /// <summary><see langword="true"/> when the line parsed without error.</summary>
        public bool IsValid => ParseError == null;
    }
}
