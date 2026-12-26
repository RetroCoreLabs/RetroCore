//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// One line of the catalogue's activity log: when, how much it matters, which site and root,
    /// and what happened.
    /// </summary>
    public sealed class MediaCatalogueActivity
    {
        /// <summary>
        /// Creates a line.
        /// </summary>
        /// <param name="timeUtc">
        /// When it happened, in UTC.
        /// </param>
        /// <param name="level">
        /// How much it matters.
        /// </param>
        /// <param name="siteId">
        /// The site, or empty for work that is not about one site.
        /// </param>
        /// <param name="root">
        /// The root on the site, or empty.
        /// </param>
        /// <param name="message">
        /// What happened, in plain words.
        /// </param>
        /// <param name="detail">
        /// More for an error (the exception's type and message chain), or empty.
        /// </param>
        public MediaCatalogueActivity(DateTime timeUtc, MediaCatalogueActivityLevel level, string siteId, string root, string message, string detail)
        {
            TimeUtc = timeUtc;
            Level = level;
            SiteId = siteId ?? string.Empty;
            Root = root ?? string.Empty;
            Message = message ?? string.Empty;
            Detail = detail ?? string.Empty;
        }

        /// <summary>
        /// When it happened, in UTC.
        /// </summary>
        public DateTime TimeUtc { get; }

        /// <summary>
        /// How much it matters.
        /// </summary>
        public MediaCatalogueActivityLevel Level { get; }

        /// <summary>
        /// The site id, or empty.
        /// </summary>
        public string SiteId { get; }

        /// <summary>
        /// The root on the site, or empty.
        /// </summary>
        public string Root { get; }

        /// <summary>
        /// What happened.
        /// </summary>
        public string Message { get; }

        /// <summary>
        /// The exception's type and message chain for an error, or empty.
        /// </summary>
        public string Detail { get; }

        /// <summary>
        /// The line as one text line: local time, level, site and root, message, detail.
        /// </summary>
        /// <returns>
        /// The text, as the Copy button of the Activity tab puts it on the clipboard.
        /// </returns>
        public string ToDisplayString()
        {
            string where = SiteId.Length == 0 ? string.Empty : " [" + SiteId + (Root.Length == 0 ? string.Empty : " " + Root) + "]";
            string more = Detail.Length == 0 ? string.Empty : " (" + Detail + ")";
            return TimeUtc.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture) + " " + Level + where + " " + Message + more;
        }
    }
}
