//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;

using Avalonia.Media;

using RetroCore.Media.Catalogue;

namespace RetroCore.Desktop
{
    /// <summary>
    /// One line of the Activity tab: a line of the catalogue's activity log, as the grid shows it.
    /// </summary>
    public sealed class MediaActivityRow
    {
        /// <summary>
        /// Creates the row.
        /// </summary>
        /// <param name="entry">
        /// The log line.
        /// </param>
        /// <param name="sequence">
        /// Its place in the log, so a sort by time keeps lines of the same second in order.
        /// </param>
        public MediaActivityRow(MediaCatalogueActivity entry, int sequence)
        {
            Entry = entry;
            Sequence = sequence;
            Time = entry.TimeUtc.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            Level = entry.Level.ToString();
            Site = entry.SiteId + (entry.Root.Length == 0 ? string.Empty : "  " + entry.Root);
            Message = entry.Detail.Length == 0 ? entry.Message : entry.Message + ": " + entry.Detail;
        }

        /// <summary>
        /// The log line.
        /// </summary>
        public MediaCatalogueActivity Entry { get; }

        /// <summary>
        /// The place in the log.
        /// </summary>
        public int Sequence { get; }

        /// <summary>
        /// The local time, hours to seconds.
        /// </summary>
        public string Time { get; }

        /// <summary>
        /// Progress, Info, Warning or Error.
        /// </summary>
        public string Level { get; }

        /// <summary>
        /// The site id and the root.
        /// </summary>
        public string Site { get; }

        /// <summary>
        /// What happened, and for an error what went wrong.
        /// </summary>
        public string Message { get; }

        /// <summary>
        /// Red for an error, the warning colour for a warning, grey for progress, full colour otherwise.
        /// </summary>
        public IBrush TextBrush
        {
            get
            {
                switch (Entry.Level)
                {
                    case MediaCatalogueActivityLevel.Error:
                        return Themes.ThemeBrushes.Error;
                    case MediaCatalogueActivityLevel.Warning:
                        return Themes.ThemeBrushes.Warning;
                    case MediaCatalogueActivityLevel.Progress:
                        return Themes.ThemeBrushes.SecondaryText;
                    default:
                        return Themes.ThemeBrushes.PrimaryText;
                }
            }
        }
    }
}
