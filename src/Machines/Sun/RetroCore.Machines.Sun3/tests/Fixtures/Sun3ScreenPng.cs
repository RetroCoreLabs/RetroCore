//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.IO.Compression;

namespace RetroCore.Machines.Sun3.Tests.Fixtures
{
    /// <summary>
    /// Writes an ARGB display buffer as an 8-bit greyscale PNG so a diagnostic
    /// test can leave a picture of the emulated screen next to its report.
    /// </summary>
    public static class Sun3ScreenPng
    {
        private static readonly uint[] CrcTable = BuildCrcTable();

        /// <summary>Write <paramref name="argb"/> (row-major, width x height) to <paramref name="path"/>.</summary>
        /// <param name="path">Output PNG path.</param>
        /// <param name="argb">Pixels as 0xAARRGGBB; the green channel is used as the grey level.</param>
        /// <param name="width">Width in pixels.</param>
        /// <param name="height">Height in pixels.</param>
        public static void Write(string path, uint[] argb, int width, int height)
        {
            byte[] raw = new byte[(width + 1) * height];
            int o = 0;
            for (int y = 0; y < height; y++)
            {
                raw[o++] = 0; // filter type: none
                int row = y * width;
                for (int x = 0; x < width; x++)
                {
                    raw[o++] = (byte)(argb[row + x] >> 8);
                }
            }

            byte[] idat;
            using (MemoryStream ms = new MemoryStream())
            {
                using (ZLibStream z = new ZLibStream(ms, CompressionLevel.Fastest, leaveOpen: true))
                {
                    z.Write(raw, 0, raw.Length);
                }
                idat = ms.ToArray();
            }

            using FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write);
            byte[] sig = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
            fs.Write(sig, 0, sig.Length);
            byte[] ihdr = new byte[13];
            PutBe32(ihdr, 0, (uint)width);
            PutBe32(ihdr, 4, (uint)height);
            ihdr[8] = 8;  // bit depth
            ihdr[9] = 0;  // colour type: greyscale
            WriteChunk(fs, "IHDR", ihdr);
            WriteChunk(fs, "IDAT", idat);
            WriteChunk(fs, "IEND", System.Array.Empty<byte>());
        }

        private static void WriteChunk(Stream s, string type, byte[] data)
        {
            byte[] len = new byte[4];
            PutBe32(len, 0, (uint)data.Length);
            s.Write(len, 0, 4);
            byte[] typeBytes = { (byte)type[0], (byte)type[1], (byte)type[2], (byte)type[3] };
            s.Write(typeBytes, 0, 4);
            s.Write(data, 0, data.Length);
            uint crc = 0xFFFFFFFFu;
            crc = Crc(crc, typeBytes);
            crc = Crc(crc, data);
            byte[] crcBytes = new byte[4];
            PutBe32(crcBytes, 0, crc ^ 0xFFFFFFFFu);
            s.Write(crcBytes, 0, 4);
        }

        private static uint Crc(uint crc, byte[] data)
        {
            for (int i = 0; i < data.Length; i++)
            {
                crc = CrcTable[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
            }
            return crc;
        }

        private static uint[] BuildCrcTable()
        {
            uint[] t = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++)
                {
                    c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                }
                t[n] = c;
            }
            return t;
        }

        private static void PutBe32(byte[] b, int at, uint v)
        {
            b[at] = (byte)(v >> 24);
            b[at + 1] = (byte)(v >> 16);
            b[at + 2] = (byte)(v >> 8);
            b[at + 3] = (byte)v;
        }
    }
}
