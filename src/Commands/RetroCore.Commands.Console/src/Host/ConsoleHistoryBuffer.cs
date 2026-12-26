//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Commands.Console.Host
{
    /// <summary>
    /// Fixed-size ring buffer of previously-entered command lines. Supports
    /// up/down navigation and <c>!!</c>/<c>!n</c>/<c>!prefix</c> recall.
    /// </summary>
    public sealed class ConsoleHistoryBuffer
    {
        private readonly string[] _ring;
        private int _count;
        private int _head;     // index where the next entry will be written
        private int _cursor;   // navigation cursor; equals <see cref="_count"/> when at the prompt

        /// <summary>Construct a history buffer with the given capacity.</summary>
        /// <param name="capacity">Maximum entries retained (older entries are dropped).</param>
        public ConsoleHistoryBuffer(int capacity = 200)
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

        /// <summary>Append a line. Ignores empty input and consecutive duplicates.</summary>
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

        /// <summary>Reset navigation cursor to the end (fresh prompt).</summary>
        public void ResetCursor() => _cursor = _count;

        /// <summary>Move the cursor up (older); return the entry there or empty at the top.</summary>
        public string Up()
        {
            if (_count == 0) return string.Empty;
            if (_cursor > 0) _cursor--;
            return Peek(_cursor);
        }

        /// <summary>Move the cursor down (newer); return the entry there or empty at the prompt.</summary>
        public string Down()
        {
            if (_count == 0) return string.Empty;
            if (_cursor < _count) _cursor++;
            if (_cursor >= _count) return string.Empty;
            return Peek(_cursor);
        }

        /// <summary>Get the <paramref name="index"/>th entry (0 = oldest).</summary>
        /// <param name="index">Entry index (0..<see cref="Count"/>-1).</param>
        public string Peek(int index)
        {
            if ((uint)index >= (uint)_count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }
            int start = _count < _ring.Length ? 0 : _head;
            return _ring[(start + index) % _ring.Length];
        }

        /// <summary>
        /// Expand shell-style history references: <c>!!</c> (last), <c>!n</c>
        /// (1-based index), <c>!prefix</c> (most recent with that prefix).
        /// Returns the input unchanged when no history pattern matches.
        /// </summary>
        /// <param name="line">The line to expand.</param>
        public string ExpandHistoryReferences(string line)
        {
            if (string.IsNullOrEmpty(line) || line[0] != '!') return line;
            if (_count == 0) return line;

            if (line == "!!") return Peek(_count - 1);

            // !n → index (1-based)
            if (line.Length > 1 && char.IsDigit(line[1]))
            {
                if (int.TryParse(line.Substring(1), out int n) && n >= 1 && n <= _count)
                {
                    return Peek(n - 1);
                }
            }

            // !prefix → most-recent with that prefix
            string prefix = line.Substring(1);
            for (int i = _count - 1; i >= 0; i--)
            {
                string entry = Peek(i);
                if (entry.StartsWith(prefix, StringComparison.Ordinal)) return entry;
            }
            return line;
        }
    }
}
