//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

namespace RetroCore.Abstractions.Imaging
{
    /// <summary>
    /// Writes an animated GIF (GIF89a) one frame at a time, so a run of a machine can be watched
    /// afterwards as a short film in any web browser or picture viewer.
    /// </summary>
    /// <remarks>
    /// <para>The format follows the GIF89a specification (CompuServe, 31 July 1990): a header, the
    /// logical screen, the NETSCAPE2.0 application block that makes the film loop, then for each
    /// frame a Graphic Control Extension (its delay), an Image Descriptor with its own 256-colour
    /// table, and the pixels packed with variable-length LZW.</para>
    /// <para>The file is complete after every frame: the trailer byte (3Bh) is written each time
    /// and overwritten by the next frame, so a run that stops half way (a failed test) still
    /// leaves a film that plays. The file is opened and closed for each frame; nothing stays open
    /// between calls.</para>
    /// <para>Only the rectangle that changed since the frame before is stored, and a frame that
    /// is the same as the one before only makes the earlier frame's delay longer, so a screen that
    /// stands still costs nothing.</para>
    /// <para>A frame with more than 256 colours (a true-colour desktop) is stored with a fixed
    /// palette of 6 x 7 x 6 levels of red, green and blue, so its colours are close but not
    /// exact. A frame of another size than the first is scaled to the first one's size (nearest
    /// pixel), so a mode change on the machine keeps one film.</para>
    /// </remarks>
    public sealed class GifAnimationWriter
    {
        // ── Fields ──

        // The file, the logical screen size, and what a viewer shows after the frames written so
        // far (00RRGGBB each), or null before the first frame.
        private readonly string _path;
        private readonly int _width;
        private readonly int _height;
        private uint[]? _shown;

        // Where in the file the last frame's delay (two bytes) and the trailer are.
        private long _lastDelayAt;
        private long _trailerAt;
        private int _lastDelay;

        // ── Constants ──

        // The LZW code size for 8-bit pixels, and the largest code a GIF allows.
        private const int MinimumCodeSize = 8;
        private const int MaxCode = 4095;

        // ── Constructors ──

        /// <summary>
        /// Initializes a new instance of the <see cref="GifAnimationWriter"/> class and writes the
        /// file's header (an existing file is replaced).
        /// </summary>
        /// <param name="path">
        /// The GIF file to write.
        /// </param>
        /// <param name="width">
        /// The width of the film in pixels (1 to 65535).
        /// </param>
        /// <param name="height">
        /// The height of the film in pixels (1 to 65535).
        /// </param>
        public GifAnimationWriter(string path, int width, int height)
        {
            if (width < 1 || width > 65535 || height < 1 || height > 65535)
            {
                throw new ArgumentOutOfRangeException(nameof(width), "a GIF is 1 to 65535 pixels each way");
            }
            _path = path;
            _width = width;
            _height = height;
            using FileStream file = new FileStream(path, FileMode.Create, FileAccess.Write);
            // Header and Logical Screen Descriptor: no global colour table.
            file.Write("GIF89a"u8);
            WriteWord(file, width);
            WriteWord(file, height);
            file.WriteByte(0x00);
            file.WriteByte(0x00);
            file.WriteByte(0x00);
            // NETSCAPE2.0 application extension: loop for ever (count 0).
            file.Write(new byte[] { 0x21, 0xFF, 0x0B });
            file.Write("NETSCAPE2.0"u8);
            file.Write(new byte[] { 0x03, 0x01, 0x00, 0x00, 0x00 });
            _trailerAt = file.Position;
            file.WriteByte(0x3B);
        }

        // ── Properties ──

        /// <summary>
        /// Gets the number of frames stored in the file (a frame that only made the one before
        /// last longer is not counted).
        /// </summary>
        public int FrameCount { get; private set; }

        // ── Public methods ──

