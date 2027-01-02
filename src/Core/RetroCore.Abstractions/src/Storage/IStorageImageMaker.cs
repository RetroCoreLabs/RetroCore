//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;

namespace RetroCore.Abstractions.Storage
{
    /// <summary>
    /// Writes the bytes of a new disk image that the storage slots cannot write themselves, such as
    /// a formatted disk from a layout.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The storage slots make a file of zeros and a fixed VHD with their own code. Every other kind
    /// names a maker (<see cref="StorageImageSize.Maker"/>). The host, a window or a command, hands
    /// an object of this interface to <see cref="IStorageMountable.CreateImage(string, int, string, string, bool, IStorageImageMaker, out string)"/>,
    /// so the machine packages need no reference to the code that knows the disk formats.
    /// </para>
    /// <para>
    /// The storage slots keep every check: which kinds the drive offers, the folder rule, and that
    /// an existing file is never overwritten. The maker only fills the new file.
    /// </para>
    /// </remarks>
    public interface IStorageImageMaker
    {
        /// <summary>
        /// Says whether this maker can make a kind.
        /// </summary>
        /// <param name="kind">
        /// The kind: its <see cref="StorageImageSize.Maker"/> and <see cref="StorageImageSize.MakerOption"/> are looked at.
        /// </param>
        /// <returns>
        /// <c>true</c> when <see cref="Make"/> can write it.
        /// </returns>
        bool Knows(in StorageImageSize kind);

        /// <summary>
        /// Writes the whole image of a kind.
        /// </summary>
        /// <param name="kind">
        /// The kind.
        /// </param>
        /// <param name="output">
        /// The new, empty file, written from its start. It is not closed.
        /// </param>
        /// <param name="problem">
        /// Why nothing usable was written, in plain words, when the result is <c>false</c>.
        /// </param>
        /// <returns>
        /// <c>true</c> when the image was written.
        /// </returns>
        bool Make(in StorageImageSize kind, Stream output, out string? problem);
    }
}
