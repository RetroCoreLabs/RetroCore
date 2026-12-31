//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections;
using System.Collections.Generic;

namespace RetroCore.CPU.Microcode.ND500UC
{
    /// <summary>
    /// A row of a trace: the numbers, and the text they make.
    /// </summary>
    internal interface ITraceRow
    {
        /// <summary>
        /// Makes the text of the row.
        /// </summary>
        /// <returns>
        /// The text.
        /// </returns>
        string Text();
    }

    /// <summary>
    /// The last rows of a trace. The engine writes numbers into it, and the text is made when somebody reads a row.
    /// </summary>
    /// <typeparam name="T">
    /// The row.
    /// </typeparam>
    internal sealed class TraceRing<T> : IReadOnlyList<string>
        where T : struct, ITraceRow
    {
        private T[] _rows;
        private int _next;          // where the next row goes
        private int _count;

        /// <summary>
        /// Makes an empty trace.
        /// </summary>
        /// <param name="capacity">
        /// How many rows it keeps.
        /// </param>
        internal TraceRing(int capacity)
        {
            _rows = new T[capacity];
        }

        /// <summary>
        /// How many rows it holds now.
        /// </summary>
        public int Count => _count;

        /// <summary>
        /// The text of a row.
        /// </summary>
        /// <param name="index">
        /// The row, 0 for the oldest.
        /// </param>
        /// <returns>
        /// The text.
        /// </returns>
        public string this[int index]
        {
            get
            {
                ArgumentOutOfRangeException.ThrowIfNegative(index);
                ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _count);
                int at = _next - _count + index;
                return _rows[at < 0 ? at + _rows.Length : at].Text();
            }
        }

        /// <summary>
        /// The place for one more row. The oldest row goes when the trace is full.
        /// </summary>
        /// <returns>
        /// The place. What an earlier row left there is still in it, so the caller fills it whole.
        /// </returns>
        internal ref T Next()
        {
            int at = _next;
            _next = at + 1 == _rows.Length ? 0 : at + 1;
            if (_count < _rows.Length)
            {
                _count++;
            }

            return ref _rows[at];
        }

        /// <summary>
        /// Makes room for more rows when the trace is full, so that <see cref="Next"/> drops none.
        /// </summary>
        internal void KeepAll()
        {
            if (_count < _rows.Length)
            {
                return;
            }

            // Full: the oldest row is at _next.
            T[] rows = new T[_rows.Length * 2];
            Array.Copy(_rows, _next, rows, 0, _rows.Length - _next);
            Array.Copy(_rows, 0, rows, _rows.Length - _next, _next);
            _rows = rows;
            _next = _count;
        }

        /// <summary>
        /// Drops all rows.
        /// </summary>
        internal void Clear()
        {
            _next = 0;
            _count = 0;
        }

        /// <summary>
        /// The texts, oldest first.
        /// </summary>
        /// <returns>
        /// The texts.
        /// </returns>
        public IEnumerator<string> GetEnumerator()
        {
            for (int i = 0; i < _count; i++)
            {
                yield return this[i];
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
