//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace RetroCore.Machines.C64.Tests.TestPrograms
{
    /// <summary>
    /// A picture held as C64 colour numbers 0 to 15, so two pictures drawn with different RGB
    /// values for the same colours compare equal.
    /// </summary>
    public sealed class C64ColourPicture
    {
        // The RGB values the reference pictures use for colours 0 to 15 (the collection's
        // testbench/cmpscreens.c, table cols_pepto_pal).
        private static readonly uint[] ReferenceColours =
        {
            0x000000, 0xFFFFFF, 0x68372B, 0x70A4B2, 0x6F3D86, 0x588D43, 0x352879, 0xB8C76F,
            0x6F4F25, 0x433900, 0x9A6759, 0x444444, 0x6C6C6C, 0x9AD284, 0x6C5EB5, 0x959595,
        };

        private static readonly byte[] PngSignature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        private readonly byte[] _colours;

        private C64ColourPicture(int width, int height)
        {
            Width = width;
            Height = height;
            _colours = new byte[width * height];
        }

        /// <summary>Gets the width in pixels.</summary>
        public int Width { get; }

        /// <summary>Gets the height in pixels.</summary>
        public int Height { get; }

        /// <summary>Gets the colour numbers, row by row from the top left.</summary>
        public ReadOnlySpan<byte> Colours => _colours;

        /// <summary>
        /// Takes a picture out of the video chip's frame buffer.
        /// </summary>
        /// <param name="argb">
        /// The frame buffer.
        /// </param>
        /// <param name="width">
        /// Its width in pixels.
        /// </param>
        /// <param name="palette">
        /// The 16 values the chip draws with, in colour order.
        /// </param>
        /// <returns>
        /// The picture.
        /// </returns>
        public static C64ColourPicture FromFrameBuffer(uint[] argb, int width, uint[] palette)
        {
            C64ColourPicture picture = new C64ColourPicture(width, argb.Length / width);
            for (int i = 0; i < picture._colours.Length; i++) picture._colours[i] = ColourOf(argb[i] & 0xFFFFFF, palette);
            return picture;
        }

        /// <summary>
        /// Reads a reference picture: a PNG with 8 bits a channel, or a colour table, not interlaced.
        /// </summary>
        /// <param name="path">
        /// The PNG file.
        /// </param>
        /// <returns>
        /// The picture.
        /// </returns>
        /// <exception cref="InvalidDataException">
        /// Thrown when the file is another kind of PNG, or holds a colour that is not one of the 16.
        /// </exception>
        public static C64ColourPicture FromPng(string path)
        {
            byte[] file = File.ReadAllBytes(path);
            if (!file.AsSpan(0, 8).SequenceEqual(PngSignature)) throw new InvalidDataException("not a PNG: " + path);

            int width = 0, height = 0, depth = 0, colourType = 0;
            byte[] table = Array.Empty<byte>();
            using MemoryStream packed = new MemoryStream();
            for (int at = 8; at + 8 <= file.Length;)
            {
                int length = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(at));
                string type = Encoding.ASCII.GetString(file, at + 4, 4);
                ReadOnlySpan<byte> body = file.AsSpan(at + 8, length);
                if (type == "IHDR")
                {
                    width = BinaryPrimitives.ReadInt32BigEndian(body);
                    height = BinaryPrimitives.ReadInt32BigEndian(body.Slice(4));
                    depth = body[8];
                    colourType = body[9];
                    if (body[12] != 0) throw new InvalidDataException("interlaced PNG: " + path);
                }
                else if (type == "PLTE") table = body.ToArray();
                else if (type == "IDAT") packed.Write(body);
                at += length + 12;
            }

            int channels = colourType == 2 ? 3 : colourType == 6 ? 4 : colourType == 3 ? 1 : 0;
            if (channels == 0 || (channels > 1 && depth != 8))
                throw new InvalidDataException("PNG colour type " + colourType + " with " + depth + " bits: " + path);

            int stride = (width * channels * depth + 7) / 8;
            byte[] rows = Unfilter(packed, stride, height, Math.Max(1, channels * depth / 8));
            C64ColourPicture picture = new C64ColourPicture(width, height);
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int p = y * stride + x * channels;
                    uint rgb;
                    if (channels == 1)
                    {
                        // Table numbers are packed from the high bits of each byte down.
                        int bit = x * depth;
                        int entry = (rows[y * stride + bit / 8] >> (8 - depth - bit % 8)) & ((1 << depth) - 1);
                        rgb = (uint)((table[entry * 3] << 16) | (table[entry * 3 + 1] << 8) | table[entry * 3 + 2]);
                    }
                    else rgb = (uint)((rows[p] << 16) | (rows[p + 1] << 8) | rows[p + 2]);
                    picture._colours[y * width + x] = ColourOf(rgb, ReferenceColours);
                }
            }
            return picture;
        }

        /// <summary>
        /// Counts the pixels that differ where the two pictures overlap.
        /// </summary>
        /// <param name="reference">
        /// The picture to compare with.
        /// </param>
        /// <param name="shiftX">
        /// How much further right this picture shows the same screen position.
        /// </param>
        /// <param name="shiftY">
        /// How much further down this picture shows the same screen position.
        /// </param>
        /// <param name="leftOut">
        /// Dots of the reference picture that are not compared.
        /// </param>
        /// <param name="first">
        /// The first difference, in the reference picture's coordinates, or empty.
        /// </param>
        /// <returns>
        /// The number of different pixels.
        /// </returns>
        public int CountDifferences(C64ColourPicture reference, int shiftX, int shiftY, IReadOnlyList<C64ProgramLists.DotRange> leftOut, out string first)
        {
            first = string.Empty;
            int count = 0;
            for (int y = Math.Max(0, -shiftY); y < reference.Height && y + shiftY < Height; y++)
            {
                for (int x = Math.Max(0, -shiftX); x < reference.Width && x + shiftX < Width; x++)
                {
                    byte want = reference._colours[y * reference.Width + x];
                    byte got = _colours[(y + shiftY) * Width + x + shiftX];
                    if (want == got || Holds(leftOut, x, y)) continue;
                    if (count++ == 0) first = "x " + x + " y " + y + ": colour " + got + ", reference " + want;
                }
            }
            return count;
        }

        private static bool Holds(IReadOnlyList<C64ProgramLists.DotRange> ranges, int x, int y)
        {
            for (int i = 0; i < ranges.Count; i++)
            {
                if (ranges[i].Line == y && x >= ranges[i].First && x <= ranges[i].Last) return true;
            }
            return false;
        }

        private static byte ColourOf(uint rgb, uint[] palette)
        {
            for (int i = 0; i < 16; i++)
            {
                if ((palette[i] & 0xFFFFFF) == rgb) return (byte)i;
            }
            throw new InvalidDataException("colour " + rgb.ToString("X6") + " is not one of the 16");
        }

        // Undoes the five PNG row filters (PNG specification, section 9.2).
        private static byte[] Unfilter(MemoryStream packed, int stride, int height, int step)
        {
            packed.Position = 0;
            using ZLibStream unpack = new ZLibStream(packed, CompressionMode.Decompress);
            byte[] rows = new byte[stride * height];
            for (int y = 0; y < height; y++)
            {
                int filter = unpack.ReadByte();
                int row = y * stride;
                unpack.ReadExactly(rows, row, stride);
                for (int i = 0; i < stride; i++)
                {
                    int left = i >= step ? rows[row + i - step] : 0;
                    int up = y > 0 ? rows[row + i - stride] : 0;
                    int corner = i >= step && y > 0 ? rows[row + i - stride - step] : 0;
                    int add = filter switch
                    {
                        0 => 0,
                        1 => left,
                        2 => up,
                        3 => (left + up) / 2,
                        4 => Paeth(left, up, corner),
                        _ => throw new InvalidDataException("PNG row filter " + filter),
                    };
                    rows[row + i] = (byte)(rows[row + i] + add);
                }
            }
            return rows;
        }

        private static int Paeth(int left, int up, int corner)
        {
            int guess = left + up - corner;
            int byLeft = Math.Abs(guess - left);
            int byUp = Math.Abs(guess - up);
            int byCorner = Math.Abs(guess - corner);
            if (byLeft <= byUp && byLeft <= byCorner) return left;
            return byUp <= byCorner ? up : corner;
        }
    }
}
