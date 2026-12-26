//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Imaging;
using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// <see cref="GifAnimationWriter"/>: the film is read back with a GIF decoder written here
    /// from the GIF89a specification, and every pixel and delay is compared.
    /// </summary>
    [TestFixture]
    public class GifAnimationWriterTests
    {
        private string _path = null!;

        [SetUp]
        public void SetUp()
        {
            _path = Path.Combine(Path.GetTempPath(), "retrocore-gif-test-" + Guid.NewGuid().ToString("N") + ".gif");
        }

        [TearDown]
        public void TearDown()
        {
            if (File.Exists(_path))
            {
                File.Delete(_path);
            }
        }

        [Test]
        public void TwoFrames_ReadBack_GiveTheSamePixelsAndDelays()
        {
            uint[] first = Pattern(97, 61, 1);
            uint[] second = (uint[])first.Clone();
            for (int y = 20; y < 30; y++)
            {
                for (int x = 40; x < 55; x++)
                {
                    second[y * 97 + x] = 0x00FF00FFu;
                }
            }
            GifAnimationWriter gif = new GifAnimationWriter(_path, 97, 61);
            gif.AddFrame(first, 97, 61, 50);
            gif.AddFrame(second, 97, 61, 25);

            List<uint[]> frames = new List<uint[]>();
            List<int> delays = new List<int>();
            Decode(File.ReadAllBytes(_path), out int width, out int height, frames, delays);
            Assert.That(width, Is.EqualTo(97));
            Assert.That(height, Is.EqualTo(61));
            Assert.That(frames.Count, Is.EqualTo(2));
            Assert.That(delays[0], Is.EqualTo(50));
            Assert.That(delays[1], Is.EqualTo(25));
            Assert.That(frames[0], Is.EqualTo(first));
            Assert.That(frames[1], Is.EqualTo(second));
        }

        [Test]
        public void ManyColoursAndALongFrame_ReadBack_CloseColours_AndTheTableRestartsCleanly()
        {
            // 300 x 200 pixels with about 60 000 colours: more than 256, so the fixed table is
            // used, and more than 4096 codes, so the LZW table is cleared on the way.
            uint[] frame = new uint[300 * 200];
            for (int i = 0; i < frame.Length; i++)
            {
                frame[i] = (uint)(i * 2654435761u) & 0x00FF_FFFFu;
            }
            GifAnimationWriter gif = new GifAnimationWriter(_path, 300, 200);
            gif.AddFrame(frame, 300, 200, 10);

            List<uint[]> frames = new List<uint[]>();
            List<int> delays = new List<int>();
            Decode(File.ReadAllBytes(_path), out _, out _, frames, delays);
            Assert.That(frames.Count, Is.EqualTo(1));
            for (int i = 0; i < frame.Length; i++)
            {
                // The fixed table has steps of 51 (red, blue) and 42.5 (green).
                Assert.That(Math.Abs((int)((frame[i] >> 16) & 0xFF) - (int)((frames[0][i] >> 16) & 0xFF)), Is.LessThanOrEqualTo(26), "red " + i);
                Assert.That(Math.Abs((int)((frame[i] >> 8) & 0xFF) - (int)((frames[0][i] >> 8) & 0xFF)), Is.LessThanOrEqualTo(22), "green " + i);
                Assert.That(Math.Abs((int)(frame[i] & 0xFF) - (int)(frames[0][i] & 0xFF)), Is.LessThanOrEqualTo(26), "blue " + i);
            }
        }

        [Test]
        public void SameFrameAgain_OnlyMakesTheFrameBeforeLonger()
        {
            uint[] frame = Pattern(40, 30, 7);
            GifAnimationWriter gif = new GifAnimationWriter(_path, 40, 30);
            gif.AddFrame(frame, 40, 30, 10);
            gif.AddFrame(frame, 40, 30, 10);
            gif.AddFrame(frame, 40, 30, 10);
            Assert.That(gif.FrameCount, Is.EqualTo(1));

            List<uint[]> frames = new List<uint[]>();
            List<int> delays = new List<int>();
            Decode(File.ReadAllBytes(_path), out _, out _, frames, delays);
            Assert.That(frames.Count, Is.EqualTo(1));
            Assert.That(delays[0], Is.EqualTo(30));
        }

        [Test]
        public void FrameOfAnotherSize_IsScaledToTheFilm()
        {
            uint[] small = new uint[2 * 2] { 0x000000FFu, 0x0000FF00u, 0x00FF0000u, 0x00FFFFFFu };
            GifAnimationWriter gif = new GifAnimationWriter(_path, 4, 4);
            gif.AddFrame(small, 2, 2, 10);
            List<uint[]> frames = new List<uint[]>();
            List<int> delays = new List<int>();
            Decode(File.ReadAllBytes(_path), out _, out _, frames, delays);
            Assert.That(frames[0][0], Is.EqualTo(0x000000FFu));
            Assert.That(frames[0][3], Is.EqualTo(0x0000FF00u));
            Assert.That(frames[0][12], Is.EqualTo(0x00FF0000u));
            Assert.That(frames[0][15], Is.EqualTo(0x00FFFFFFu));
        }

        // A picture of a few hundred colours in blocks, so it fits a 256-colour table only when
        // the seed keeps the count low: 16 x 12 = 192 colours.
        private static uint[] Pattern(int width, int height, int seed)
        {
            uint[] p = new uint[width * height];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int cx = x * 16 / width;
                    int cy = y * 12 / height;
                    p[y * width + x] = (uint)((cx * 16 + seed) << 16 | (cy * 20) << 8 | (cx * cy + seed) & 0xFF);
                }
            }
            return p;
        }

        // Reads a GIF made of image frames with local colour tables, as the writer makes them,
        // and gives the screen after each frame and each frame's delay (GIF89a specification:
        // sections 17-23, and appendix F for the LZW).
        private static void Decode(byte[] data, out int width, out int height, List<uint[]> frames, List<int> delays)
        {
            Assert.That(System.Text.Encoding.ASCII.GetString(data, 0, 6), Is.EqualTo("GIF89a"));
            width = data[6] | data[7] << 8;
            height = data[8] | data[9] << 8;
            Assert.That(data[10] & 0x80, Is.Zero, "no global colour table");
            int at = 13;
            uint[] screen = new uint[width * height];
            int delay = 0;
            while (true)
            {
                byte kind = data[at++];
                if (kind == 0x3B)
                {
                    return;
                }
                if (kind == 0x21)
                {
                    byte label = data[at++];
                    if (label == 0xF9)
                    {
                        delay = data[at + 2] | data[at + 3] << 8;
                    }
                    while (data[at] != 0)
                    {
                        at += data[at] + 1;
                    }
                    at++;
                    continue;
                }
                Assert.That(kind, Is.EqualTo(0x2C), "image descriptor");
                int left = data[at] | data[at + 1] << 8;
                int top = data[at + 2] | data[at + 3] << 8;
                int w = data[at + 4] | data[at + 5] << 8;
                int h = data[at + 6] | data[at + 7] << 8;
                byte flags = data[at + 8];
                at += 9;
                Assert.That(flags & 0x80, Is.Not.Zero, "local colour table");
                int entries = 2 << (flags & 7);
                uint[] palette = new uint[entries];
                for (int i = 0; i < entries; i++)
                {
                    palette[i] = (uint)(data[at] << 16 | data[at + 1] << 8 | data[at + 2]);
                    at += 3;
                }
                int minCode = data[at++];
                List<byte> packed = new List<byte>();
                while (data[at] != 0)
                {
                    int n = data[at++];
                    for (int i = 0; i < n; i++)
                    {
                        packed.Add(data[at++]);
                    }
                }
                at++;
                byte[] pixels = Lzw(packed, minCode, w * h);
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        screen[(top + y) * width + left + x] = palette[pixels[y * w + x]];
                    }
                }
                frames.Add((uint[])screen.Clone());
                delays.Add(delay);
            }
        }

        private static byte[] Lzw(List<byte> packed, int minCode, int count)
        {
            int clear = 1 << minCode;
            int end = clear + 1;
            int[] prefix = new int[4096];
            byte[] suffix = new byte[4096];
            byte[] stack = new byte[4097];
            byte[] output = new byte[count];
            int outAt = 0;
            int size = minCode + 1;
            int next = end + 1;
            int old = -1;
            byte firstOfOld = 0;
            int bit = 0;
            while (true)
            {
                int code = 0;
                for (int i = 0; i < size; i++, bit++)
                {
                    if ((packed[bit >> 3] >> (bit & 7) & 1) != 0)
                    {
                        code |= 1 << i;
                    }
                }
                if (code == clear)
                {
                    size = minCode + 1;
                    next = end + 1;
                    old = -1;
                    continue;
                }
                if (code == end)
                {
                    break;
                }
                int sp = 0;
                int c = code;
                if (old >= 0 && code == next)
                {
                    stack[sp++] = firstOfOld;
                    c = old;
                }
                Assert.That(c, Is.LessThan(old < 0 ? clear : next), "code in the table");
                while (c >= clear)
                {
                    stack[sp++] = suffix[c];
                    c = prefix[c];
                }
                stack[sp++] = (byte)c;
                byte first = (byte)c;
                while (sp > 0)
                {
                    output[outAt++] = stack[--sp];
                }
                if (old >= 0 && next < 4096)
                {
                    prefix[next] = old;
                    suffix[next] = first;
                    next++;
                    if (next == 1 << size && size < 12)
                    {
                        size++;
                    }
                }
                old = code;
                firstOfOld = first;
            }
            Assert.That(outAt, Is.EqualTo(count), "pixel count");
            return output;
        }
    }
}
