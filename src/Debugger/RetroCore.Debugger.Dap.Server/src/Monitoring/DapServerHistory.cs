//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Debugger.Dap.Protocol.Messages;

namespace RetroCore.Debugger.Dap.Server.Monitoring
{
    /// <summary>What kind of message a line of the <see cref="DapServerHistory"/> is.</summary>
    public enum DapServerHistoryKind
    {
        /// <summary>A request that came in from a client.</summary>
        Request,

        /// <summary>The answer that went back to the client.</summary>
        Response,

        /// <summary>An event the server sent to its clients.</summary>
        Event,
    }

    /// <summary>
    /// One line of the <see cref="DapServerHistory"/>: a request, its answer, or an event.
    /// </summary>
    public sealed class DapServerHistoryEntry
    {
        /// <summary>Makes one line.</summary>
        /// <param name="timestampUtc">When it was noted (UTC, the host's clock).</param>
        /// <param name="kind">Request, answer or event.</param>
        /// <param name="command">The request's name, or the event's name.</param>
        /// <param name="message">The message itself, so a viewer can show all of it.</param>
        /// <param name="requestSeq">The request's number (a request and its answer carry the same), or null for an event.</param>
        /// <param name="success">For an answer: whether the request went well. Null otherwise.</param>
        /// <param name="errorMessage">For an answer that did not go well: its message. Null otherwise.</param>
        /// <param name="durationMs">For an answer: the time from the request coming in to the answer being ready, in milliseconds. Null otherwise.</param>
        public DapServerHistoryEntry(DateTime timestampUtc, DapServerHistoryKind kind, string command, DapMessage message,
            int? requestSeq, bool? success, string? errorMessage, double? durationMs)
        {
            TimestampUtc = timestampUtc;
            Kind = kind;
            Command = command ?? string.Empty;
            Message = message;
            RequestSeq = requestSeq;
            Success = success;
            ErrorMessage = errorMessage;
            DurationMs = durationMs;
        }

        /// <summary>When it was noted (UTC, the host's clock).</summary>
        public DateTime TimestampUtc { get; }

        /// <summary>Request, answer or event.</summary>
        public DapServerHistoryKind Kind { get; }

        /// <summary>The request's name, or the event's name.</summary>
        public string Command { get; }

        /// <summary>The message itself.</summary>
        public DapMessage Message { get; }

        /// <summary>The request's number; a request and its answer carry the same. Null for an event.</summary>
        public int? RequestSeq { get; }

        /// <summary>For an answer: whether the request went well.</summary>
        public bool? Success { get; }

        /// <summary>For an answer that did not go well: its message.</summary>
        public string? ErrorMessage { get; }

        /// <summary>For an answer: the time the request took, in milliseconds.</summary>
        public double? DurationMs { get; }
    }

    /// <summary>The sums over what the <see cref="DapServerHistory"/> holds right now.</summary>
    public sealed class DapServerHistoryStats
    {
        /// <summary>Lines held.</summary>
        public int TotalEntries { get; set; }

        /// <summary>Requests among them.</summary>
        public int RequestCount { get; set; }

        /// <summary>Answers among them.</summary>
        public int ResponseCount { get; set; }

        /// <summary>Events among them.</summary>
        public int EventCount { get; set; }

        /// <summary>Answers that went well.</summary>
        public int SuccessfulResponses { get; set; }

        /// <summary>Answers that did not.</summary>
        public int FailedResponses { get; set; }

        /// <summary>Time of the oldest line held, or null when there is none.</summary>
        public DateTime? FirstEntryUtc { get; set; }

        /// <summary>Time of the newest line held, or null when there is none.</summary>
        public DateTime? LastEntryUtc { get; set; }

        /// <summary>The mean time of the answers held, in milliseconds; 0 when there is none.</summary>
        public double AverageResponseTimeMs { get; set; }
    }

    /// <summary>
    /// The last requests, answers and events of a debugger session, newest last. When it is
    /// full the oldest line goes. A request and its answer are two lines.
    /// </summary>
    /// <remarks>Safe to use from several threads.</remarks>
    public sealed class DapServerHistory
    {
        /// <summary>How many lines a session keeps.</summary>
        public const int DefaultCapacity = 100;

