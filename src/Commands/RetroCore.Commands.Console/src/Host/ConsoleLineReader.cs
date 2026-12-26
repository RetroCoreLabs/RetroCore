//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.Commands.Abstractions;

namespace RetroCore.Commands.Console.Host
{
    /// <summary>
    /// Line reader with tab completion, history navigation, and basic
    /// line-editing (home, end, left, right, backspace, delete). Uses only
    /// <see cref="System.Console.ReadKey(bool)"/> so it runs on every .NET
    /// target platform without third-party readline dependencies.
    /// </summary>
    /// <remarks>
    /// Falls back to <see cref="System.Console.ReadLine"/> when input is
    /// redirected (pipes, test harnesses, CI) so scripts drive the REPL
    /// without needing a tty.
    /// </remarks>
    public sealed class ConsoleLineReader
    {
        /// <summary>
        /// Callback the reader calls on TAB to obtain completion candidates.
        /// </summary>
        /// <param name="line">Text entered so far.</param>
        /// <param name="caret">Caret position (0-based).</param>
        public delegate IReadOnlyList<CompletionItem> TabCompleter(string line, int caret);

        private readonly ConsoleHistoryBuffer _history;
        private readonly TabCompleter? _completer;

        /// <summary>Construct a line reader.</summary>
        /// <param name="history">Shared history buffer.</param>
        /// <param name="completer">Optional tab-completion callback.</param>
        public ConsoleLineReader(ConsoleHistoryBuffer history, TabCompleter? completer = null)
        {
            _history = history ?? throw new ArgumentNullException(nameof(history));
            _completer = completer;
        }

        /// <summary>
        /// Prompt and read one line. Returns <see langword="null"/> on EOF
        /// (Ctrl+D / closed pipe / Ctrl+C).
        /// </summary>
        /// <param name="prompt">Prompt string to display.</param>
        public string? ReadLine(string prompt)
        {
            if (System.Console.IsInputRedirected)
            {
                System.Console.Write(prompt);
                string? piped = System.Console.ReadLine();
                if (!string.IsNullOrWhiteSpace(piped))
                {
                    string expanded = _history.ExpandHistoryReferences(piped);
                    if (!ReferenceEquals(expanded, piped) && !string.Equals(expanded, piped, StringComparison.Ordinal))
                    {
                        // History-expansion happened — echo resolved line for transparency.
                        System.Console.WriteLine("> " + expanded);
                        piped = expanded;
                    }
                    _history.Append(piped);
                }
                return piped;
            }

            _history.ResetCursor();
            StringBuilder buffer = new StringBuilder();
            int caret = 0;
            int promptLeft;
            int promptTop;

            System.Console.Write(prompt);
            promptLeft = System.Console.CursorLeft;
            promptTop = System.Console.CursorTop;

            while (true)
            {
                ConsoleKeyInfo key = System.Console.ReadKey(intercept: true);

                if (key.Key == ConsoleKey.Enter)
                {
                    System.Console.WriteLine();
                    string line = buffer.ToString();
                    string expanded = _history.ExpandHistoryReferences(line);
                    if (!string.Equals(expanded, line, StringComparison.Ordinal))
                    {
                        System.Console.WriteLine("> " + expanded);
                        line = expanded;
                    }
                    _history.Append(line);
                    return line;
                }

                if (key.Key == ConsoleKey.Backspace)
                {
                    if (caret > 0)
                    {
                        buffer.Remove(caret - 1, 1);
                        caret--;
                        Redraw(buffer, caret, promptLeft, promptTop);
                    }
                    continue;
                }

                if (key.Key == ConsoleKey.Delete)
                {
                    if (caret < buffer.Length)
                    {
                        buffer.Remove(caret, 1);
                        Redraw(buffer, caret, promptLeft, promptTop);
                    }
                    continue;
                }

                if (key.Key == ConsoleKey.LeftArrow)
                {
                    if (caret > 0) { caret--; MoveCursor(caret, promptLeft, promptTop); }
                    continue;
                }

                if (key.Key == ConsoleKey.RightArrow)
                {
                    if (caret < buffer.Length) { caret++; MoveCursor(caret, promptLeft, promptTop); }
                    continue;
                }

                if (key.Key == ConsoleKey.Home)
                {
                    caret = 0;
                    MoveCursor(caret, promptLeft, promptTop);
                    continue;
                }

                if (key.Key == ConsoleKey.End)
                {
                    caret = buffer.Length;
                    MoveCursor(caret, promptLeft, promptTop);
                    continue;
                }

                if (key.Key == ConsoleKey.UpArrow)
                {
                    string up = _history.Up();
                    buffer.Clear();
                    buffer.Append(up);
                    caret = buffer.Length;
                    Redraw(buffer, caret, promptLeft, promptTop);
                    continue;
                }

                if (key.Key == ConsoleKey.DownArrow)
                {
                    string down = _history.Down();
                    buffer.Clear();
                    buffer.Append(down);
                    caret = buffer.Length;
                    Redraw(buffer, caret, promptLeft, promptTop);
                    continue;
                }

                if (key.Key == ConsoleKey.Tab)
                {
                    TryCompleteInPlace(buffer, ref caret, promptLeft, promptTop);
                    continue;
                }

                if (key.Key == ConsoleKey.Escape)
                {
                    buffer.Clear();
                    caret = 0;
                    Redraw(buffer, caret, promptLeft, promptTop);
                    continue;
                }

                if (key.KeyChar != '\0' && !char.IsControl(key.KeyChar))
                {
                    buffer.Insert(caret, key.KeyChar);
                    caret++;
                    Redraw(buffer, caret, promptLeft, promptTop);
                }
            }
        }

