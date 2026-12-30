//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Commands.History
{
    /// <summary>
    /// The command lines a person typed in this program, oldest first, each with a number.
    /// </summary>
    /// <remarks>
    /// Every program keeps the lines for its Up key in its own input box. This one is for the
    /// <c>history</c> command, which must see the same lines in every program. The oldest line goes when
    /// the store is full; the others keep their numbers. A line may be added on one thread while the
    /// command reads on another.
    /// </remarks>
    public sealed class TypedCommandHistory
    {
        /// <summary>
        /// How many lines are kept.
        /// </summary>
        public const int Capacity = 500;

        private readonly string[] _lines = new string[Capacity];
        private readonly object _lock = new object();
        private long _added;

        /// <summary>
        /// Adds a typed line. An empty line is not kept, and neither is a line equal to the one before it.
        /// </summary>
        /// <param name="line">
        /// The line as it was typed.
        /// </param>
        public void Add(string line)
        {
            ArgumentNullException.ThrowIfNull(line);
            string text = line.Trim();
            if (text.Length == 0) return;
            lock (_lock)
            {
                if (_added > 0 && string.Equals(_lines[(_added - 1) % Capacity], text, StringComparison.Ordinal)) return;
                _lines[_added % Capacity] = text;
                _added++;
            }
        }

        /// <summary>
        /// Copies the lines that are kept.
        /// </summary>
        /// <param name="firstNumber">
        /// The number of the first line in the result; the first line typed in the program is number 1.
        /// </param>
        /// <returns>
        /// The lines, oldest first.
        /// </returns>
        public string[] Copy(out long firstNumber)
        {
            lock (_lock)
            {
                int count = (int)Math.Min(_added, Capacity);
                long first = _added - count;
                string[] copy = new string[count];
                for (int i = 0; i < count; i++) copy[i] = _lines[(first + i) % Capacity];
                firstNumber = first + 1;
                return copy;
            }
        }
    }
}
