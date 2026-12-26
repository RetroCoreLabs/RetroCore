//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Commands.Parsing
{
    /// <summary>
    /// One token produced by <see cref="CommandTextParser"/>. Immutable.
    /// </summary>
    public sealed class Token
    {
        /// <summary>Construct a token.</summary>
        /// <param name="text">Decoded text (quotes removed, escapes resolved).</param>
        /// <param name="start">Start position in the source line.</param>
        /// <param name="length">Length in the source line (including quotes when quoted).</param>
        /// <param name="kind">Classification: Word / OptionLong / OptionShort / Assignment.</param>
        /// <param name="isQuoted"><see langword="true"/> when the source token was quoted.</param>
        public Token(string text, int start, int length, TokenKind kind, bool isQuoted)
        {
            Text = text;
            Start = start;
            Length = length;
            Kind = kind;
            IsQuoted = isQuoted;
        }

        /// <summary>Decoded text value (unquoted, escapes resolved).</summary>
        public string Text { get; }

        /// <summary>Start position in the source line (zero-based).</summary>
        public int Start { get; }

        /// <summary>Length in the source line (including quotes when <see cref="IsQuoted"/>).</summary>
        public int Length { get; }

        /// <summary>Token classification.</summary>
        public TokenKind Kind { get; }

        /// <summary><see langword="true"/> when the source token was quoted.</summary>
        public bool IsQuoted { get; }
    }

    /// <summary>Classifies a <see cref="Token"/> for binding purposes.</summary>
    public enum TokenKind
    {
        /// <summary>Plain word — command name fragment, positional argument, or option value.</summary>
        Word,

        /// <summary>Long option (starts with <c>--</c>). <see cref="Token.Text"/> excludes the leading dashes.</summary>
        OptionLong,

        /// <summary>Short option (starts with <c>-</c>, single character). <see cref="Token.Text"/> excludes the dash.</summary>
        OptionShort,

        /// <summary>Value attached to an option via <c>=</c> (for example <c>--timeout=30</c> yields the <c>30</c> token as <see cref="Assignment"/>).</summary>
        Assignment,
    }
}
