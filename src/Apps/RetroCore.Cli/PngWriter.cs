//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.IO.Compression;

namespace RetroCore.Cli
{
    /// <summary>
    /// Minimal, dependency-free PNG encoder for host screenshots. Writes a
    /// non-interlaced, 8-bit-per-channel RGBA (colour type 6) image using a
    /// single <c>IDAT</c> chunk. The deflate stream is produced by the BCL's
    /// <see cref="ZLibStream"/> (RFC 1950 zlib wrapper — exactly what PNG
    /// <c>IDAT</c> expects); chunk CRCs use a hand-rolled CRC-32 so no
    /// <c>System.IO.Hashing</c> package is pulled in.
    /// </summary>
    /// <remarks>
    /// This lives in the SDL3 host (not the cross-host Cli framework) because
    /// it exists solely to serialise <c>SDL_RenderReadPixels</c> output for the
    /// <c>host.screenshot</c> debug command. It is debug / test infrastructure.
    /// </remarks>
    internal static class PngWriter
    {
        /// <summary>CRC-32 lookup table (IEEE polynomial 0xEDB88320), built once.</summary>
        private static readonly uint[] CrcTable = BuildCrcTable();

        /// <summary>8-byte PNG file signature.</summary>
        private static readonly byte[] Signature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        /// <summary>
        /// Encode <paramref name="rgba"/> as a PNG file at <paramref name="path"/>.
        /// </summary>
        /// <param name="path">Absolute destination path. Overwritten if it exists.</param>
        /// <param name="width">Image width in pixels.</param>
        /// <param name="height">Image height in pixels.</param>
        /// <param name="rgba">
        /// Pixel data, <c>width * height * 4</c> bytes, row-major, top row first,
        /// each pixel as four bytes in R, G, B, A order.
        /// </param>
        public static void Write(string path, int width, int height, ReadOnlySpan<byte> rgba)
        {
            int stride = width * 4;

            // Build the raw (pre-deflate) stream: every scanline is prefixed
            // with a single filter-type byte (0 = None — we do not filter).
            byte[] raw = new byte[height * (stride + 1)];
            int dst = 0;
            for (int y = 0; y < height; y++)
            {
                raw[dst++] = 0; // filter type: None
                rgba.Slice(y * stride, stride).CopyTo(raw.AsSpan(dst, stride));
                dst += stride;
            }

            // zlib-compress the raw scanlines into the IDAT payload.
            byte[] idat;
            using (MemoryStream ms = new MemoryStream())
            {
                using (ZLibStream zs = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                {
                    zs.Write(raw, 0, raw.Length);
                }
                idat = ms.ToArray();
            }

            using FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write);
            fs.Write(Signature, 0, Signature.Length);

            // IHDR — 13 bytes: width, height, bit depth, colour type,
            // compression, filter, interlace.
            byte[] ihdr = new byte[13];
            WriteBigEndian32(ihdr, 0, (uint)width);
            WriteBigEndian32(ihdr, 4, (uint)height);
            ihdr[8] = 8;  // bit depth per channel
            ihdr[9] = 6;  // colour type 6 = truecolour with alpha (RGBA)
            ihdr[10] = 0; // compression method: deflate
            ihdr[11] = 0; // filter method: adaptive
            ihdr[12] = 0; // interlace method: none
            WriteChunk(fs, "IHDR", ihdr, ihdr.Length);

            WriteChunk(fs, "IDAT", idat, idat.Length);
            WriteChunk(fs, "IEND", Array.Empty<byte>(), 0);
        }

        /// <summary>Write a single PNG chunk: length, 4-char type, data, CRC-32.</summary>
        /// <param name="fs">Destination stream.</param>
        /// <param name="type">Four-character ASCII chunk type (e.g. "IHDR").</param>
        /// <param name="data">Chunk payload.</param>
        /// <param name="length">Number of valid bytes in <paramref name="data"/>.</param>
        private static void WriteChunk(FileStream fs, string type, byte[] data, int length)
        {
            byte[] len = new byte[4];
            WriteBigEndian32(len, 0, (uint)length);
            fs.Write(len, 0, 4);

            byte[] typeBytes = new byte[4];
            for (int i = 0; i < 4; i++) typeBytes[i] = (byte)type[i];
            fs.Write(typeBytes, 0, 4);

            if (length > 0) fs.Write(data, 0, length);

            // CRC covers the type bytes followed by the data bytes.
            uint crc = 0xFFFFFFFFu;
            crc = UpdateCrc(crc, typeBytes, 4);
            crc = UpdateCrc(crc, data, length);
            crc ^= 0xFFFFFFFFu;

            byte[] crcBytes = new byte[4];
            WriteBigEndian32(crcBytes, 0, crc);
            fs.Write(crcBytes, 0, 4);
        }

        /// <summary>Fold <paramref name="count"/> bytes of <paramref name="data"/> into a running CRC-32.</summary>
        /// <param name="crc">Running CRC accumulator (pre-conditioned with 0xFFFFFFFF).</param>
        /// <param name="data">Source bytes.</param>
        /// <param name="count">Number of bytes to fold in.</param>
        /// <returns>The updated CRC accumulator (not yet final-XORed).</returns>
        private static uint UpdateCrc(uint crc, byte[] data, int count)
        {
            for (int i = 0; i < count; i++)
            {
                crc = CrcTable[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
            }
            return crc;
        }

        /// <summary>Store <paramref name="value"/> big-endian into <paramref name="buffer"/> at <paramref name="offset"/>.</summary>
        /// <param name="buffer">Destination buffer.</param>
        /// <param name="offset">Byte offset to write the first (most-significant) byte.</param>
        /// <param name="value">32-bit value to store.</param>
        private static void WriteBigEndian32(byte[] buffer, int offset, uint value)
        {
            buffer[offset] = (byte)(value >> 24);
            buffer[offset + 1] = (byte)(value >> 16);
            buffer[offset + 2] = (byte)(value >> 8);
            buffer[offset + 3] = (byte)value;
        }

        /// <summary>Build the IEEE 802.3 CRC-32 lookup table.</summary>
        /// <returns>A 256-entry table indexed by the low byte of the running CRC.</returns>
        private static uint[] BuildCrcTable()
        {
            uint[] table = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++)
                {
                    c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                }
                table[n] = c;
            }
            return table;
        }
    }
}
