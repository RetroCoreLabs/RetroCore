//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;

namespace RetroCore.Commands.Parsing
{
    /// <summary>
    /// Lightweight, in-house command-line tokenizer. Produces a
    /// <see cref="ParsedLine"/> with ordered <see cref="Token"/>s, each
    /// carrying position information for downstream completion queries.
    /// </summary>
    /// <remarks>
    /// Grammar:
    /// <list type="bullet">
    ///   <item><description>Tokens are separated by whitespace (space, tab).</description></item>
    ///   <item><description>Double-quoted strings allow embedded whitespace. Inside quotes, <c>\"</c> escapes a quote and <c>\\</c> escapes a backslash.</description></item>
    ///   <item><description><c>#</c> outside a quoted string begins a comment that runs to end of line.</description></item>
    ///   <item><description>A token starting with <c>--</c> becomes <see cref="TokenKind.OptionLong"/>. If the token contains <c>=</c>, the part before <c>=</c> becomes the option name and the part after is emitted as a separate <see cref="TokenKind.Assignment"/> token.</description></item>
    ///   <item><description>A token starting with <c>-</c> followed by a single non-digit character is classified as <see cref="TokenKind.OptionShort"/>. A <c>-</c> followed by a digit is treated as a <see cref="TokenKind.Word"/> (negative number or value).</description></item>
    /// </list>
    /// </remarks>
    public sealed class CommandTextParser
    {
        /// <summary>Parse a command line.</summary>
        /// <param name="line">Source text (no trailing newline).</param>
        /// <returns>A <see cref="ParsedLine"/>; inspect <see cref="ParsedLine.ParseError"/> for diagnostics.</returns>
        public ParsedLine Parse(string line)
        {
            if (line == null) return new ParsedLine(string.Empty, null, null);

            List<Token> tokens = new List<Token>();
            StringBuilder buffer = new StringBuilder();
            int i = 0;
            int len = line.Length;

            while (i < len)
            {
                char c = line[i];

                // Skip whitespace between tokens.
                if (c == ' ' || c == '\t') { i++; continue; }

                // Comments start with '#' outside quotes.
                if (c == '#') break;

                // Quoted string.
                if (c == '"')
                {
                    int start = i;
                    buffer.Length = 0;
                    bool closed = ReadQuoted(line, ref i, buffer);
                    if (!closed)
                    {
                        return new ParsedLine(line, tokens.ToArray(),
                            "Unterminated quoted string starting at position " + start);
                    }
                    tokens.Add(new Token(buffer.ToString(), start, i - start, TokenKind.Word, isQuoted: true));
                    continue;
                }

                // Plain token — read until whitespace, '#', or '=' at option split.
                int tokStart = i;
                buffer.Length = 0;
                int equalsIndex = -1;
                bool valueQuoted = false;
                while (i < len)
                {
                    char t = line[i];
                    if (t == ' ' || t == '\t' || t == '#') break;
                    buffer.Append(t);
                    i++;
                    if (t == '=' && equalsIndex < 0)
                    {
                        equalsIndex = i - 1;
                        // An option's value may be quoted: --path="C:\My Files\a.log". The quotes
                        // are taken off, and the value may hold spaces and '#' as a quoted word
                        // does. Before 2026-11-10 the quotes stayed in the value and a space ended
                        // it, so log.file --path="..." named a file with quote marks in its path.
                        if (i < len && line[i] == '"' && buffer[0] == '-')
                        {
                            int quoteStart = i;
                            if (!ReadQuoted(line, ref i, buffer))
                            {
                                return new ParsedLine(line, tokens.ToArray(),
                                    "Unterminated quoted string starting at position " + quoteStart);
                            }
                            valueQuoted = true;
                            break;
                        }
                    }
                }

                string raw = buffer.ToString();
                ClassifyAndAppend(tokens, raw, tokStart, equalsIndex - tokStart, valueQuoted);
            }

            return new ParsedLine(line, tokens.ToArray(), parseError: null);
        }

        // Reads a quoted string starting at line[i] (the opening quote) into buffer, without the
        // quotes. A backslash before a quote or a backslash is an escape. On return i is past the
        // closing quote. False when the line ends before the closing quote.
        private static bool ReadQuoted(string line, ref int i, StringBuilder buffer)
        {
            int len = line.Length;
            i++;                    // consume opening quote
            while (i < len)
            {
                char q = line[i];
                if (q == '\\' && i + 1 < len)
                {
                    char next = line[i + 1];
                    if (next == '"' || next == '\\')
                    {
                        buffer.Append(next);
                        i += 2;
                        continue;
                    }
                    buffer.Append(q);
                    i++;
                    continue;
                }
                if (q == '"')
                {
                    i++;            // consume closing quote
                    return true;
                }
                buffer.Append(q);
                i++;
            }
            return false;
        }

        private static void ClassifyAndAppend(List<Token> tokens, string raw, int start, int equalsLocal, bool valueQuoted)
        {
            // Long option: "--name" or "--name=value".
            if (raw.Length >= 2 && raw[0] == '-' && raw[1] == '-')
            {
                if (raw.Length == 2)
                {
                    tokens.Add(new Token("--", start, raw.Length, TokenKind.Word, false));
                    return;
                }
                if (equalsLocal > 1)
                {
                    string name = raw.Substring(2, equalsLocal - 2);
                    string value = raw.Substring(equalsLocal + 1);
                    tokens.Add(new Token(name, start, equalsLocal, TokenKind.OptionLong, false));
                    tokens.Add(new Token(value, start + equalsLocal + 1, raw.Length - equalsLocal - 1, TokenKind.Assignment, valueQuoted));
                }
                else
                {
                    tokens.Add(new Token(raw.Substring(2), start, raw.Length, TokenKind.OptionLong, false));
                }
                return;
            }

            // Short option: single '-' followed by non-digit character(s).
            if (raw.Length >= 2 && raw[0] == '-' && !IsDigit(raw[1]))
            {
                if (equalsLocal > 1)
                {
                    string name = raw.Substring(1, equalsLocal - 1);
                    string value = raw.Substring(equalsLocal + 1);
                    tokens.Add(new Token(name, start, equalsLocal, TokenKind.OptionShort, false));
                    tokens.Add(new Token(value, start + equalsLocal + 1, raw.Length - equalsLocal - 1, TokenKind.Assignment, valueQuoted));
                }
                else
                {
                    tokens.Add(new Token(raw.Substring(1), start, raw.Length, TokenKind.OptionShort, false));
                }
                return;
            }

            // Plain word (includes negative numbers like "-3" and positional args).
            tokens.Add(new Token(raw, start, raw.Length, TokenKind.Word, false));
        }

        private static bool IsDigit(char c) => c >= '0' && c <= '9';
    }
}