        /// <summary>
        /// Adds a frame that shows for <paramref name="delayHundredths"/> hundredths of a second.
        /// </summary>
        /// <param name="pixels">
        /// The pixels, row by row, as 00RRGGBB (the top byte is ignored).
        /// </param>
        /// <param name="width">
        /// The frame's width.
        /// </param>
        /// <param name="height">
        /// The frame's height.
        /// </param>
        /// <param name="delayHundredths">
        /// How long it shows, in hundredths of a second; below 2 is taken as 2, since many viewers
        /// show a shorter delay as a tenth of a second.
        /// </param>
        public void AddFrame(ReadOnlySpan<uint> pixels, int width, int height, int delayHundredths)
        {
            if (width < 1 || height < 1 || pixels.Length < width * height)
            {
                throw new ArgumentException("the pixels do not cover the frame", nameof(pixels));
            }
            int delay = Math.Clamp(delayHundredths, 2, 65535);
            uint[] canvas = Scale(pixels, width, height);

            int left = 0;
            int top = 0;
            int right = _width - 1;
            int bottom = _height - 1;
            if (_shown != null)
            {
                if (!ChangedBox(_shown, canvas, out left, out top, out right, out bottom))
                {
                    // The same picture: the frame before shows longer.
                    _lastDelay = Math.Min(65535, _lastDelay + delay);
                    using FileStream patch = new FileStream(_path, FileMode.Open, FileAccess.Write);
                    patch.Position = _lastDelayAt;
                    WriteWord(patch, _lastDelay);
                    return;
                }
            }

            int boxWidth = right - left + 1;
            int boxHeight = bottom - top + 1;
            byte[] palette = new byte[256 * 3];
            byte[] indices = new byte[boxWidth * boxHeight];
            BuildIndices(canvas, left, top, boxWidth, boxHeight, palette, indices);

            using FileStream file = new FileStream(_path, FileMode.Open, FileAccess.Write);
            file.Position = _trailerAt;
            // Graphic Control Extension: disposal 1 (leave the frame in place), the delay.
            file.Write(new byte[] { 0x21, 0xF9, 0x04, 0x04 });
            _lastDelayAt = file.Position;
            WriteWord(file, delay);
            file.WriteByte(0x00);
            file.WriteByte(0x00);
            // Image Descriptor with a local colour table of 256 entries (size field 7).
            file.WriteByte(0x2C);
            WriteWord(file, left);
            WriteWord(file, top);
            WriteWord(file, boxWidth);
            WriteWord(file, boxHeight);
            file.WriteByte(0x87);
            file.Write(palette);
            WriteLzw(file, indices);
            _trailerAt = file.Position;
            file.WriteByte(0x3B);
            file.SetLength(file.Position);

            _lastDelay = delay;
            _shown = canvas;
            FrameCount++;
        }

        // ── Private methods ──

        // The frame at the film's size: copied when it already is, else scaled to the nearest
        // pixel.
        private uint[] Scale(ReadOnlySpan<uint> pixels, int width, int height)
        {
            uint[] canvas = new uint[_width * _height];
            if (width == _width && height == _height)
            {
                for (int i = 0; i < canvas.Length; i++)
                {
                    canvas[i] = pixels[i] & 0x00FF_FFFFu;
                }
                return canvas;
            }
            for (int y = 0; y < _height; y++)
            {
                int sy = (int)((long)y * height / _height);
                for (int x = 0; x < _width; x++)
                {
                    int sx = (int)((long)x * width / _width);
                    canvas[y * _width + x] = pixels[sy * width + sx] & 0x00FF_FFFFu;
                }
            }
            return canvas;
        }

        // The smallest rectangle holding every pixel that differs; false when none does.
        private bool ChangedBox(uint[] before, uint[] after, out int left, out int top, out int right, out int bottom)
        {
            left = _width;
            top = _height;
            right = -1;
            bottom = -1;
            for (int y = 0; y < _height; y++)
            {
                int row = y * _width;
                for (int x = 0; x < _width; x++)
                {
                    if (before[row + x] != after[row + x])
                    {
                        if (x < left) left = x;
                        if (x > right) right = x;
                        if (y < top) top = y;
                        bottom = y;
                    }
                }
            }
            return right >= 0;
        }

