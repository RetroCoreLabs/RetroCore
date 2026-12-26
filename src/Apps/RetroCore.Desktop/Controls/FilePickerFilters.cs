//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using Avalonia.Platform.Storage;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// Builds the file-type list for an open-file picker from a machine's declared extensions.
    /// </summary>
    /// <remarks>
    /// The one place the extension spellings a machine declares (<c>.dsk</c>, <c>dsk</c> or
    /// <c>*.dsk</c>) become picker patterns, used by the storage, IEC device and cartridge windows.
    /// </remarks>
    public static class FilePickerFilters
    {
        /// <summary>
        /// Builds a media filter plus an "All files" fallback.
        /// </summary>
        /// <param name="mediaName">
        /// The filter's name, for example <c>Cartridge images</c>.
        /// </param>
        /// <param name="extensions">
        /// The accepted extensions in any of the three spellings, or <c>null</c>. Empty entries are
        /// skipped.
        /// </param>
        /// <returns>
        /// The media filter first when any extension is given, then "All files".
        /// </returns>
        public static List<FilePickerFileType> Build(string mediaName, string[]? extensions)
        {
            List<FilePickerFileType> filters = new List<FilePickerFileType>(2);

            if (extensions != null && extensions.Length > 0)
            {
                List<string> patterns = new List<string>(extensions.Length);
                for (int i = 0; i < extensions.Length; i++)
                {
                    string ext = extensions[i];
                    if (!string.IsNullOrEmpty(ext))
                    {
                        patterns.Add(ToPattern(ext));
                    }
                }

                if (patterns.Count > 0)
                {
                    filters.Add(new FilePickerFileType(mediaName) { Patterns = patterns });
                }
            }

            filters.Add(new FilePickerFileType("All files") { Patterns = new[] { "*" } });
            return filters;
        }

        /// <summary>
        /// Turns one extension into a picker pattern.
        /// </summary>
        /// <param name="ext">
        /// <c>.dsk</c>, <c>dsk</c> or <c>*.dsk</c>.
        /// </param>
        /// <returns>
        /// The pattern, always <c>*.dsk</c>.
        /// </returns>
        public static string ToPattern(string ext)
        {
            if (ext.StartsWith("*.", StringComparison.Ordinal))
            {
                return ext;
            }
            return ext.StartsWith(".", StringComparison.Ordinal) ? "*" + ext : "*." + ext;
        }
    }
}
