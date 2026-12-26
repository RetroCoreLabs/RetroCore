//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Media.Catalogue.Ratings
{
    /// <summary>
    /// Where a ratings database is fetched from and how often, as the media metadata says.
    /// </summary>
    /// <remarks>
    /// Ronny, 2026-10-31, on shipping LaunchBox's ratings: "either autodownload or skip". So the
    /// ratings are never shipped; each user's copy fetches the database itself. The entry in
    /// <c>media-metadata.json</c>:
    /// <code>
    /// "ratingsDatabases": [ { "id": "launchbox", "name": "LaunchBox Games Database",
    ///   "download": "https://gamesdb.launchbox-app.com/Metadata.zip",
    ///   "autoDownload": true, "refreshDays": 30, "retryHours": 24 } ]
    /// </code>
    /// A user file can lay an entry with the same id over it, for example to set
    /// <c>autoDownload</c> false.
    /// </remarks>
    public sealed class MediaRatingsDatabase
    {
        /// <summary>
        /// Creates the entry.
        /// </summary>
        /// <param name="id">
        /// The database id, the key in each platform's <c>ratings</c>, such as <c>launchbox</c>.
        /// </param>
        /// <param name="name">
        /// The name shown to the user.
        /// </param>
        /// <param name="downloadUrl">
        /// The file to fetch.
        /// </param>
        /// <param name="autoDownload">
        /// True when the picker may fetch it by itself.
        /// </param>
        /// <param name="refreshDays">
        /// How many days a fetched copy is used before it is fetched again.
        /// </param>
        /// <param name="retryHours">
        /// How many hours after a failed fetch the next try waits.
        /// </param>
        public MediaRatingsDatabase(string id, string name, string downloadUrl, bool autoDownload, int refreshDays, int retryHours)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                throw new ArgumentException("A ratings database needs an id.", nameof(id));
            }
            Id = id;
            Name = name ?? string.Empty;
            DownloadUrl = downloadUrl ?? string.Empty;
            AutoDownload = autoDownload;
            RefreshDays = refreshDays;
            RetryHours = retryHours;
        }

        /// <summary>
        /// The database id.
        /// </summary>
        public string Id { get; }

        /// <summary>
        /// The name shown to the user.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// The file to fetch; empty when the database can only be imported by hand.
        /// </summary>
        public string DownloadUrl { get; }

        /// <summary>
        /// True when the picker may fetch it by itself.
        /// </summary>
        public bool AutoDownload { get; }

        /// <summary>
        /// How many days a fetched copy is used before it is fetched again.
        /// </summary>
        public int RefreshDays { get; }

        /// <summary>
        /// How many hours after a failed fetch the next try waits.
        /// </summary>
        public int RetryHours { get; }
    }
}
