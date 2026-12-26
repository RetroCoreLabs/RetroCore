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
    /// One line of the Online tab's grid: a release, a browsed folder, or a loose file in a browsed
    /// folder. The grid binds to its properties by name.
    /// </summary>
    /// <remarks>
    /// The kind and colours change after the line is shown, when the background typer has looked
    /// inside the release, so the class tells the grid through <see cref="INotifyPropertyChanged"/>.
    /// That interface's event is the framework's own and cannot be a named delegate of ours.
    /// </remarks>
    public sealed class OnlineReleaseRow : INotifyPropertyChanged
    {
        private string _kind = string.Empty;

        private IBrush _textBrush = Themes.ThemeBrushes.PrimaryText;

        private IBrush _badgeBrush = Themes.ThemeBrushes.Border;

        private IBrush _badgeFill = Brushes.Transparent;

        private IBrush _badgeText = Themes.ThemeBrushes.SecondaryText;

        /// <summary>
        /// Raised when the kind or a colour changes.
        /// </summary>
        public event PropertyChangedEventHandler? PropertyChanged;

        /// <summary>
        /// Creates a line for a release or a browsed folder.
        /// </summary>
        /// <param name="item">
        /// The release.
        /// </param>
        /// <param name="isFolder">
        /// True when it is a folder to open in browse mode rather than a release.
        /// </param>
        /// <param name="siteName">
        /// The site's display name.
        /// </param>
        public OnlineReleaseRow(MediaCatalogueItem item, bool isFolder, string siteName)
            : this(item, isFolder, siteName, MediaCpuFit.Unknown)
        {
        }

        /// <summary>
        /// Creates a line for a release, saying whether its CPU runs on the machine.
        /// </summary>
        /// <param name="item">
        /// The release.
        /// </param>
        /// <param name="isFolder">
        /// True when it is a folder to open in browse mode rather than a release.
        /// </param>
        /// <param name="siteName">
        /// The site's display name.
        /// </param>
        /// <param name="cpuFit">
        /// Whether the release's CPU runs on the machine's, from <see cref="MediaCatalogueService.CpuFit"/>.
        /// </param>
        public OnlineReleaseRow(MediaCatalogueItem item, bool isFolder, string siteName, MediaCpuFit cpuFit)
        {
            Item = item;
            MediaReleaseDetails details = item.Details;
            MediaRating? rating = details.Rating;
            // Unrated sorts below every rated release when the column sorts best first.
            RatingScore = rating != null ? rating.Score : -1;
            RatingText = rating != null
                ? rating.Stars.ToString("0.0", CultureInfo.InvariantCulture) + "  (" + rating.Votes.ToString(CultureInfo.InvariantCulture) + ")"
                : string.Empty;
            Genre = string.Join(", ", details.Genres);
            Cpu = CpuText(details.Cpu, cpuFit);
            CpuFit = cpuFit;
            IsFolder = isFolder;
            Title = (isFolder ? "📁  " : string.Empty) + item.Title + (item.Flags.Length > 0 ? "  " + item.Flags : string.Empty);
            Year = item.Year;
            YearText = item.Year > 0 ? item.Year.ToString(CultureInfo.InvariantCulture) : string.Empty;
            Publisher = item.Publisher;
            Category = item.Category;
            Site = siteName;
        }

        /// <summary>
        /// Creates a line for a loose file in a browsed folder.
        /// </summary>
        /// <param name="file">
        /// The file.
        /// </param>
        /// <param name="siteName">
        /// The site's display name.
        /// </param>
        public OnlineReleaseRow(MediaCatalogueFile file, string siteName)
        {
            File = file;
            RatingScore = -1;
            RatingText = string.Empty;
            Genre = string.Empty;
            Cpu = string.Empty;
            Title = "📄  " + file.FileName + (file.SizeBytes >= 0 ? "   (" + ByteSizeFormatter.Format(file.SizeBytes) + ")" : string.Empty);
            YearText = string.Empty;
            Publisher = string.Empty;
            Category = string.Empty;
            Site = siteName;
        }

        /// <summary>
        /// The release or folder; null for a loose file.
        /// </summary>
        public MediaCatalogueItem? Item { get; private set; }

        /// <summary>
        /// The loose file; null for a release or folder.
        /// </summary>
        public MediaCatalogueFile? File { get; }

        /// <summary>
        /// True for a folder that browse mode opens.
        /// </summary>
        public bool IsFolder { get; }

        /// <summary>
        /// The title shown, with the dump flags.
        /// </summary>
        public string Title { get; }

        /// <summary>
        /// The year, for sorting; 0 when not stated.
        /// </summary>
        public int Year { get; }

        /// <summary>
        /// The year shown; empty when not stated.
        /// </summary>
        public string YearText { get; }

        /// <summary>
        /// The publisher shown.
        /// </summary>
        public string Publisher { get; }

        /// <summary>
        /// The category shown.
        /// </summary>
        public string Category { get; }

        /// <summary>
        /// The site shown.
        /// </summary>
        public string Site { get; }

        /// <summary>
        /// The rating score 0 to 100, for sorting; -1 when unrated.
        /// </summary>
        public double RatingScore { get; }

        /// <summary>
        /// The rating shown: stars out of 5 and the number of votes, "4.3  (31)"; empty when unrated.
        /// </summary>
        public string RatingText { get; }

        /// <summary>
        /// The genres shown, comma-separated; empty when the ratings database gives none.
        /// </summary>
        public string Genre { get; }

        /// <summary>
        /// The CPU the release was made for, with a note when the machine cannot run it; empty when not known.
        /// </summary>
        public string Cpu { get; }

        /// <summary>
        /// Whether the release's CPU runs on the machine's.
        /// </summary>
        public MediaCpuFit CpuFit { get; }

        /// <summary>
        /// The kind badge: Disk, Tape, Cartridge, zip, other, or ? when not looked at yet.
        /// </summary>
        public string Kind
        {
            get => _kind;
            private set { if (_kind != value) { _kind = value; Raise(nameof(Kind)); } }
        }

        /// <summary>
        /// True when the row the picker was opened for takes this release.
        /// </summary>
        public bool Fits { get; private set; }

        /// <summary>
        /// The text colour: full for a release that fits, grey for the rest.
        /// </summary>
        public IBrush TextBrush
        {
            get => _textBrush;
            private set { _textBrush = value; Raise(nameof(TextBrush)); }
        }

        /// <summary>
        /// The badge outline: the accent for a fitting kind, grey for the rest.
        /// </summary>
        public IBrush BadgeBrush
        {
            get => _badgeBrush;
            private set { _badgeBrush = value; Raise(nameof(BadgeBrush)); }
        }

        /// <summary>
        /// The badge fill: the accent for a fitting kind, none for the rest.
        /// </summary>
        /// <remarks>
        /// A filled badge stays readable on the selected row, which the grid paints in the accent
        /// colour too; an accent outline on it disappears.
        /// </remarks>
        public IBrush BadgeFill
        {
            get => _badgeFill;
            private set { _badgeFill = value; Raise(nameof(BadgeFill)); }
        }

        /// <summary>
        /// The badge text colour: white on the accent fill, grey for the rest.
        /// </summary>
        public IBrush BadgeText
        {
            get => _badgeText;
            private set { _badgeText = value; Raise(nameof(BadgeText)); }
        }

        /// <summary>
        /// The key that finds this line again when its release is typed: site id and path.
        /// </summary>
        public string Key => Item != null ? Item.SiteId + "|" + Item.Path : (File != null ? File.SiteId + "|" + File.Path : string.Empty);

        /// <summary>
        /// The CPU text: the CPU, and why the machine cannot run it when that is known.
        /// </summary>
        /// <param name="cpu">
        /// The release's CPU, or empty.
        /// </param>
        /// <param name="fit">
        /// Whether it runs on the machine.
        /// </param>
        /// <returns>
        /// The text for the CPU column.
        /// </returns>
        public static string CpuText(string cpu, MediaCpuFit fit)
        {
            if (cpu.Length == 0)
            {
                return string.Empty;
            }
            switch (fit)
            {
                case MediaCpuFit.NeedsLaterCpu: return cpu + "  (needs a later CPU)";
                case MediaCpuFit.OtherFamily: return cpu + "  (other CPU family)";
                default: return cpu;
            }
        }

        /// <summary>
        /// Sets the kind and colours from the release as it is now.
        /// </summary>
        /// <param name="request">
        /// What the picker row takes.
        /// </param>
        public void Classify(MediaPickRequest request)
        {
            bool fits;
            if (File != null)
            {
                fits = request.AcceptsDownload(File);
                // A gzip is shown as the file inside it: "Game.d64.gz" is a d64.
                Kind = File.IsZip ? MediaReleaseFilter.KindZip : MediaArchiveExtractor.MediaExtensionOf(File.FileName);
            }
            else if (IsFolder)
            {
                fits = true;
                Kind = "folder";
            }
            else
            {
                Kind = MediaReleaseFilter.KindOf(request, Item!, out fits);
            }
            Fits = fits;
            TextBrush = fits ? Themes.ThemeBrushes.PrimaryText : Themes.ThemeBrushes.SecondaryText;
            BadgeBrush = fits ? Themes.ThemeBrushes.Accent : Themes.ThemeBrushes.Border;
            BadgeFill = fits ? Themes.ThemeBrushes.Accent : Brushes.Transparent;
            // White on the accent, as the theme's own accent buttons have it (Styles/DarkTheme.axaml).
            BadgeText = fits ? Brushes.White : Themes.ThemeBrushes.SecondaryText;
        }

        /// <summary>
        /// Puts a newer copy of the release in (one whose kind is now known) and re-classifies.
        /// </summary>
        /// <param name="typed">
        /// The newer copy.
        /// </param>
        /// <param name="request">
        /// What the picker row takes.
        /// </param>
        public void Replace(MediaCatalogueItem typed, MediaPickRequest request)
        {
            Item = typed;
            Classify(request);
        }

        private void Raise(string name)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
