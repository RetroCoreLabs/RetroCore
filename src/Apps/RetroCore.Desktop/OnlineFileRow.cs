//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using Avalonia.Media;

using RetroCore.Abstractions.Media;
using RetroCore.Abstractions.Text;

namespace RetroCore.Desktop
{
    /// <summary>
    /// One line of the file list in the Online tab's details pane.
    /// </summary>
    public sealed class OnlineFileRow
    {
        /// <summary>
        /// Creates the line.
        /// </summary>
        /// <param name="file">
        /// The file.
        /// </param>
        /// <param name="usable">
        /// True when the picker row takes it, or it is a zip to look inside.
        /// </param>
        /// <param name="note">
        /// A short note shown after the name, or empty.
        /// </param>
        public OnlineFileRow(MediaCatalogueFile file, bool usable, string note)
        {
            File = file;
            Usable = usable;
            Name = file.FileName + (note.Length > 0 ? "   (" + note + ")" : string.Empty);
            SizeBytes = file.SizeBytes;
            Size = file.SizeBytes >= 0 ? ByteSizeFormatter.Format(file.SizeBytes) : string.Empty;
        }

        /// <summary>
        /// The file.
        /// </summary>
        public MediaCatalogueFile File { get; }

        /// <summary>
        /// True when the picker row takes it.
        /// </summary>
        public bool Usable { get; }

        /// <summary>
        /// The name shown, with its note.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// The size, for sorting; -1 when the site does not say.
        /// </summary>
        public long SizeBytes { get; }

        /// <summary>
        /// The size shown.
        /// </summary>
        public string Size { get; }

        /// <summary>
        /// Full colour for a usable file, grey for the rest.
        /// </summary>
        public IBrush TextBrush => Usable ? Themes.ThemeBrushes.PrimaryText : Themes.ThemeBrushes.SecondaryText;
    }
}
