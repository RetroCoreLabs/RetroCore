//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Devices.IEC
{
    /// <summary>
    /// An <see cref="IDiskImage"/> that also accepts new files — what a
    /// <c>SAVE</c> and the drive's file commands (scratch, rename, copy, new, validate) work on.
    /// </summary>
    /// <remarks>
    /// Implemented by the writable backends (a host folder, a <c>.d64</c>/<c>.d71</c>
    /// CBM image, a <c>.d81</c> image); a read-only source simply does not implement
    /// it, so a <c>SAVE</c> to it declines exactly as a write-protected disk would.
    /// </remarks>
    public interface IWritableDiskImage : IDiskImage
    {
        /// <summary>
        /// Writes (creating or overwriting) a file into the image.
        /// </summary>
        /// <param name="name">
        /// The CBM file name (no host extension). An existing file of the same name is replaced.
        /// </param>
        /// <param name="fileData">
        /// The complete file bytes as stored on disk — for a PRG this is the 2-byte
        /// little-endian load address followed by the program, exactly the form
        /// <see cref="IDiskImage.ReadFile"/> returns.
        /// </param>
        /// <param name="type">The file type the directory shows.</param>
        /// <returns>
        /// <c>true</c> when the file was written; <c>false</c> when it could not be (no
        /// space, an invalid name, or an I/O failure). An old file of that name is then still
        /// there.
        /// </returns>
        bool WriteFile(string name, byte[] fileData, CbmFileType type = CbmFileType.PRG);

        /// <summary>Adds bytes at the end of a file that exists; its type stays.</summary>
        /// <param name="name">The exact file name.</param>
        /// <param name="moreData">The bytes to add.</param>
        /// <returns><c>true</c> when they were added; <c>false</c> leaves the file as it was.</returns>
        bool AppendFile(string name, byte[] moreData);

        /// <summary>
        /// Deletes every file that matches. Locked files (shown with <c>&lt;</c>) are left alone.
        /// </summary>
        /// <param name="pattern">File name or pattern.</param>
        /// <param name="type">Only files of this type, or <c>null</c> for all.</param>
        /// <returns>The number of files deleted; -1 when the change could not be written.</returns>
        int Scratch(string pattern, CbmFileType? type = null);

        /// <summary>Gives a file another name. The caller has checked that it is not in use.</summary>
        /// <param name="oldName">The exact name of the file.</param>
        /// <param name="newName">The new name.</param>
        /// <returns><c>true</c> when the file has the new name.</returns>
        bool Rename(string oldName, string newName);

        /// <summary>
        /// Makes the map of free blocks again from the files on the disk, and takes files off
        /// that were never closed.
        /// </summary>
        /// <param name="track">When it fails on a broken file: the track where that was found, else 0.</param>
        /// <param name="sector">The sector where it was found.</param>
        /// <returns><c>true</c> when done; <c>false</c> leaves the disk as it was.</returns>
        bool Validate(out int track, out int sector);

        /// <summary>Makes the disk empty.</summary>
        /// <param name="name">The new disk name.</param>
        /// <param name="id">
        /// The new two-character ID, which also wipes every block; <c>null</c> keeps the old ID
        /// and only empties the directory.
        /// </param>
        /// <returns><c>true</c> when done; <c>false</c> when this kind of disk cannot be formatted.</returns>
        bool Format(string name, string? id);
    }
}
