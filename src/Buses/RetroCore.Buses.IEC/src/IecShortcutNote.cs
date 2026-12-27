//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.IEC
{
    /// <summary>What a machine said about a file it moved without the bus.</summary>
    internal sealed class IecShortcutNote
    {
        /// <summary>Builds the note.</summary>
        /// <param name="what">Load or save.</param>
        /// <param name="fileName">The file name as the program asked for it.</param>
        /// <param name="error">What went wrong, or empty.</param>
        public IecShortcutNote(IecShortcut what, string fileName, string error)
        {
            What = what;
            FileName = fileName;
            Error = error;
        }

        /// <summary>Gets whether it was a load or a save.</summary>
        public IecShortcut What { get; }

        /// <summary>Gets the file name.</summary>
        public string FileName { get; }

        /// <summary>Gets what went wrong; empty when nothing did.</summary>
        public string Error { get; }
    }
}
