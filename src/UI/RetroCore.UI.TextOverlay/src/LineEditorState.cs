//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;

namespace RetroCore.UI.TextOverlay
{
    /// <summary>
    /// Pure state machine for a single line editor. Hosts (System.Console,
    /// SDL3 overlay, Avalonia terminal pane) route their native input events
    /// through the methods below and then read <see cref="Text"/> /
    /// <see cref="Caret"/> to render.
    ///
    /// <para>No <see cref="System.Console"/> calls, no rendering, no I/O.
    /// Fully unit-testable.</para>
    ///
    /// <para>History is the host's concern — the host maintains its own
    /// history cursor and calls <see cref="ReplaceLine"/> to swap the buffer.</para>
    /// </summary>
    public sealed class LineEditorState
    {
        private readonly StringBuilder _buffer;
        private int _caret;

        /// <summary>Constructs an empty editor.</summary>
        public LineEditorState()
        {
            _buffer = new StringBuilder();
            _caret = 0;
        }

        /// <summary>Current buffer text.</summary>
        public string Text => _buffer.ToString();

        /// <summary>Zero-based caret position (0..<see cref="Length"/>).</summary>
        public int Caret => _caret;

        /// <summary>Buffer length in characters.</summary>
        public int Length => _buffer.Length;

        /// <summary>Insert a single printable character at the caret. Control chars should be routed through the specific methods (<see cref="Backspace"/>, <see cref="Submit"/>, …).</summary>
        /// <param name="c">Character to insert.</param>
        public void InsertChar(char c)
        {
            _buffer.Insert(_caret, c);
            _caret++;
        }

        /// <summary>Insert a string at the caret.</summary>
        /// <param name="s">String to insert. <see langword="null"/> is treated as empty.</param>
        public void InsertString(string s)
        {
            if (string.IsNullOrEmpty(s)) return;
            _buffer.Insert(_caret, s);
            _caret += s.Length;
        }

        /// <summary>Delete the character before the caret. No-op at column 0.</summary>
        public void Backspace()
        {
            if (_caret == 0) return;
            _buffer.Remove(_caret - 1, 1);
            _caret--;
        }

        /// <summary>Delete the character at the caret. No-op at end-of-line.</summary>
        public void Delete()
        {
            if (_caret >= _buffer.Length) return;
            _buffer.Remove(_caret, 1);
        }

        /// <summary>Move the caret one column left. No-op at column 0.</summary>
        public void MoveLeft()
        {
            if (_caret > 0) _caret--;
        }

        /// <summary>Move the caret one column right. No-op at end-of-line.</summary>
        public void MoveRight()
        {
            if (_caret < _buffer.Length) _caret++;
        }

        /// <summary>Move the caret to column 0.</summary>
        public void Home() { _caret = 0; }

        /// <summary>Move the caret to end-of-line.</summary>
        public void End() { _caret = _buffer.Length; }

        /// <summary>Clear the buffer and reset the caret.</summary>
        public void Clear()
        {
            _buffer.Clear();
            _caret = 0;
        }

        /// <summary>
        /// Replace the entire buffer with <paramref name="text"/> and move the
        /// caret to end-of-line. Used by history navigation (up/down arrows).
        /// </summary>
        /// <param name="text">Replacement text. <see langword="null"/> is treated as empty.</param>
        public void ReplaceLine(string? text)
        {
            _buffer.Clear();
            if (!string.IsNullOrEmpty(text)) _buffer.Append(text);
            _caret = _buffer.Length;
        }

        /// <summary>
        /// Return the buffer content and reset the state. Host calls this
        /// when Enter is pressed.
        /// </summary>
        /// <returns>The text that was in the buffer.</returns>
        public string Submit()
        {
            string text = _buffer.ToString();
            Clear();
            return text;
        }

        /// <summary>
        /// Attempt to complete the partial token under the caret. When the
        /// <paramref name="completer"/> returns exactly one candidate, or a
        /// set of candidates that share a longer common prefix than what's
        /// already typed, the editor is updated in place. When the candidates
        /// diverge at the current position, the list is returned so the host
        /// can display it.
        /// </summary>
        /// <param name="completer">Completion provider.</param>
        /// <returns>A <see cref="CompletionAction"/> describing what changed and what to render.</returns>
        public CompletionAction TryComplete(OverlayCompleter completer)
        {
            if (completer == null) throw new ArgumentNullException(nameof(completer));
            IReadOnlyList<string> items = completer(_buffer.ToString(), _caret);
            if (items == null || items.Count == 0) return CompletionAction.NoneResult;

            // Find the start of the partial token under the caret.
            int start = _caret;
            while (start > 0 && !IsBreak(_buffer[start - 1])) start--;
            int partialLen = _caret - start;

            if (items.Count == 1)
            {
                ReplaceInPlace(start, partialLen, items[0]);
                return CompletionAction.Replaced(items);
            }

            string prefix = LongestCommonPrefix(items);
            if (prefix.Length > partialLen)
            {
                ReplaceInPlace(start, partialLen, prefix);
                return CompletionAction.Replaced(items);
            }

            // Candidates diverge at the current partial — host should render the list.
            return CompletionAction.ShowList(items);
        }

        private void ReplaceInPlace(int start, int partialLen, string replacement)
        {
            _buffer.Remove(start, partialLen);
            _buffer.Insert(start, replacement);
            _caret = start + replacement.Length;
        }

        private static bool IsBreak(char c) => c == ' ' || c == '\t';

        private static string LongestCommonPrefix(IReadOnlyList<string> items)
        {
            if (items.Count == 0) return string.Empty;
            string first = items[0] ?? string.Empty;
            int len = first.Length;
            for (int i = 1; i < items.Count; i++)
            {
                string s = items[i] ?? string.Empty;
                int k = 0;
                while (k < len && k < s.Length && char.ToLowerInvariant(first[k]) == char.ToLowerInvariant(s[k])) k++;
                len = k;
                if (len == 0) return string.Empty;
            }
            return first.Substring(0, len);
        }
    }
}
