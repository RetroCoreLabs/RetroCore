//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.UI.TextOverlay
{
    /// <summary>
    /// Fixed-size ring buffer of previously-submitted command lines, with
    /// up/down navigation. Pure C# — no rendering, no input events. Overlay
    /// hosts (<c>Sdl3OverlayState</c> today, Avalonia terminal panes later)
    /// own one of these and drive it from the line-editor Enter path.
    /// </summary>
    /// <remarks>
    /// Navigation semantics match most terminals: <see cref="Up"/> walks
    /// toward older entries, <see cref="Down"/> toward newer; when the
    /// cursor is at the prompt (past the newest entry), <see cref="Down"/>
    /// returns <see cref="string.Empty"/> so the host clears the editor
    /// line.
    /// </remarks>
    public sealed class CommandHistoryBuffer
    {
        private readonly string[] _ring;
        private int _count;
        private int _head;     // index where the next entry will be written
        private int _cursor;   // navigation cursor; equals _count when at the prompt

        /// <summary>Construct a history buffer with the given capacity.</summary>
        /// <param name="capacity">Maximum entries retained (older entries are dropped).</param>
        public CommandHistoryBuffer(int capacity = 200)
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            _ring = new string[capacity];
            _count = 0;
            _head = 0;
            _cursor = 0;
        }

        /// <summary>Entries currently retained.</summary>
        public int Count => _count;

        /// <summary>Capacity of the ring.</summary>
        public int Capacity => _ring.Length;

        /// <summary>
        /// Append a line. Ignores empty / whitespace-only input and
        /// consecutive duplicates. Resets the navigation cursor to the
        /// prompt so the next <see cref="Up"/> walks back from the newest
        /// entry.
        /// </summary>
        /// <param name="line">The line to append.</param>
        public void Append(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            if (_count > 0 && string.Equals(Peek(_count - 1), line, StringComparison.Ordinal)) return;

            _ring[_head] = line;
            _head = (_head + 1) % _ring.Length;
            if (_count < _ring.Length) _count++;
            _cursor = _count;
        }

        /// <summary>Reset the navigation cursor to the prompt position.</summary>
        public void ResetCursor() => _cursor = _count;

        /// <summary>
        /// Move the cursor toward older entries and return the entry there.
        /// At the top of history this clamps and returns the oldest entry
        /// again. Returns <see cref="string.Empty"/> when the buffer is
        /// empty.
        /// </summary>
        public string Up()
        {
            if (_count == 0) return string.Empty;
            if (_cursor > 0) _cursor--;
            return Peek(_cursor);
        }

        /// <summary>
        /// Move the cursor toward newer entries and return the entry there.
        /// Returns <see cref="string.Empty"/> when the cursor has walked
        /// past the newest entry back to the prompt position (so the host
        /// clears the editor line).
        /// </summary>
        public string Down()
        {
            if (_count == 0) return string.Empty;
            if (_cursor < _count) _cursor++;
            if (_cursor >= _count) return string.Empty;
            return Peek(_cursor);
        }

        /// <summary>Get the <paramref name="index"/>th entry (0 = oldest).</summary>
        /// <param name="index">Zero-based index from the oldest retained entry.</param>
        public string Peek(int index)
        {
            if ((uint)index >= (uint)_count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }
            int start = _count < _ring.Length ? 0 : _head;
            return _ring[(start + index) % _ring.Length];
        }
    }
}
