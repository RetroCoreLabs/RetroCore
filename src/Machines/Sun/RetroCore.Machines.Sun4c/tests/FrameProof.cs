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
using RetroCore.Abstractions.Chips;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4c.Tests
{
    /// <summary>
    /// Proves that a guest frame shows something a person would see: saves it as a PNG and
    /// measures it, failing on a black, blank or single-colour screen.
    /// </summary>
    /// <remarks>
    /// A frame passes when both hold:
    ///  - at least <c>minShare</c> of its pixels differ from the background, the colour most
    ///    pixels have;
    ///  - it holds at least two colours.
    /// "A frame arrived" or "one pixel is not black" is not proof: a machine running garbage
    /// publishes valid frames, and one stray pixel passes a non-zero count. The PNG is written
    /// to the test's work folder under frames, and its path is printed and attached to the test
    /// result so it can be opened. The frame comes from the emulated display chip; nothing on the
    /// host screen is captured.
    /// </remarks>
    public static class FrameProof
    {
        private static readonly uint[] s_crcTable = BuildCrcTable();

        // Distinct colours counted before the rest are lumped together.
        private const int MaxColours = 64;

        /// <summary>
        /// Saves the display chip's current frame as a PNG and asserts that it shows something.
        /// </summary>
        /// <param name="display">
        /// The guest display chip.
        /// </param>
        /// <param name="name">
        /// The PNG's file name without extension.
        /// </param>
        /// <param name="minShare">
        /// The smallest share of pixels, 0 to 1, that must differ from the background.
        /// </param>
        /// <param name="screenshot">
        /// When not null, the file name (without extension) under the package's screenshots
        /// folder that the frame replaces once it passes, so the README shows the current screen.
        /// A frame that fails is never written there.
        /// </param>
        public static void AssertShowsSomething(IDisplayChip display, string name, double minShare, string? screenshot = null)
        {
            uint[]? pixels = display.GetDisplayBuffer();
            Assert.That(pixels, Is.Not.Null, $"{name}: the display chip returned no frame");
            int width = display.Capabilities.Width;
            int height = display.Capabilities.Height;
            Assert.That(width > 0 && height > 0 && pixels!.Length >= width * height, Is.True,
                $"{name}: frame of {pixels!.Length} pixels does not cover {width}x{height}");

            string folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "frames");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, name + ".png");
            WritePng(path, pixels, width, height);
            TestContext.Out.WriteLine($"[frame] {name}: saved {path}");
            TestContext.AddTestAttachment(path, name);

            Measure(pixels, width * height, out uint background, out int differing, out int colours);
            double share = (double)differing / (width * height);
            TestContext.Out.WriteLine(
                $"[frame] {name}: {width}x{height}, background 0x{background & 0xFFFFFF:X6}, {differing} pixels differ ({share:P2}), {colours} colours (counted up to {MaxColours})");
            Assert.That(colours, Is.GreaterThanOrEqualTo(2), $"{name}: the frame is one colour (0x{background & 0xFFFFFF:X6}); see {path}");
            Assert.That(share, Is.GreaterThanOrEqualTo(minShare),
                $"{name}: only {share:P2} of the pixels differ from the background, below {minShare:P2}; see {path}");

            if (screenshot != null)
            {
                string shots = ScreenshotsFolder();
                Directory.CreateDirectory(shots);
                string kept = Path.Combine(shots, screenshot + ".png");
                File.Copy(path, kept, overwrite: true);
                TestContext.Out.WriteLine($"[frame] {name}: screenshot updated {kept}");
            }
        }

        // The package's screenshots folder, beside src and tests. Found from where this file
        // was compiled, so it is the same whichever folder the tests run from.
        private static string ScreenshotsFolder([CallerFilePath] string thisFile = "")
        {
            string testsFolder = Path.GetDirectoryName(thisFile)!;
            return Path.Combine(Path.GetDirectoryName(testsFolder)!, "screenshots");
        }

        // Finds the most common colour (among the first MaxColours distinct ones, which covers
        // every Sun framebuffer palette in use) and how many pixels differ from it.
        private static void Measure(uint[] pixels, int count, out uint background, out int differing, out int colours)
        {
            uint[] seen = new uint[MaxColours];
            int[] hits = new int[MaxColours];
            colours = 0;
            int other = 0;
            for (int i = 0; i < count; i++)
            {
                uint p = pixels[i] & 0x00FF_FFFFu;
                int k = 0;
                while (k < colours && seen[k] != p)
                {
                    k++;
                }
                if (k == colours)
                {
                    if (colours == MaxColours)
                    {
                        other++;
                        continue;
                    }
                    seen[colours++] = p;
                }
                hits[k]++;
            }
            int best = 0;
            for (int k = 1; k < colours; k++)
            {
                if (hits[k] > hits[best])
                {
                    best = k;
                }
            }
            background = colours == 0 ? 0 : seen[best];
            differing = count - (colours == 0 ? 0 : hits[best]);
            if (other > 0)
            {
                colours++;
            }
        }

        // Writes red, green and blue rows without filtering, compressed with zlib.
        private static void WritePng(string path, uint[] argb, int width, int height)
        {
            byte[] raw = new byte[(width * 3 + 1) * height];
            int o = 0;
            for (int y = 0; y < height; y++)
            {
                raw[o++] = 0;
                int row = y * width;
                for (int x = 0; x < width; x++)
                {
                    uint p = argb[row + x];
                    raw[o++] = (byte)(p >> 16);
                    raw[o++] = (byte)(p >> 8);
                    raw[o++] = (byte)p;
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
