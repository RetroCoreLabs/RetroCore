//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Devices.IEC
{
    /// <summary>
    /// An <see cref="IDiskImage"/> that also accepts new files — the backend a
    /// <c>SAVE</c> writes to.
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
        /// <returns>
        /// <c>true</c> when the file was written; <c>false</c> when it could not be (no
        /// space, an invalid name, or an I/O failure).
        /// </returns>
        bool WriteFile(string name, byte[] fileData);
    }
}
