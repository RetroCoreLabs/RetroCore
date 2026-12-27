//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Devices.IEC.Lle;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// Test disks and test data for the 1581 tests: an empty formatted disk (files are then
    /// put on it with the repository's own <see cref="D81DiskImage"/>) and byte patterns.
    /// </summary>
    internal static class SyntheticD81
    {
        /// <summary>Builds the empty disk (<see cref="D81PhysicalDisk.NewFormattedImage"/>).</summary>
        /// <param name="diskName">Disk name, up to 16 characters.</param>
        /// <param name="id">Two-character disk ID.</param>
        /// <returns>The 819200 image bytes.</returns>
        public static byte[] BuildEmpty(string diskName, string id)
        {
            return D81PhysicalDisk.NewFormattedImage(diskName, id);
        }

        /// <summary>Test data that differs from byte to byte and from seed to seed.</summary>
        /// <param name="length">Number of bytes.</param>
        /// <param name="seed">Any number.</param>
        /// <returns>The bytes.</returns>
        public static byte[] Pattern(int length, int seed)
        {
            byte[] data = new byte[length];
            uint state = (uint)(seed * 2654435761u + 12345u);
            for (int i = 0; i < length; i++)
            {
                state = state * 1664525u + 1013904223u;
                data[i] = (byte)(state >> 24);
            }
            return data;
        }
    }
}
