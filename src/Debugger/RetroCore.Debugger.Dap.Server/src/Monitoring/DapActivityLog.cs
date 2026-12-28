//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;

namespace RetroCore.Debugger.Dap.Server.Monitoring
{
    /// <summary>What a line of the <see cref="DapActivityLog"/> is about.</summary>
    public enum DapActivityDirection
    {
        /// <summary>A request came in.</summary>
        Request,

        /// <summary>An answer went out.</summary>
        Response,

        /// <summary>An event went out, or something happened at the server (a client came or went).</summary>
        Event,
    }

    /// <summary>One line of the <see cref="DapActivityLog"/>.</summary>
    public sealed class DapActivityEntry
    {
        /// <summary>Makes one line.</summary>
        /// <param name="timestampUtc">When (UTC, the host's clock).</param>
        /// <param name="direction">Request, answer or event.</param>
        /// <param name="command">The request's or event's name.</param>
        /// <param name="success">For an answer: whether the request went well.</param>
        /// <param name="durationMs">For an answer: the time the request took, in whole milliseconds.</param>
        /// <param name="detail">More text, or empty.</param>
        public DapActivityEntry(DateTime timestampUtc, DapActivityDirection direction, string command, bool success, int durationMs, string? detail)
        {
            TimestampUtc = timestampUtc;
            Direction = direction;
            Command = command ?? string.Empty;
            Success = success;
            DurationMs = durationMs;
            Detail = detail ?? string.Empty;
        }

        /// <summary>When (UTC, the host's clock).</summary>
        public DateTime TimestampUtc { get; }

        /// <summary>Request, answer or event.</summary>
        public DapActivityDirection Direction { get; }

        /// <summary>The request's or event's name.</summary>
        public string Command { get; }

        /// <summary>For an answer: whether the request went well.</summary>
        public bool Success { get; }

        /// <summary>For an answer: the time the request took, in whole milliseconds.</summary>
        public int DurationMs { get; }

        /// <summary>More text, or empty.</summary>
        public string Detail { get; }

        /// <summary>
        /// The line as one row of text: the local time of day, an arrow for the direction, the
        /// name, and for an answer OK or FAIL and the time it took.
        /// </summary>
        /// <returns>The row.</returns>
        public string FormatCompact()
        {
            string time = TimestampUtc.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);
            switch (Direction)
            {
                case DapActivityDirection.Request:
                    return $"{time}  \u2192 {Command,-30} {Detail}";
                case DapActivityDirection.Response:
                    string status = Success ? "OK" : "FAIL";
                    string dur = DurationMs > 0 ? DurationMs.ToString(CultureInfo.InvariantCulture) + "ms" : "";
                    return $"{time}  \u2190 {Command,-30} {status,-4} {dur,5}  {Detail}";
                default:
                    return $"{time}  \u2606 {Command,-30} {Detail}";
            }
        }
    }

    /// <summary>Told about each new line of a <see cref="DapActivityLog"/>.</summary>
    /// <param name="entry">The new line.</param>
    public delegate void DapActivityHandler(DapActivityEntry entry);

    /// <summary>
    /// A running log of what the debugger server does: requests in, answers out, events out,
    /// clients coming and going. It keeps the newest lines; when it is full the oldest goes.
    /// </summary>
    /// <remarks>Safe to use from several threads.</remarks>
    public sealed class DapActivityLog
    {
        /// <summary>How many lines a session keeps.</summary>
        public const int DefaultCapacity = 500;

        private readonly DapActivityEntry[] _entries;
        private readonly object _lock = new object();
        private int _head;
        private int _count;

        /// <summary>Raised for each new line, on the thread that added it.</summary>
        public event DapActivityHandler? EntryAdded;

        /// <summary>Makes an empty log.</summary>
        /// <param name="capacity">How many lines it keeps.</param>
        public DapActivityLog(int capacity = DefaultCapacity)
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            _entries = new DapActivityEntry[capacity];
        }

        /// <summary>How many lines it keeps.</summary>
        public int Capacity => _entries.Length;

        /// <summary>How many lines it holds.</summary>
        public int Count { get { lock (_lock) { return _count; } } }

        /// <summary>Adds a line.</summary>
        /// <param name="entry">The line.</param>
        public void Add(DapActivityEntry entry)
        {
            if (entry == null) return;
            lock (_lock)
            {
                _entries[_head] = entry;
                _head = (_head + 1) % _entries.Length;
                if (_count < _entries.Length) _count++;
            }
            EntryAdded?.Invoke(entry);
        }

        /// <summary>Notes a request that came in.</summary>
        /// <param name="command">The request's name.</param>
        /// <param name="detail">More text, or null.</param>
        public void AddRequest(string command, string? detail = null)
        {
            Add(new DapActivityEntry(DateTime.UtcNow, DapActivityDirection.Request, command, false, 0, detail));
        }

        /// <summary>Notes an answer that went out.</summary>
        /// <param name="command">The request's name.</param>
        /// <param name="success">Whether the request went well.</param>
        /// <param name="durationMs">The time it took, in whole milliseconds.</param>
        /// <param name="detail">More text (the answer's message), or null.</param>
        public void AddResponse(string command, bool success, int durationMs = 0, string? detail = null)
        {
            Add(new DapActivityEntry(DateTime.UtcNow, DapActivityDirection.Response, command, success, durationMs, detail));
        }

        /// <summary>Notes an event that went out, or something that happened at the server.</summary>
        /// <param name="eventName">The event's name.</param>
        /// <param name="detail">More text, or null.</param>
        public void AddEvent(string eventName, string? detail = null)
        {
            Add(new DapActivityEntry(DateTime.UtcNow, DapActivityDirection.Event, eventName, false, 0, detail));
        }

        /// <summary>A copy of the lines held, oldest first.</summary>
        /// <returns>The lines.</returns>
        public DapActivityEntry[] GetSnapshot()
        {
            lock (_lock)
            {
                DapActivityEntry[] result = new DapActivityEntry[_count];
                int start = (_head - _count + _entries.Length) % _entries.Length;
                for (int i = 0; i < _count; i++)
                {
                    result[i] = _entries[(start + i) % _entries.Length];
                }
                return result;
            }
        }

        /// <summary>Empties the log.</summary>
        public void Clear()
        {
            lock (_lock)
            {
                Array.Clear(_entries);
                _head = 0;
                _count = 0;
            }
        }
    }
}
