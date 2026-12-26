//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using System.Globalization;

using Avalonia.Media;

using RetroCore.Abstractions.Media;
using RetroCore.Abstractions.Text;
using RetroCore.Media.Catalogue;

namespace RetroCore.Desktop
{
    /// <summary>
    /// One line of the This-computer grid: a media file found on this computer.
    /// </summary>
    public sealed class LocalMediaRow
    {
        /// <summary>
        /// Creates the line.
        /// </summary>
        /// <param name="file">
        /// The file.
        /// </param>
        /// <param name="kind">
        /// The kind word shown in the badge.
        /// </param>
        public LocalMediaRow(LocalMediaFile file, string kind)
            : this(file, kind, null)
        {
        }

        /// <summary>
        /// Creates the line, with the target's verdict on the file.
        /// </summary>
        /// <param name="file">
        /// The file.
        /// </param>
        /// <param name="kind">
        /// The kind word shown in the badge.
        /// </param>
        /// <param name="problem">
        /// Why the target cannot take this file, or null when it can.
        /// </param>
        public LocalMediaRow(LocalMediaFile file, string kind, string? problem)
        {
            File = file ?? throw new ArgumentNullException(nameof(file));
            Name = file.FileName;
            Kind = kind;
            Problem = problem ?? string.Empty;
            Where = PlaceName(file.Place);
            SizeBytes = file.SizeBytes;
            Size = ByteSizeFormatter.Format(file.SizeBytes);
            Modified = file.ModifiedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            ModifiedUtc = file.ModifiedUtc;
            Folder = System.IO.Path.GetDirectoryName(file.Path) ?? string.Empty;
        }

        /// <summary>
        /// The file.
        /// </summary>
        public LocalMediaFile File { get; }

        /// <summary>
        /// The file name.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// The kind badge.
        /// </summary>
        public string Kind { get; }

        /// <summary>
        /// Where it was found: recently used, media folder, downloaded.
        /// </summary>
        public string Where { get; }

        /// <summary>
        /// The size, for sorting.
        /// </summary>
        public long SizeBytes { get; }

        /// <summary>
        /// The size shown.
        /// </summary>
        public string Size { get; }

        /// <summary>
        /// The time it was last changed, shown.
        /// </summary>
        public string Modified { get; }

        /// <summary>
        /// The time it was last changed, for sorting.
        /// </summary>
        public DateTime ModifiedUtc { get; }

        /// <summary>
        /// The folder it is in.
        /// </summary>
        public string Folder { get; }

        /// <summary>
        /// Why the target cannot take this file, in the target's own words; empty when it can.
        /// </summary>
        public string Problem { get; }

        /// <summary>
        /// True when the target can take this file.
        /// </summary>
        public bool Fits => Problem.Length == 0;

        /// <summary>
        /// A file the target takes is shown in full colour; one it refuses is greyed, as the online
        /// tab greys a release of another kind.
        /// </summary>
        public IBrush TextBrush => Fits ? Themes.ThemeBrushes.PrimaryText : Themes.ThemeBrushes.SecondaryText;

        /// <summary>
        /// The badge colour.
        /// </summary>
        public IBrush BadgeBrush => Themes.ThemeBrushes.Accent;

        /// <summary>
        /// The badge fill: every local file the row takes gets the filled accent badge.
        /// </summary>
        public IBrush BadgeFill => Themes.ThemeBrushes.Accent;

        /// <summary>
        /// The badge text: white on the accent, as the theme's own accent buttons have it.
        /// </summary>
        public IBrush BadgeText => Brushes.White;

        /// <summary>
        /// The words for a place.
        /// </summary>
        /// <param name="place">
        /// The place.
        /// </param>
        /// <returns>
        /// The words.
        /// </returns>
        public static string PlaceName(LocalMediaPlace place)
        {
            switch (place)
            {
                case LocalMediaPlace.Recent: return "Recently used";
                case LocalMediaPlace.MediaFolder: return "Media folder";
                case LocalMediaPlace.Downloads: return "Downloaded";
                default: return place.ToString();
            }
        }
    }
}
