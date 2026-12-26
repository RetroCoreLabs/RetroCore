//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.ATA.Tests
{
    /// <summary>
    /// Builds the sectors of test discs: raw 2352-byte data sectors (Mode 1, Mode 2 Form 1
    /// and Form 2) and audio sectors, each byte carrying a pattern a test can check.
    /// </summary>
    /// <remarks>
    /// The sync field and header follow SFF-8020i rev 2.6 Figure 11 (sync 00h, ten FFh, 00h;
    /// header = the block's absolute time in BCD and the mode byte). The EDC and ECC bytes are
    /// left as a pattern, not computed: the drive passes them through and checks nothing.
    /// </remarks>
    internal static class TestDiscSectors
    {
        /// <summary>
        /// The user-data byte the test discs hold at <paramref name="offset"/> of the block
        /// whose sector is number <paramref name="sector"/> of its file.
        /// </summary>
        /// <param name="fileTag">
        /// A number that tells the files of a disc apart.
        /// </param>
        /// <param name="sector">
        /// The sector's place in its file.
        /// </param>
        /// <param name="offset">
        /// The place in the sector.
        /// </param>
        /// <returns>
        /// The pattern byte.
        /// </returns>
        public static byte Pattern(int fileTag, int sector, int offset) => (byte)((fileTag * 31) + (sector * 13) + (offset * 7) + (offset >> 8));

        /// <summary>
        /// A raw Mode 1 sector: sync, header (mode 1), 2048 pattern bytes, then 288 pattern
        /// bytes where the EDC, pad and ECC are.
        /// </summary>
        /// <param name="lba">
        /// The block address the header names.
        /// </param>
        /// <param name="fileTag">
        /// The file's pattern number.
        /// </param>
        /// <param name="sector">
        /// The sector's place in its file.
        /// </param>
        /// <returns>
        /// 2352 bytes.
        /// </returns>
        public static byte[] Mode1(uint lba, int fileTag, int sector)
        {
            byte[] s = Header(lba, 1);
            for (int i = 16; i < 2352; i++)
            {
                s[i] = Pattern(fileTag, sector, i);
            }
            return s;
        }

        /// <summary>
        /// A raw Mode 2 sector of CD-ROM XA Form 1 or Form 2: sync, header (mode 2), the
        /// sub-header (file 0, channel 0, submode with the Form bit, coding 0, twice), then
        /// pattern bytes.
        /// </summary>
        /// <param name="lba">
        /// The block address the header names.
        /// </param>
        /// <param name="form2">
        /// <c>true</c> for Form 2.
        /// </param>
        /// <param name="fileTag">
        /// The file's pattern number.
        /// </param>
        /// <param name="sector">
        /// The sector's place in its file.
        /// </param>
        /// <returns>
        /// 2352 bytes.
        /// </returns>
        public static byte[] Mode2(uint lba, bool form2, int fileTag, int sector)
        {
            byte[] s = Header(lba, 2);
            byte submode = (byte)(0x08 | (form2 ? 0x20 : 0x00));
            s[18] = submode;
            s[22] = submode;
            for (int i = 24; i < 2352; i++)
            {
                s[i] = Pattern(fileTag, sector, i);
            }
            return s;
        }

        /// <summary>
        /// An audio sector of 2352 pattern bytes.
        /// </summary>
        /// <param name="fileTag">
        /// The file's pattern number.
        /// </param>
        /// <param name="sector">
        /// The sector's place in its file.
        /// </param>
        /// <returns>
        /// 2352 bytes.
        /// </returns>
        public static byte[] Audio(int fileTag, int sector)
        {
            byte[] s = new byte[2352];
            for (int i = 0; i < 2352; i++)
            {
                s[i] = Pattern(fileTag, sector, i);
            }
            return s;
        }

        /// <summary>
        /// The 2048 user-data bytes of a sector of a <c>MODE1/2048</c> file.
        /// </summary>
        /// <param name="fileTag">
        /// The file's pattern number.
        /// </param>
        /// <param name="sector">
        /// The sector's place in its file.
        /// </param>
        /// <returns>
        /// 2048 bytes.
        /// </returns>
        public static byte[] UserData(int fileTag, int sector)
        {
            byte[] s = new byte[2048];
            for (int i = 0; i < 2048; i++)
            {
                s[i] = Pattern(fileTag, sector, i);
            }
            return s;
        }

        /// <summary>
        /// Join sectors into one file image.
        /// </summary>
        /// <param name="sectors">
        /// The sectors in order.
        /// </param>
        /// <returns>
        /// The file bytes.
        /// </returns>
        public static byte[] Join(List<byte[]> sectors)
        {
            int length = 0;
            for (int i = 0; i < sectors.Count; i++)
            {
                length += sectors[i].Length;
            }
            byte[] file = new byte[length];
            int at = 0;
            for (int i = 0; i < sectors.Count; i++)
            {
                Buffer.BlockCopy(sectors[i], 0, file, at, sectors[i].Length);
                at += sectors[i].Length;
            }
            return file;
        }

        private static byte[] Header(uint lba, byte mode)
        {
            byte[] s = new byte[2352];
            for (int i = 1; i < 11; i++)
            {
                s[i] = 0xFF;
            }
            uint frames = lba + 150;
            s[12] = Bcd((int)(frames / 4500));
            s[13] = Bcd((int)((frames / 75) % 60));
            s[14] = Bcd((int)(frames % 75));
            s[15] = mode;
            return s;
        }

        private static byte Bcd(int v) => (byte)(((v / 10) << 4) | (v % 10));
    }
}
