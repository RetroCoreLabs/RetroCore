//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Hosting.Abstractions;
using EmuLogger = RetroCore.Common.Logger;

namespace RetroCore.Hosting.Machines.Logging
{
    /// <summary>
    /// The one implementation of <see cref="ILogBridge"/>: adapts the purpose-built static
    /// <see cref="EmuLogger"/> into a subscribable stream any UI can render.
    ///
    /// <para>Until this existed <see cref="ILogBridge"/> was a contract with nothing behind it, so
    /// every surface that wanted log output had to hand-wire the static events itself — and none
    /// did. That is why a required ROM going missing produced an <c>Error</c> line that nobody
    /// ever saw.</para>
    ///
    /// <para>It keeps a ring of the most recent entries so a log window opened AFTER a machine
    /// booted still shows what happened during that boot. Without the ring the interesting lines —
    /// which are nearly always the startup ones — would already be gone by the time the user
    /// thinks to look.</para>
    /// </summary>
    /// <remarks>
    /// <para><b>Two global side effects, both undone on the last unsubscribe.</b> The static logger
    /// has one destination and one level for the whole process. To receive anything at all the
    /// bridge must turn on the <c>LogDestination.Event</c> destination and widen the level far
    /// enough for the caller's minimum to survive the source-side filter. The other destinations
    /// (console, file, NATS) stay as they are, so file and NATS logging keep running while a log
    /// window is open. Whether Event was already on, and the previous level, are captured on the
    /// FIRST subscribe and put back when the last subscriber leaves.</para>
    /// <para>Thread-safe: the logger fires on whichever thread logged, usually the emulation
    /// thread. The ring is guarded, and <see cref="OnEntry"/> is raised on that same thread — a UI
    /// subscriber must marshal to its own thread before touching widgets.</para>
    /// </remarks>
    public sealed class LoggerLogBridge : ILogBridge, IDisposable
    {
        /// <summary>How many recent entries the history ring holds.</summary>
        public const int DefaultCapacity = 10000;

        private readonly object _gate = new object();
        private readonly LogRingEntry[] _ring;

        // Subscriber minimums, most recent last. Unsubscribe() removes the last one, per the
        // ILogBridge contract, and the effective filter is always the lowest still present.
        private readonly List<LogLevel> _subscribers = new List<LogLevel>();

        private int _writeIndex;
        private int _count;
        private bool _attached;
        private bool _disposed;

        // Captured on the first subscribe so the process-wide logger settings can be restored.
        private bool _eventWasOn;
        private EmuLogger.LogLevel _savedLevel;

        /// <inheritdoc/>
        public event LogEntryReceived? OnEntry;

        /// <summary>Create a bridge with the default history depth.</summary>
        public LoggerLogBridge() : this(DefaultCapacity)
        {
        }

