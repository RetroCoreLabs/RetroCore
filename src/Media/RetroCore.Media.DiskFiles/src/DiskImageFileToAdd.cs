//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Media.DiskFiles
{
    /// <summary>
    /// A file to put on a disk image: where it goes and what it holds.
    /// </summary>
    public readonly struct DiskImageFileToAdd
    {
        /// <summary>
        /// Creates the file description.
        /// </summary>
        /// <param name="path">
        /// Where the file goes on the image, such as <c>\WINDOWS\SYSTEM\CIRRUS.DRV</c>. Missing
        /// folders on the way are made.
        /// </param>
        /// <param name="content">
        /// The file's bytes.
        /// </param>
        public DiskImageFileToAdd(string path, byte[] content)
        {
            Path = path;
            Content = content;
        }

        /// <summary>
        /// Gets where the file goes on the image.
        /// </summary>
        public string Path { get; }

        /// <summary>
        /// Gets the file's bytes.
        /// </summary>
        public byte[] Content { get; }
    }
}