        // The rectangle's colour table and its pixels as indices into it: the frame's own colours
        // when there are at most 256, else the fixed 6 x 7 x 6 table.
        private void BuildIndices(uint[] canvas, int left, int top, int boxWidth, int boxHeight, byte[] palette, byte[] indices)
        {
            Dictionary<uint, byte> colours = new Dictionary<uint, byte>(256);
            bool exact = true;
            for (int y = 0; y < boxHeight && exact; y++)
            {
                int row = (top + y) * _width + left;
                for (int x = 0; x < boxWidth; x++)
                {
                    uint c = canvas[row + x];
                    if (!colours.TryGetValue(c, out byte index))
                    {
                        if (colours.Count == 256)
                        {
                            exact = false;
                            break;
                        }
                        index = (byte)colours.Count;
                        colours.Add(c, index);
                        palette[index * 3] = (byte)(c >> 16);
                        palette[index * 3 + 1] = (byte)(c >> 8);
                        palette[index * 3 + 2] = (byte)c;
                    }
                    indices[y * boxWidth + x] = index;
                }
            }
            if (exact)
            {
                return;
            }
            // 6 levels of red, 7 of green, 6 of blue: 252 entries.
            for (int r = 0; r < 6; r++)
            {
                for (int g = 0; g < 7; g++)
                {
                    for (int b = 0; b < 6; b++)
                    {
                        int i = (r * 7 + g) * 6 + b;
                        palette[i * 3] = (byte)(r * 255 / 5);
                        palette[i * 3 + 1] = (byte)(g * 255 / 6);
                        palette[i * 3 + 2] = (byte)(b * 255 / 5);
                    }
                }
            }
            for (int y = 0; y < boxHeight; y++)
            {
                int row = (top + y) * _width + left;
                for (int x = 0; x < boxWidth; x++)
                {
                    uint c = canvas[row + x];
                    int r = ((int)((c >> 16) & 0xFF) * 5 + 127) / 255;
                    int g = ((int)((c >> 8) & 0xFF) * 6 + 127) / 255;
                    int b = ((int)(c & 0xFF) * 5 + 127) / 255;
                    indices[y * boxWidth + x] = (byte)((r * 7 + g) * 6 + b);
                }
            }
        }

        // The pixels as GIF image data: the LZW minimum code size, then the variable-length LZW
        // codes (least significant bit first) in sub-blocks of at most 255 bytes, then an empty
        // sub-block.
        private static void WriteLzw(Stream file, byte[] indices)
        {
            file.WriteByte(MinimumCodeSize);
            int clear = 1 << MinimumCodeSize;
            int end = clear + 1;
            Dictionary<int, int> table = new Dictionary<int, int>(4096);
            int next = end + 1;
            int codeBits = MinimumCodeSize + 1;

            byte[] block = new byte[255];
            int blockLength = 0;
            int bitBuffer = 0;
            int bitCount = 0;

            void Emit(int code)
            {
                bitBuffer |= code << bitCount;
                bitCount += codeBits;
                while (bitCount >= 8)
                {
                    block[blockLength++] = (byte)bitBuffer;
                    bitBuffer >>= 8;
                    bitCount -= 8;
                    if (blockLength == 255)
                    {
                        file.WriteByte(255);
                        file.Write(block, 0, 255);
                        blockLength = 0;
                    }
                }
            }

            Emit(clear);
            int prefix = indices[0];
            for (int i = 1; i < indices.Length; i++)
            {
                int k = indices[i];
                int key = (prefix << 8) | k;
                if (table.TryGetValue(key, out int code))
                {
                    prefix = code;
                    continue;
                }
                Emit(prefix);
                if (next <= MaxCode)
                {
                    table.Add(key, next);
                    // The decoder widens its codes when the next free code needs one more bit.
                    if (next == (1 << codeBits) && codeBits < 12)
                    {
                        codeBits++;
                    }
                    next++;
                }
                else
                {
                    // The table is full: start again.
                    Emit(clear);
                    table.Clear();
                    next = end + 1;
                    codeBits = MinimumCodeSize + 1;
                }
                prefix = k;
            }
            Emit(prefix);
            Emit(end);
            if (bitCount > 0)
            {
                block[blockLength++] = (byte)bitBuffer;
                if (blockLength == 255)
                {
                    file.WriteByte(255);
                    file.Write(block, 0, 255);
                    blockLength = 0;
                }
            }
            if (blockLength > 0)
            {
                file.WriteByte((byte)blockLength);
                file.Write(block, 0, blockLength);
            }
            file.WriteByte(0x00);
        }

        // A 16-bit value, low byte first.
        private static void WriteWord(Stream file, int value)
        {
            file.WriteByte((byte)value);
            file.WriteByte((byte)(value >> 8));
        }
    }
}