        private readonly DapServerHistoryEntry[] _buffer;
        private readonly object _lock = new object();
        private int _head;
        private int _count;

        /// <summary>Makes an empty history.</summary>
        /// <param name="capacity">How many lines it keeps.</param>
        public DapServerHistory(int capacity = DefaultCapacity)
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            _buffer = new DapServerHistoryEntry[capacity];
        }

        /// <summary>How many lines it keeps.</summary>
        public int Capacity => _buffer.Length;

        /// <summary>How many lines it holds.</summary>
        public int Count { get { lock (_lock) { return _count; } } }

        /// <summary>Notes a request that came in.</summary>
        /// <param name="request">The request.</param>
        public void AddRequest(DapRequest request)
        {
            if (request == null) return;
            Add(new DapServerHistoryEntry(DateTime.UtcNow, DapServerHistoryKind.Request, request.Command, request,
                request.Seq, null, null, null));
        }

        /// <summary>Notes the answer to a request.</summary>
        /// <param name="response">The answer.</param>
        /// <param name="durationMs">The time from the request coming in to the answer being ready, in milliseconds.</param>
        public void AddResponse(DapResponse response, double durationMs)
        {
            if (response == null) return;
            Add(new DapServerHistoryEntry(DateTime.UtcNow, DapServerHistoryKind.Response, response.Command, response,
                response.RequestSeq, response.Success, response.Success ? null : response.Message, durationMs));
        }

        /// <summary>Notes an event the server sent.</summary>
        /// <param name="evt">The event.</param>
        public void AddEvent(DapEvent evt)
        {
            if (evt == null) return;
            Add(new DapServerHistoryEntry(DateTime.UtcNow, DapServerHistoryKind.Event, evt.Event, evt,
                null, null, null, null));
        }

        private void Add(DapServerHistoryEntry entry)
        {
            lock (_lock)
            {
                _buffer[_head] = entry;
                _head = (_head + 1) % _buffer.Length;
                if (_count < _buffer.Length) _count++;
            }
        }

        /// <summary>A copy of the lines held, oldest first.</summary>
        /// <returns>The lines.</returns>
        public DapServerHistoryEntry[] Snapshot()
        {
            lock (_lock)
            {
                DapServerHistoryEntry[] result = new DapServerHistoryEntry[_count];
                int start = (_head - _count + _buffer.Length) % _buffer.Length;
                for (int i = 0; i < _count; i++)
                {
                    result[i] = _buffer[(start + i) % _buffer.Length];
                }
                return result;
            }
        }

        /// <summary>Empties the history.</summary>
        public void Clear()
        {
            lock (_lock)
            {
                Array.Clear(_buffer);
                _head = 0;
                _count = 0;
            }
        }

        /// <summary>The sums over the lines held right now.</summary>
        /// <returns>The sums.</returns>
        public DapServerHistoryStats GetStats()
        {
            DapServerHistoryEntry[] lines = Snapshot();
            DapServerHistoryStats stats = new DapServerHistoryStats { TotalEntries = lines.Length };
            if (lines.Length == 0) return stats;

            double timeSum = 0;
            int timed = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                DapServerHistoryEntry line = lines[i];
                if (line.Kind == DapServerHistoryKind.Request) stats.RequestCount++;
                else if (line.Kind == DapServerHistoryKind.Event) stats.EventCount++;
                else
                {
                    stats.ResponseCount++;
                    if (line.Success == true) stats.SuccessfulResponses++; else stats.FailedResponses++;
                    if (line.DurationMs.HasValue) { timeSum += line.DurationMs.Value; timed++; }
                }
            }
            stats.FirstEntryUtc = lines[0].TimestampUtc;
            stats.LastEntryUtc = lines[lines.Length - 1].TimestampUtc;
            stats.AverageResponseTimeMs = timed > 0 ? timeSum / timed : 0;
            return stats;
        }
    }
}