        private void TryCompleteInPlace(StringBuilder buffer, ref int caret, int promptLeft, int promptTop)
        {
            if (_completer == null) return;
            IReadOnlyList<CompletionItem> items = _completer(buffer.ToString(), caret);
            if (items == null || items.Count == 0) return;

            // Find the start of the partial token.
            int start = caret;
            while (start > 0 && !IsBreak(buffer[start - 1])) start--;
            int partialLen = caret - start;

            if (items.Count == 1)
            {
                ReplaceInPlace(buffer, ref caret, start, partialLen, items[0].Label);
                Redraw(buffer, caret, promptLeft, promptTop);
                return;
            }

            // Insert the common prefix across candidates.
            string prefix = LongestCommonPrefix(items);
            if (prefix.Length > partialLen)
            {
                ReplaceInPlace(buffer, ref caret, start, partialLen, prefix);
                Redraw(buffer, caret, promptLeft, promptTop);
                return;
            }

            // Print the list below and redraw the prompt.
            System.Console.WriteLine();
            for (int i = 0; i < items.Count; i++)
            {
                string detail = string.IsNullOrEmpty(items[i].Detail) ? string.Empty : "  -- " + items[i].Detail;
                System.Console.WriteLine("  " + items[i].Label + detail);
            }
            Redraw(buffer, caret, promptLeft, promptTop, forceRedrawPrompt: true);
        }

        private static void ReplaceInPlace(StringBuilder buffer, ref int caret, int start, int partialLen, string replacement)
        {
            buffer.Remove(start, partialLen);
            buffer.Insert(start, replacement);
            caret = start + replacement.Length;
        }

        private static string LongestCommonPrefix(IReadOnlyList<CompletionItem> items)
        {
            if (items.Count == 0) return string.Empty;
            string first = items[0].Label ?? string.Empty;
            int len = first.Length;
            for (int i = 1; i < items.Count; i++)
            {
                string s = items[i].Label ?? string.Empty;
                int k = 0;
                while (k < len && k < s.Length && char.ToLowerInvariant(first[k]) == char.ToLowerInvariant(s[k])) k++;
                len = k;
                if (len == 0) return string.Empty;
            }
            return first.Substring(0, len);
        }

        private static bool IsBreak(char c) => c == ' ' || c == '\t';

        private static void Redraw(StringBuilder buffer, int caret, int promptLeft, int promptTop, bool forceRedrawPrompt = false)
        {
            try
            {
                System.Console.SetCursorPosition(promptLeft, promptTop);
            }
            catch (System.IO.IOException) { return; }

            int width;
            try { width = System.Console.BufferWidth - promptLeft; }
            catch (System.IO.IOException) { width = 80; }
            if (width < 1) width = 1;

            string text = buffer.ToString();
            System.Console.Write(text);
            // Pad the rest of the line so deletions don't leave stale chars.
            int remaining = width - text.Length;
            if (remaining > 0)
            {
                System.Console.Write(new string(' ', remaining));
            }

            MoveCursor(caret, promptLeft, promptTop);
            _ = forceRedrawPrompt;    // reserved for future multi-line redraw
        }

        private static void MoveCursor(int caret, int promptLeft, int promptTop)
        {
            try
            {
                int width;
                try { width = System.Console.BufferWidth; }
                catch (System.IO.IOException) { width = 80; }
                int left = promptLeft + caret;
                int top = promptTop;
                if (left >= width)
                {
                    top += left / width;
                    left = left % width;
                }
                System.Console.SetCursorPosition(left, top);
            }
            catch (System.IO.IOException) { /* non-interactive */ }
            catch (ArgumentOutOfRangeException) { /* narrow terminal */ }
        }
    }
}
