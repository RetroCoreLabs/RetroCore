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
    /// Fixed-capacity ring buffer of <see cref="ScrollbackLine"/>. Append is
    /// O(1); oldest lines fall off the back when the buffer is full.
    /// Iteration is in append order (oldest first) — the renderer typically
    /// draws the tail.
    /// </summary>
    /// <remarks>
    /// Safe to use from several threads: every member takes one lock. A program that runs its machine
    /// on its own thread writes here from that thread (machine messages), from the MCP thread and from
    /// the window thread at once, and the window reads it while drawing. A reader that walks the lines
    /// one by one should take them with <see cref="CopyTail"/>, which copies under one lock, because
    /// another thread's <see cref="Clear"/> can shrink <see cref="Count"/> between two separate calls.
    /// </remarks>
    public sealed class ScrollbackBuffer
    {
        private readonly object _lock = new object();
        private readonly ScrollbackLine[] _ring;
        private int _head;       // next slot to write into
        private int _count;      // number of valid entries (0..Capacity)
        private long _appended;  // lines appended since the buffer was made; never goes back, not even on Clear

        /// <summary>Constructs an empty buffer of the given capacity.</summary>
        /// <param name="capacity">Maximum number of lines retained. Must be at least 1.</param>
        public ScrollbackBuffer(int capacity)
        {
            if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity), "capacity must be >= 1");
            _ring = new ScrollbackLine[capacity];
            _head = 0;
            _count = 0;
        }

        /// <summary>Maximum retained lines.</summary>
        public int Capacity => _ring.Length;

        /// <summary>Number of lines currently buffered (0..<see cref="Capacity"/>).</summary>
        public int Count
        {
            get { lock (_lock) { return _count; } }
        }

        /// <summary>
        /// Append a line. When the buffer is full, the oldest line is
        /// silently dropped.
        /// </summary>
        /// <param name="line">The line to append.</param>
        public void Append(ScrollbackLine line)
        {
            lock (_lock)
            {
                _ring[_head] = line;
                _head = (_head + 1) % _ring.Length;
                if (_count < _ring.Length) _count++;
                _appended++;
            }
        }

        /// <summary>Convenience overload that wraps text in a line of the given kind.</summary>
        /// <param name="text">Line text.</param>
        /// <param name="kind">Classification tag.</param>
        public void Append(string text, ScrollbackLineKind kind) => Append(new ScrollbackLine(text, kind));

        /// <summary>
        /// Read the line at logical index <paramref name="i"/> (0 = oldest).
        /// Throws on out-of-range to make off-by-one bugs loud.
        /// </summary>
        /// <param name="i">Zero-based index from the oldest retained line.</param>
        public ScrollbackLine this[int i]
        {
            get
            {
                lock (_lock)
                {
                    return LineAt(i);
                }
            }
        }

        /// <summary>
        /// Copy the tail (most recent <paramref name="count"/> lines) into
        /// <paramref name="destination"/>, starting at <paramref name="destinationOffset"/>.
        /// Returns the number of entries actually copied (at most <paramref name="count"/>
        /// when the buffer has fewer lines than requested). Written in
        /// oldest-to-newest order.
        /// </summary>
        /// <param name="count">Number of lines from the tail to copy.</param>
        /// <param name="destination">Destination array.</param>
        /// <param name="destinationOffset">Starting offset within <paramref name="destination"/>.</param>
        /// <returns>Number of lines actually copied.</returns>
        public int CopyTail(int count, ScrollbackLine[] destination, int destinationOffset)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
            if (destinationOffset < 0) throw new ArgumentOutOfRangeException(nameof(destinationOffset));
            lock (_lock)
            {
                int take = count < _count ? count : _count;
                int start = _count - take;
                for (int i = 0; i < take; i++)
                {
                    destination[destinationOffset + i] = LineAt(start + i);
                }
                return take;
            }
        }

        /// <summary>
        /// Changes a line already in the buffer, counted from the end.
        /// </summary>
        /// <remarks>
        /// Used by a script menu in the command line, which draws its lines again in place when its
        /// highlight moves. The count of lines appended does not change, so a reader that follows
        /// new lines (CopySince) does not see the change.
        /// </remarks>
        /// <param name="linesFromEnd">
        /// Which line: 0 is the last.
        /// </param>
        /// <param name="line">
        /// The line's new content.
        /// </param>
        /// <returns>
        /// True when the line was there; false when the buffer holds fewer lines.
        /// </returns>
        public bool ReplaceFromEnd(int linesFromEnd, ScrollbackLine line)
        {
            lock (_lock)
            {
                if (linesFromEnd < 0 || linesFromEnd >= _count) return false;
                int slot = (_head - 1 - linesFromEnd + _ring.Length) % _ring.Length;
                _ring[slot] = line;
                return true;
            }
        }

        /// <summary>
        /// Gets how many lines were appended since the buffer was made. It only grows (also across
        /// <see cref="Clear"/>), so a reader can tell which lines are new since it last looked.
        /// </summary>
        public long TotalAppended
        {
            get { lock (_lock) { return _appended; } }
        }

        /// <summary>
        /// Copies the lines appended after a reader last looked, oldest first, under one lock.
        /// </summary>
        /// <remarks>
        /// Lines that already fell off the back of the buffer, or that <see cref="Clear"/> dropped,
        /// are not there to copy; the reader gets the ones still held. A destination smaller than
        /// the new lines gets the newest that fit.
        /// </remarks>
        /// <param name="seen">
        /// <see cref="TotalAppended"/> as it was when the reader last looked (0 the first time).
        /// </param>
        /// <param name="destination">
        /// Where the lines go, from index 0.
        /// </param>
        /// <param name="total">
        /// <see cref="TotalAppended"/> now: what to pass as <paramref name="seen"/> next time.
        /// </param>
        /// <returns>
        /// The number of lines copied.
        /// </returns>
        public int CopySince(long seen, ScrollbackLine[] destination, out long total)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            lock (_lock)
            {
                total = _appended;
                long fresh = _appended - seen;
                if (fresh <= 0) return 0;
                int take = fresh < _count ? (int)fresh : _count;
                if (take > destination.Length) take = destination.Length;
                int start = _count - take;
                for (int i = 0; i < take; i++)
                {
                    destination[i] = LineAt(start + i);
                }
                return take;
            }
        }

        /// <summary>Drop every retained line.</summary>
        public void Clear()
        {
            lock (_lock)
            {
                _head = 0;
                _count = 0;
                // Leave the slot objects — they'll be overwritten on next Append.
            }
        }

        /// <summary>
        /// Reads the line at logical index <paramref name="i"/>; the caller holds the lock.
        /// </summary>
        /// <param name="i">
        /// Zero-based index from the oldest retained line.
        /// </param>
        /// <returns>
        /// The line.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="i"/> is not a retained line.
        /// </exception>
        private ScrollbackLine LineAt(int i)
        {
            if (i < 0 || i >= _count) throw new ArgumentOutOfRangeException(nameof(i));
            int tail = (_head - _count + _ring.Length) % _ring.Length;
            int idx = (tail + i) % _ring.Length;
            return _ring[idx];
        }
    }
}
