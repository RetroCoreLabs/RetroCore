//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// Writes a frame the host published as a colour PNG, so a test leaves a picture of what
    /// the app showed for a person to open.
    /// </summary>
    public static class ScreenPng
    {
        private static readonly uint[] s_crcTable = BuildCrcTable();

        /// <summary>
        /// Writes the frame to a PNG file.
        /// </summary>
        /// <param name="path">
        /// Where to write it.
        /// </param>
        /// <param name="argb">
        /// The pixels, row by row, as 0xAARRGGBB; the alpha byte is not written.
        /// </param>
        /// <param name="width">
        /// Width in pixels.
        /// </param>
        /// <param name="height">
        /// Height in pixels.
        /// </param>
        public static void Write(string path, uint[] argb, int width, int height)
        {
            // Each row starts with its filter byte, 0 for none, then red, green, blue per pixel.
            byte[] raw = new byte[(width * 3 + 1) * height];
            int o = 0;
            for (int y = 0; y < height; y++)
            {
                raw[o++] = 0;
                int row = y * width;
                for (int x = 0; x < width; x++)
                {
                    uint p = row + x < argb.Length ? argb[row + x] : 0;
                    raw[o++] = (byte)(p >> 16);
                    raw[o++] = (byte)(p >> 8);
                    raw[o++] = (byte)p;
                }
            }

            byte[] idat;
            using (MemoryStream ms = new MemoryStream())
            {
                using (ZLibStream z = new ZLibStream(ms, CompressionLevel.SmallestSize, leaveOpen: true))
                {
                    z.Write(raw, 0, raw.Length);
                }
                idat = ms.ToArray();
            }

            using FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write);
            byte[] signature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
            fs.Write(signature, 0, signature.Length);
            byte[] ihdr = new byte[13];
            PutBe32(ihdr, 0, (uint)width);
            PutBe32(ihdr, 4, (uint)height);
            ihdr[8] = 8;  // bits per sample
            ihdr[9] = 2;  // colour type: red, green, blue
            WriteChunk(fs, "IHDR", ihdr);
            WriteChunk(fs, "IDAT", idat);
            WriteChunk(fs, "IEND", Array.Empty<byte>());
        }

        /// <summary>
        /// Writes the frame into a machine package's <c>screenshots</c> folder, where the
        /// package README shows it, and returns the path.
        /// </summary>
        /// <remarks>
        /// The package folder is found by its name in the repository the test runs in
        /// (<c>RepoFolders.Package</c>). A missing package folder fails the test:
        /// a picture the README points at must not quietly stop being updated.
        /// </remarks>
        /// <param name="machinePackage">
        /// The package's folder name, such as <c>RetroCore.Machines.RiscV</c>.
        /// </param>
        /// <param name="fileName">
        /// The PNG file name.
        /// </param>
        /// <param name="argb">
        /// The pixels, row by row, as 0xAARRGGBB.
        /// </param>
        /// <param name="width">
        /// Width in pixels.
        /// </param>
        /// <param name="height">
        /// Height in pixels.
        /// </param>
        /// <param name="sourceFile">
        /// Filled in by the compiler; do not pass it. No longer used to find the folder.
        /// </param>
        /// <returns>
        /// The path written.
        /// </returns>
        public static string WriteToMachineScreenshots(string machinePackage, string fileName, uint[] argb, int width, int height,
            [CallerFilePath] string sourceFile = "")
        {
            // Machine packages sit in maker folders (src/Machines/<Maker>/<Package>), so the
            // package is found by its name; a name that is not a package throws.
            string package = RetroCore.Testing.RepoFolders.Package(machinePackage);
            string folder = Path.Combine(package, "screenshots");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, fileName);
            Write(path, argb, width, height);
            return path;
        }

        private static void WriteChunk(Stream s, string type, byte[] data)
        {
            byte[] length = new byte[4];
            PutBe32(length, 0, (uint)data.Length);
            s.Write(length, 0, 4);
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
                crc = s_crcTable[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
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