        /// <summary>Create a bridge with an explicit history depth.</summary>
        /// <param name="capacity">Number of entries the ring keeps. Must be positive.</param>
        public LoggerLogBridge(int capacity)
        {
            if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity), "History capacity must be at least 1.");
            _ring = new LogRingEntry[capacity];
        }

        /// <summary>How many entries the history ring currently holds.</summary>
        public int HistoryCount
        {
            get { lock (_gate) { return _count; } }
        }

        /// <summary>True while at least one subscriber is attached to the source logger.</summary>
        public bool IsAttached
        {
            get { lock (_gate) { return _attached; } }
        }

        /// <summary>
        /// The effective minimum across all current subscribers, or <see langword="null"/> when
        /// nobody is subscribed.
        /// </summary>
        public LogLevel? EffectiveMinimum
        {
            get { lock (_gate) { return _subscribers.Count == 0 ? (LogLevel?)null : Lowest(); } }
        }

        /// <inheritdoc/>
        public void Subscribe(LogLevel minimum)
        {
            lock (_gate)
            {
                if (_disposed) throw new ObjectDisposedException(nameof(LoggerLogBridge));

                _subscribers.Add(minimum);

                if (!_attached)
                {
                    // Capture BEFORE changing anything — this is what Detach puts back.
                    _eventWasOn = EmuLogger.IsDestinationEnabled(EmuLogger.LogDestination.Event);
                    _savedLevel = EmuLogger.GetLogLevel();

                    EmuLogger.OnLogDebugMessage += OnSourceMessage;
                    EmuLogger.EnableDestination(EmuLogger.LogDestination.Event);
                    _attached = true;
                }

                ApplySourceLevel();
            }
        }

        /// <inheritdoc/>
        public void Unsubscribe()
        {
            lock (_gate)
            {
                if (_subscribers.Count == 0) return;

                _subscribers.RemoveAt(_subscribers.Count - 1);

                if (_subscribers.Count > 0)
                {
                    // Still someone listening — the filter may now be able to narrow.
                    ApplySourceLevel();
                    return;
                }

                Detach();
            }
        }

        /// <summary>
        /// Copy the history out, oldest first, optionally filtered.
        /// </summary>
        /// <param name="minimum">Lowest level to include.</param>
        /// <param name="search">Case-insensitive substring the message must contain; null or blank matches everything.</param>
        /// <returns>Matching entries in the order they were logged.</returns>
        public LogRingEntry[] Snapshot(LogLevel minimum = LogLevel.Opcodes, string? search = null)
        {
            bool hasSearch = !string.IsNullOrWhiteSpace(search);

            lock (_gate)
            {
                List<LogRingEntry> hits = new List<LogRingEntry>(_count);

                // When the ring has wrapped, the oldest entry sits at the write cursor.
                int start = _count == _ring.Length ? _writeIndex : 0;
                for (int i = 0; i < _count; i++)
                {
                    LogRingEntry entry = _ring[(start + i) % _ring.Length];
                    if (entry.Level < minimum) continue;
                    if (hasSearch && entry.Message.IndexOf(search!, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    hits.Add(entry);
                }

                return hits.ToArray();
            }
        }

        /// <summary>Drop every entry in the history ring.</summary>
        public void ClearHistory()
        {
            lock (_gate)
            {
                _writeIndex = 0;
                _count = 0;
            }
        }

        /// <summary>Detach from the source logger and restore the settings it had before.</summary>
        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                _subscribers.Clear();
                Detach();
            }
        }

        // ── Source plumbing ─────────────────────────────────────────────────

        /// <summary>Receive one message from the static logger and fan it out.</summary>
        /// <param name="message">The source payload.</param>
        private void OnSourceMessage(EmuLogger.CoreLogMessage message)
        {
            if (message == null) return;

            LogLevel level = MapLevel(message.LogLevel);
            string text = message.LogMessage ?? string.Empty;
            string category = ExtractCategory(text, out string body);
            DateTimeOffset at = new DateTimeOffset(message.LogTimeStamp);

            LogEntryReceived? handler;
            lock (_gate)
            {
                // Filter here rather than at the source alone: the source level is coarse (it is
                // shared with everything else in the process) so it can let through more than the
                // subscribers asked for.
                if (_subscribers.Count > 0 && level < Lowest()) return;

                _ring[_writeIndex] = new LogRingEntry(level, category, body, at);
                _writeIndex = (_writeIndex + 1) % _ring.Length;
                if (_count < _ring.Length) _count++;

                handler = OnEntry;
            }

            // Raised outside the lock: a UI handler can be slow, and holding the ring lock across
            // it would stall the emulation thread that produced the line.
            handler?.Invoke(level, category, body, at);
        }

        /// <summary>Unhook from the logger and put its process-wide settings back.</summary>
        private void Detach()
        {
            if (!_attached) return;

            EmuLogger.OnLogDebugMessage -= OnSourceMessage;
            if (!_eventWasOn) EmuLogger.DisableDestination(EmuLogger.LogDestination.Event);
            EmuLogger.SetLogLevel(_savedLevel);
            _attached = false;
        }

        /// <summary>
        /// Set the source level so the lowest subscriber minimum can arrive.
        /// </summary>
        /// <remarks>
        /// Called with the ring lock held. The level is the more detailed of the subscribers' lowest
        /// minimum and the level the process had before the first subscribe. It is set every time,
        /// so it narrows again when a subscriber gives up a detailed level such as Opcodes, but
        /// never below what the process had chosen for itself.
        /// </remarks>
        private void ApplySourceLevel()
        {
            if (_subscribers.Count == 0) return;

            EmuLogger.LogLevel wanted = MapToSourceLevel(Lowest());
            if ((int)_savedLevel < (int)wanted) wanted = _savedLevel;
            EmuLogger.SetLogLevel(wanted);
        }

        /// <summary>The lowest (most verbose) minimum any subscriber asked for.</summary>
        /// <remarks>Called with the ring lock held; the caller guarantees a non-empty list.</remarks>
        private LogLevel Lowest()
        {
            LogLevel lowest = _subscribers[0];
            for (int i = 1; i < _subscribers.Count; i++)
            {
                if (_subscribers[i] < lowest) lowest = _subscribers[i];
            }
            return lowest;
        }

        // ── Mapping ─────────────────────────────────────────────────────────

        /// <summary>
        /// Map a source level onto the host-facing level of the same name.
        /// </summary>
        /// <param name="level">
        /// Source level.
        /// </param>
        /// <returns>
        /// The host-facing level.
        /// </returns>
        public static LogLevel MapLevel(EmuLogger.LogLevel level)
        {
            switch (level)
            {
                case EmuLogger.LogLevel.Opcodes: return LogLevel.Opcodes;
                case EmuLogger.LogLevel.CPU: return LogLevel.CPU;
                case EmuLogger.LogLevel.Device: return LogLevel.Device;
                case EmuLogger.LogLevel.Machine: return LogLevel.Machine;
                case EmuLogger.LogLevel.Trace: return LogLevel.Trace;
                case EmuLogger.LogLevel.Debug: return LogLevel.Debug;
                case EmuLogger.LogLevel.Information: return LogLevel.Information;
                case EmuLogger.LogLevel.Warning: return LogLevel.Warning;
                case EmuLogger.LogLevel.Error: return LogLevel.Error;
                case EmuLogger.LogLevel.Fatal: return LogLevel.Fatal;
                default: throw new ArgumentOutOfRangeException(nameof(level), level, "Unknown logger level.");
            }
        }

        /// <summary>
        /// Map a host-facing level back onto the source level of the same name.
        /// </summary>
        /// <param name="level">
        /// Host-facing minimum.
        /// </param>
        /// <returns>
        /// The source level that lets everything at or above <paramref name="level"/> through.
        /// </returns>
        public static EmuLogger.LogLevel MapToSourceLevel(LogLevel level)
        {
            switch (level)
            {
                case LogLevel.Opcodes: return EmuLogger.LogLevel.Opcodes;
                case LogLevel.CPU: return EmuLogger.LogLevel.CPU;
                case LogLevel.Device: return EmuLogger.LogLevel.Device;
                case LogLevel.Machine: return EmuLogger.LogLevel.Machine;
                case LogLevel.Trace: return EmuLogger.LogLevel.Trace;
                case LogLevel.Debug: return EmuLogger.LogLevel.Debug;
                case LogLevel.Information: return EmuLogger.LogLevel.Information;
                case LogLevel.Warning: return EmuLogger.LogLevel.Warning;
                case LogLevel.Error: return EmuLogger.LogLevel.Error;
                case LogLevel.Fatal: return EmuLogger.LogLevel.Fatal;
                default: throw new ArgumentOutOfRangeException(nameof(level), level, "Unknown log level.");
            }
        }

        /// <summary>
        /// Split a leading <c>[Tag]</c> off the message and use it as the category.
        /// </summary>
        /// <param name="text">Raw message.</param>
        /// <param name="body">The message with the tag removed, or the original when there is none.</param>
        /// <returns>The tag without its brackets, or an empty string.</returns>
        /// <remarks>
        /// The source logger carries no category field, but essentially every call site in the
        /// codebase already writes <c>"[SubsystemName] ..."</c>. Reading that convention gives the
        /// log window a column to group and filter by without touching hundreds of call sites.
        /// </remarks>
        public static string ExtractCategory(string text, out string body)
        {
            body = text;
            if (string.IsNullOrEmpty(text) || text[0] != '[') return string.Empty;

            int close = text.IndexOf(']');
            if (close < 2) return string.Empty;

            string tag = text.Substring(1, close - 1);

            // A tag is a short label, not a sentence — anything long or containing a bracket is
            // message text that merely happens to start with '[', so leave it alone.
            if (tag.Length > 40 || tag.IndexOf('[') >= 0) return string.Empty;

            int bodyStart = close + 1;
            while (bodyStart < text.Length && text[bodyStart] == ' ') bodyStart++;
            body = text.Substring(bodyStart);
            return tag;
        }
    }
}
