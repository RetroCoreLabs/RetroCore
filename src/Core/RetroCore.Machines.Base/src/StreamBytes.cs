//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Reads the image a storage slot is given (see <see cref="StorageMountHandler"/>) into memory, for a machine
    /// that keeps its disks, tapes or cartridges there.
    /// </summary>
    public static class StreamBytes
    {
        /// <summary>
        /// Gives everything a stream holds. A stream that can seek is read from its start, wherever it stands.
        /// </summary>
        /// <param name="stream">
        /// The stream. It stays open; it is the caller's.
        /// </param>
        /// <returns>
        /// The contents, in an array of their own.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="stream"/> is null.
        /// </exception>
        public static byte[] ReadWhole(Stream stream)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (stream is MemoryStream memory)
            {
                return memory.ToArray();
            }
            if (stream.CanSeek)
            {
                stream.Position = 0;
            }
            using MemoryStream copy = new MemoryStream();
            stream.CopyTo(copy);
            return copy.ToArray();
        }
    }
}
