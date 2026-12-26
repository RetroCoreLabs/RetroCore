//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// What the catalogue did in the background, line by line: searches, index builds, update
    /// checks, downloads, and every site that failed. A bounded ring, safe to write from any thread.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Ronny, 2026-10-31: "we should have a tab in window in the media for showing the background
    /// details, info and errors so anyone that wants to see what's going on in a refresh can do
    /// so." The picker's Activity tab shows this log; the CLI can print it.
    /// </para>
    /// <para>
    /// One log serves the whole process (<see cref="Shared"/>), because the picker window makes a
    /// new registry each time it opens and a refresh started in one window should still be
    /// readable in the next. A registry built in a test gets a log of its own.
    /// </para>
    /// <para>
    /// The oldest lines are dropped once <see cref="Capacity"/> is reached; a Demozoo index of 160
    /// pages writes 160 progress lines, so the ring holds a few full refreshes.
    /// </para>
    /// </remarks>
    public sealed class MediaCatalogueActivityLog
    {
        private readonly object _lock = new object();

        private readonly MediaCatalogueActivity[] _ring;

        private int _next;

        private int _count;

        private long _errorCount;

        /// <summary>
        /// The number of lines kept by <see cref="Shared"/>.
        /// </summary>
        public const int DefaultCapacity = 4000;

        /// <summary>
        /// The delegate told about each new line.
        /// </summary>
        /// <param name="entry">
        /// The line just added.
        /// </param>
        public delegate void ActivityAdded(MediaCatalogueActivity entry);

        /// <summary>
        /// Raised on the writing thread after each line is added. A UI subscriber posts to its own thread.
        /// </summary>
        public event ActivityAdded? OnActivityAdded;

        /// <summary>
        /// Creates a log keeping at most <paramref name="capacity"/> lines.
        /// </summary>
        /// <param name="capacity">
        /// The most lines kept; at least 1.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// When <paramref name="capacity"/> is below 1.
        /// </exception>
        public MediaCatalogueActivityLog(int capacity)
        {
            if (capacity < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(capacity));
            }
            _ring = new MediaCatalogueActivity[capacity];
        }

        /// <summary>
        /// The log the app's registry writes to: one for the whole process.
        /// </summary>
        public static MediaCatalogueActivityLog Shared { get; } = new MediaCatalogueActivityLog(DefaultCapacity);

        /// <summary>
        /// The most lines kept.
        /// </summary>
        public int Capacity => _ring.Length;

        /// <summary>
        /// The lines kept now.
        /// </summary>
        public int Count
        {
            get
            {
                lock (_lock)
                {
                    return _count;
                }
            }
        }

        /// <summary>
        /// Every error written since the log was made or cleared, including those dropped from the ring.
        /// </summary>
        public long ErrorCount
        {
            get
            {
                lock (_lock)
                {
                    return _errorCount;
                }
            }
        }

        /// <summary>
        /// Adds a line stamped with the current time.
        /// </summary>
        /// <param name="level">
        /// How much it matters.
        /// </param>
        /// <param name="siteId">
        /// The site, or empty.
        /// </param>
        /// <param name="root">
        /// The root, or empty.
        /// </param>
        /// <param name="message">
        /// What happened.
        /// </param>
        /// <returns>
        /// The line added.
        /// </returns>
        public MediaCatalogueActivity Add(MediaCatalogueActivityLevel level, string siteId, string root, string message)
        {
            return Add(new MediaCatalogueActivity(DateTime.UtcNow, level, siteId, root, message, string.Empty));
        }

        /// <summary>
        /// Adds an error line for a failed step, with the exception's type and message chain as the detail.
        /// </summary>
        /// <param name="siteId">
        /// The site, or empty.
        /// </param>
        /// <param name="root">
        /// The root, or empty.
        /// </param>
        /// <param name="message">
        /// What was being done.
        /// </param>
        /// <param name="failure">
        /// What went wrong.
        /// </param>
        /// <returns>
        /// The line added.
        /// </returns>
        public MediaCatalogueActivity AddError(string siteId, string root, string message, Exception failure)
        {
            return Add(new MediaCatalogueActivity(DateTime.UtcNow, MediaCatalogueActivityLevel.Error, siteId, root, message, Describe(failure)));
        }

        /// <summary>
        /// Adds a line.
        /// </summary>
        /// <param name="entry">
        /// The line.
        /// </param>
        /// <returns>
        /// <paramref name="entry"/>.
        /// </returns>
        public MediaCatalogueActivity Add(MediaCatalogueActivity entry)
        {
            if (entry == null)
            {
                throw new ArgumentNullException(nameof(entry));
            }
            lock (_lock)
            {
                _ring[_next] = entry;
                _next = (_next + 1) % _ring.Length;
                if (_count < _ring.Length)
                {
                    _count++;
                }
                if (entry.Level == MediaCatalogueActivityLevel.Error)
                {
                    _errorCount++;
                }
            }
            OnActivityAdded?.Invoke(entry);
            return entry;
        }

        /// <summary>
        /// The lines kept, oldest first.
        /// </summary>
        /// <returns>
        /// A copy; later lines do not change it.
        /// </returns>
        public MediaCatalogueActivity[] Snapshot()
        {
            lock (_lock)
            {
                MediaCatalogueActivity[] copy = new MediaCatalogueActivity[_count];
                int start = _count < _ring.Length ? 0 : _next;
                for (int i = 0; i < _count; i++)
                {
                    copy[i] = _ring[(start + i) % _ring.Length];
                }
                return copy;
            }
        }

        /// <summary>
        /// Drops every line and sets the error count to zero.
        /// </summary>
        public void Clear()
        {
            lock (_lock)
            {
                Array.Clear(_ring, 0, _ring.Length);
                _next = 0;
                _count = 0;
                _errorCount = 0;
            }
        }

        /// <summary>
        /// The exception as one line: each type and message down the inner-exception chain.
        /// </summary>
        /// <param name="failure">
        /// The exception.
        /// </param>
        /// <returns>
        /// For example <c>HttpRequestException: 403 (Forbidden)</c>.
        /// </returns>
        public static string Describe(Exception failure)
        {
            StringBuilder sb = new StringBuilder();
            Exception? e = failure;
            while (e != null)
            {
                if (sb.Length > 0)
                {
                    sb.Append(" <- ");
                }
                sb.Append(e.GetType().Name).Append(": ").Append(e.Message);
                e = e.InnerException;
            }
            return sb.ToString();
        }
    }
}
