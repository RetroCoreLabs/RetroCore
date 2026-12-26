//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using RetroCore.Hosting.Abstractions;

namespace RetroCore.Hosting.Machines.Logging
{
    /// <summary>
    /// One captured log entry held by <see cref="LoggerLogBridge"/>'s history ring.
    /// </summary>
    /// <remarks>
    /// A readonly struct so the ring is one flat array with no per-entry object: log entries arrive
    /// from the emulation thread and adding garbage-collector pressure there would show up as
    /// stutter in the emulated machine.
    /// </remarks>
    public readonly struct LogRingEntry
    {
        /// <summary>Severity of the entry.</summary>
        public LogLevel Level { get; }

        /// <summary>Subsystem tag lifted from a leading <c>[Tag]</c>, or empty when the message had none.</summary>
        public string Category { get; }

        /// <summary>Message text, with the category tag removed.</summary>
        public string Message { get; }

        /// <summary>When the source captured the entry.</summary>
        public DateTimeOffset At { get; }

        /// <summary>Construct an entry.</summary>
        /// <param name="level">Severity.</param>
        /// <param name="category">Subsystem tag, or empty.</param>
        /// <param name="message">Message text.</param>
        /// <param name="at">Capture time.</param>
        public LogRingEntry(LogLevel level, string category, string message, DateTimeOffset at)
        {
            Level = level;
            Category = category ?? string.Empty;
            Message = message ?? string.Empty;
            At = at;
        }

        /// <summary>Wall-clock time to millisecond precision, for a log window's time column.</summary>
        public string TimeText => At.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);

        /// <summary>Severity as display text.</summary>
        public string LevelText => Level.ToString();

        /// <summary>One line combining every field, for copy-to-clipboard and file export.</summary>
        /// <returns>The formatted line.</returns>
        public override string ToString()
        {
            return Category.Length == 0
                ? TimeText + "  " + LevelText + "  " + Message
                : TimeText + "  " + LevelText + "  [" + Category + "] " + Message;
        }
    }
}
