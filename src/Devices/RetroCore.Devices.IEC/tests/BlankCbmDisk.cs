//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// Builds an empty, formatted Commodore disk image for tests: a 35-track <c>.d64</c> or a
    /// 70-track double-sided <c>.d71</c>, with a BAM that marks everything free except the BAM
    /// and the first directory sector, and an empty directory.
    /// </summary>
    /// <remarks>
    /// Layout per the D64/D71 format notes by Peter Schepers (the same source
    /// <see cref="CbmDiskImage"/> names): BAM at track 18 sector 0 (link to 18/1, DOS version
    /// <c>$41</c>, four bytes per track from offset 4: free count and a 3-byte sector bitmap, 1 =
    /// free; disk name at <c>$90</c>, ID at <c>$A2</c>, DOS type "2A" at <c>$A5</c>). A
    /// double-sided disk has <c>$80</c> at BAM offset 3, the free counts of tracks 36-70 at
    /// <c>$DD</c>, and their bitmaps (three bytes each) in track 53 sector 0; track 53 is all
    /// used. That the drive ROM accepts these images is what the tests using them show.
    /// </remarks>
    internal static class BlankCbmDisk
    {
        /// <summary>Size of a 35-track image in bytes.</summary>
        public const int Size35 = 174848;

        /// <summary>Size of a 70-track double-sided image in bytes.</summary>
        public const int Size70 = 349696;

        /// <summary>Blocks free on an empty 35-track disk (683 sectors less the 19 of track 18).</summary>
        public const int BlocksFree35 = 664;

        /// <summary>Blocks free on an empty double-sided disk (664 plus 683 less the 19 of track 53).</summary>
        public const int BlocksFree70 = 1328;

        /// <summary>Builds an empty 35-track disk named TEST DISK with ID "T1".</summary>
        /// <returns>The image bytes.</returns>
        public static byte[] Build35()
        {
            byte[] image = new byte[Size35];
            WriteFirstSide(image, false);
            return image;
        }

        /// <summary>Builds an empty 70-track double-sided disk named TEST DISK with ID "T1".</summary>
        /// <returns>The image bytes.</returns>
        public static byte[] Build70()
        {
            byte[] image = new byte[Size70];
            WriteFirstSide(image, true);

            int bam = Offset(18, 0);
            int bam2 = Offset(53, 0);
            for (int track = 36; track <= 70; track++)
            {
                int sectors = SectorsOnTrack(track - 35);
                bool free = track != 53;
                image[bam + 0xDD + (track - 36)] = (byte)(free ? sectors : 0);
                if (free)
                {
                    WriteBitmap(image, bam2 + (track - 36) * 3, sectors);
                }
            }
            return image;
        }

        /// <summary>Byte offset of a sector in an image (tracks 36-70 repeat the layout of 1-35).</summary>
        /// <param name="track">1-based track.</param>
        /// <param name="sector">0-based sector.</param>
        /// <returns>The offset.</returns>
        public static int Offset(int track, int sector)
        {
            int sectorsBefore = 0;
            for (int t = 1; t < track; t++)
            {
                sectorsBefore += SectorsOnTrack(t > 35 ? t - 35 : t);
            }
            return (sectorsBefore + sector) * 256;
        }

        private static void WriteFirstSide(byte[] image, bool doubleSided)
        {
            int bam = Offset(18, 0);
            image[bam + 0] = 18;
            image[bam + 1] = 1;
            image[bam + 2] = 0x41;
            image[bam + 3] = (byte)(doubleSided ? 0x80 : 0x00);
            for (int track = 1; track <= 35; track++)
            {
                int sectors = SectorsOnTrack(track);
                int entry = bam + 4 + (track - 1) * 4;
                image[entry] = (byte)sectors;
                WriteBitmap(image, entry + 1, sectors);
                if (track == 18)
                {
                    // Sectors 0 (BAM) and 1 (first directory sector) are in use.
                    image[entry] = (byte)(sectors - 2);
                    image[entry + 1] &= 0xFC;
                }
            }

            string name = "TEST DISK";
            for (int i = 0; i < 27; i++)
            {
                image[bam + 0x90 + i] = 0xA0;
            }
            for (int i = 0; i < name.Length; i++)
            {
                image[bam + 0x90 + i] = (byte)name[i];
            }
            image[bam + 0xA2] = (byte)'T';
            image[bam + 0xA3] = (byte)'1';
            image[bam + 0xA5] = (byte)'2';
            image[bam + 0xA6] = (byte)'A';

            // First directory sector: no next sector, no entries.
            int dir = Offset(18, 1);
            image[dir + 0] = 0x00;
            image[dir + 1] = 0xFF;
        }

        private static void WriteBitmap(byte[] image, int offset, int sectors)
        {
            for (int s = 0; s < sectors; s++)
            {
                image[offset + (s >> 3)] |= (byte)(1 << (s & 7));
            }
        }

        private static int SectorsOnTrack(int track)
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
