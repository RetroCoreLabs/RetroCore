//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// Builds a deterministic, fully-formed 35-track (174848-byte) <c>.d64</c> image for tests:
    /// every sector is stamped with a unique, predictable byte pattern, and the BAM sector
    /// (track 18/0) carries a known disk ID at offset $A2/$A3. No real disk data is needed — the
    /// goal is to prove the GCR conversion preserves every raw sector byte-for-byte.
    /// </summary>
    internal static class SyntheticD64
    {
        /// <summary>The total byte size of a 35-track single-sided <c>.d64</c>.</summary>
        public const int Size35Track = 174848;

        /// <summary>
        /// Build the image. Each sector is filled with <c>(track + sector*3 + index) &amp; 0xFF</c>
        /// so any two sectors differ and the GCR round-trip can be checked sector-by-sector.
        /// </summary>
        /// <param name="id1">Receives the disk ID byte 1 stamped into the BAM.</param>
        /// <param name="id2">Receives the disk ID byte 2 stamped into the BAM.</param>
        /// <returns>The 174848-byte image bytes.</returns>
        public static byte[] Build(out byte id1, out byte id2)
        {
            id1 = (byte)'7';
            id2 = (byte)'A';

            byte[] data = new byte[Size35Track];

            int off = 0;
            for (int track = 1; track <= 35; track++)
            {
                int sectors = SectorsPerTrack(track);
                for (int sector = 0; sector < sectors; sector++)
                {
                    for (int i = 0; i < 256; i++)
                    {
                        data[off + i] = (byte)((track + sector * 3 + i) & 0xFF);
                    }
                    off += 256;
                }
            }

            // Stamp the disk ID into the BAM (track 18 / sector 0), offset $A2/$A3.
            int bamBase = OffsetOf(18, 0);
            data[bamBase + 0xA2] = id1;
            data[bamBase + 0xA3] = id2;

            return data;
        }

        // Byte offset of a track/sector within the image (1-based track), mirroring CbmDiskImage.
        private static int OffsetOf(int track, int sector)
        {
            int sectorsBefore = 0;
            for (int t = 1; t < track; t++)
            {
                sectorsBefore += SectorsPerTrack(t);
            }
            return (sectorsBefore + sector) * 256;
        }

        private static int SectorsPerTrack(int track)
        {
            if (track <= 17)
            {
                return 21;
            }
            if (track <= 24)
            {
                return 19;
            }
            if (track <= 30)
            {
                return 18;
            }
            return 17;
        }
    }
}
