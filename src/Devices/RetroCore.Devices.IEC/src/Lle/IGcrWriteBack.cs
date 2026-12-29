//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Devices.IEC.Lle
{
    /// <summary>
    /// Puts what the head of a 1541 or 1571 wrote into the file the disk came from:
    /// <see cref="GcrImageWriteBack"/> for files of sectors, <see cref="G64WriteBack"/> for files of raw tracks.
    /// </summary>
    public interface IGcrWriteBack
    {
        /// <summary>The file, or <see langword="null"/> when the disk is in memory only.</summary>
        string? FilePath { get; }

        /// <summary>
        /// True when the file holds one side and cannot become a file of two. The drive then leaves side two
        /// unwritten, so its ROM reports an error where a write would be lost.
        /// </summary>
        bool SecondSideCannotBeWritten { get; }

        /// <summary>Told each time the head starts to write after a pause of 2 seconds or more.</summary>
        void NoteWritingAfterAPause();

        /// <summary>Saves the tracks at one place of the head, when the head changed them.</summary>
        /// <param name="side">0 or 1.</param>
        /// <param name="physicalTrack">The head position, 1-based; the half track after it belongs to it.</param>
        void SaveTrack(int side, int physicalTrack);

        /// <summary>Saves every changed track, and tries again what could not be written before. For the eject.</summary>
        void SaveAll();
    }
}
