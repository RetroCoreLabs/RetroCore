//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace RetroCore.Machines.ZXSpectrum.Tape
{
    /// <summary>
    /// Reads tape files of the kind <c>.csw</c> (Compressed Square Wave), versions 1 and 2.
    /// </summary>
    /// <remarks>
    /// Layout from "CSW - Compressed Square Wave", format revision 2.00 of 1 August 2003, chapters "CSW-2 file format"
    /// and "Old CSW v1.01 file format".
    /// <para><b>Both versions</b></para>
    /// The text <c>Compressed Square Wave</c> (22 bytes), the byte <c>$1A</c>, then major and minor version.
    /// <para><b>Version 2</b></para>
    ///  - <c>$19</c>: sample rate, four bytes. <c>$1D</c>: number of pulses, four bytes.
    ///  - <c>$21</c>: packing, 1 for RLE and 2 for Z-RLE. <c>$22</c>: bit 0 set when the signal starts high.
    ///  - <c>$23</c>: length of a header extension. <c>$24</c>: 16 bytes with the name of the program that made it.
    ///  - <c>$34</c> and the extension length: the data.
    /// <para><b>Version 1</b></para>
    ///  - <c>$19</c>: sample rate, two bytes. <c>$1B</c>: packing, always 1. <c>$1C</c>: bit 0 set when the signal
    ///    starts high. <c>$1D</c>: three bytes not used. <c>$20</c>: the data.
    /// <para><b>The data</b></para>
    /// RLE: one byte for each pulse with its length in samples; a byte 0 is followed by the length in four bytes.
    /// Z-RLE: the same bytes, packed with deflate as the zlib library does it.
    /// </remarks>
    public static class CswFile
    {
        /// <summary>
        /// Packing kind RLE.
        /// </summary>
        public const int Rle = 1;

        /// <summary>
        /// Packing kind Z-RLE: RLE packed once more with zlib.
        /// </summary>
        public const int ZRle = 2;

        private const int SignatureSize = 23;
        private const int Version1DataAt = 0x20;
        private const int Version2HeaderSize = 0x34;

        /// <summary>
        /// Says whether bytes start as a CSW file does.
        /// </summary>
        /// <param name="data">
        /// The bytes of a file.
        /// </param>
        /// <returns>
        /// True when the first 23 bytes are <c>Compressed Square Wave</c> and <c>$1A</c>.
        /// </returns>
        public static bool HasCswMark(ReadOnlySpan<byte> data)
        {
            return data.Length >= SignatureSize + 2 && data.Slice(0, SignatureSize).SequenceEqual("Compressed Square Wave\x1A"u8);
        }

        /// <summary>
        /// Reads a CSW file as the one block a tape deck plays.
        /// </summary>
        /// <param name="data">
        /// The bytes of the file.
        /// </param>
        /// <returns>
        /// One block with all pulses of the file.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// The bytes do not start as a CSW file, the header is cut short, the sample rate is 0, the packing is of a
        /// kind the version does not have, or the data cannot be unpacked.
        /// </exception>
        /// <exception cref="NotSupportedException">
        /// The file has a major version other than 1 or 2.
        /// </exception>
        public static TapeBlock[] Read(ReadOnlySpan<byte> data)
        {
            if (!HasCswMark(data))
            {
                throw new ArgumentException("A .csw file starts with the text Compressed Square Wave and the byte $1A; this one does not.", nameof(data));
            }

            int major = data[0x17];
            int rate;
            int packing;
            bool startsHigh;
            uint pulseCount;
            ReadOnlySpan<byte> packed;
            if (major == 2)
            {
                if (data.Length < Version2HeaderSize) throw new ArgumentException("The header of the .csw file is cut short.", nameof(data));
                uint rate32 = DoubleWord(data, 0x19);
                rate = rate32 > int.MaxValue ? 0 : (int)rate32;
                pulseCount = DoubleWord(data, 0x1D);
                packing = data[0x21];
                startsHigh = (data[0x22] & 1) != 0;
                int dataAt = Version2HeaderSize + data[0x23];
                if (dataAt > data.Length) throw new ArgumentException("The header of the .csw file is cut short.", nameof(data));
                packed = data.Slice(dataAt);
            }
            else if (major == 1)
            {
                if (data.Length < Version1DataAt) throw new ArgumentException("The header of the .csw file is cut short.", nameof(data));
                rate = data[0x19] | (data[0x1A] << 8);
                packing = data[0x1B];
                startsHigh = (data[0x1C] & 1) != 0;
                pulseCount = 0;   // version 1 does not say; the data runs to the end of the file
                packed = data.Slice(Version1DataAt);
                if (packing != Rle)
                {
                    throw new ArgumentException("The .csw file of version 1 has packing kind " + packing + "; version 1 has only kind 1 (RLE).", nameof(data));
                }
            }
            else
            {
                throw new NotSupportedException("The .csw file has version " + major + "." + data[0x18] + "; this program reads versions 1 and 2.");
            }

            if (rate == 0)
            {
                throw new ArgumentException("The .csw file has a sample rate of 0.", nameof(data));
            }
            uint[] pulses = ReadPulses(packed, packing, pulseCount);

            // The recording is the whole file: one block from the first byte to the last.
            return new TapeBlock[]
            {
                new TapeRunLengthBlock(
                    pulses, rate, startsHigh ? TapeStartLevel.High : TapeStartLevel.Low,
                    "CSW recording, " + pulses.Length + " pulses at " + rate + " Hz").PlaceInFile(0, data.Length),
            };
        }

        /// <summary>
        /// Unpacks the pulse lengths of CSW data.
        /// </summary>
        /// <param name="packed">
        /// The data as the file holds it.
        /// </param>
        /// <param name="packing">
        /// <see cref="Rle"/> or <see cref="ZRle"/>.
        /// </param>
        /// <param name="pulseCount">
        /// How many pulses the header says there are, or 0 when it does not say. When the data holds more, the rest is
        /// dropped; when it holds fewer, those are given.
        /// </param>
        /// <returns>
        /// The length of each pulse, in samples.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// The packing kind is not 1 or 2, or Z-RLE data cannot be unpacked.
        /// </exception>
        public static uint[] ReadPulses(ReadOnlySpan<byte> packed, int packing, uint pulseCount)
        {
            byte[] rle;
            if (packing == Rle)
            {
                rle = packed.ToArray();
            }
            else if (packing == ZRle)
            {
                try
                {
                    using MemoryStream source = new MemoryStream(packed.ToArray(), writable: false);
                    using ZLibStream unpack = new ZLibStream(source, CompressionMode.Decompress);
                    using MemoryStream plain = new MemoryStream();
                    unpack.CopyTo(plain);
                    rle = plain.ToArray();
                }
                catch (InvalidDataException ex)
                {
                    throw new ArgumentException("The Z-RLE data of the CSW recording cannot be unpacked: " + ex.Message, nameof(packed), ex);
                }
            }
            else
            {
                throw new ArgumentException("The CSW recording has packing kind " + packing + "; only 1 (RLE) and 2 (Z-RLE) exist.", nameof(packing));
            }

            List<uint> pulses = new List<uint>(rle.Length);
            int at = 0;
            while (at < rle.Length && (pulseCount == 0 || (uint)pulses.Count < pulseCount))
            {
                uint length = rle[at++];
                if (length == 0)
                {
                    // "Pulse lengths greater than 0xFF (255) are represented as byte 0x00 followed by the duration
                    // represented on 4 bytes". A zero cut off at the end of the data is dropped.
                    if (at + 4 > rle.Length) break;
                    length = DoubleWord(rle, at);
                    at += 4;
                }
                pulses.Add(length);
            }
            return pulses.ToArray();
        }

        private static uint DoubleWord(ReadOnlySpan<byte> data, int offset)
        {
            return (uint)(data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16)) | ((uint)data[offset + 3] << 24);
        }
    }
}
