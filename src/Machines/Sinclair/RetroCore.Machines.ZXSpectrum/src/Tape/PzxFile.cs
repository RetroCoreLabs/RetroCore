//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;

namespace RetroCore.Machines.ZXSpectrum.Tape
{
    /// <summary>
    /// Reads tape files of the kind <c>.pzx</c>.
    /// </summary>
    /// <remarks>
    /// Layout from "PZX file format version 1.0" (pzx.txt). The file is a row of blocks, each with a tag of four
    /// letters and a length of four bytes, low byte first. The first block is <c>PZXT</c> with the version.
    /// <para><b>Blocks</b></para>
    ///  - <c>PULS</c>: pulses, each with a number of repeats; the level is low at the start of the block.
    ///  - <c>DATA</c>: bits, with the pulses of a 0 and of a 1, the level of the first pulse and a tail pulse.
    ///  - <c>PAUS</c>: one pulse of a given level.
    ///  - <c>STOP</c>: stops the tape, always or only on a 48K.
    ///  - <c>PZXT</c> and <c>BRWS</c> hold texts; a block with any other tag is passed over, as the description asks
    ///    for a block that a program does not understand.
    /// </remarks>
    public static class PzxFile
    {
        private const int BlockHeaderSize = 8;

        /// <summary>
        /// Says whether bytes start as a PZX file does, with the tag <c>PZXT</c>.
        /// </summary>
        /// <param name="data">
        /// The bytes of a file.
        /// </param>
        /// <returns>
        /// True when the first four bytes are <c>PZXT</c>.
        /// </returns>
        public static bool HasPzxMark(ReadOnlySpan<byte> data)
        {
            return data.Length >= BlockHeaderSize && data.Slice(0, 4).SequenceEqual("PZXT"u8);
        }

        /// <summary>
        /// Reads a PZX file as the blocks a tape deck plays.
        /// </summary>
        /// <param name="data">
        /// The bytes of the file.
        /// </param>
        /// <returns>
        /// One block for each block of the file.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// The bytes do not start as a PZX file, or a block runs past the end of the file or is cut short.
        /// </exception>
        /// <exception cref="NotSupportedException">
        /// The file has a major version other than 1.
        /// </exception>
        public static TapeBlock[] Read(ReadOnlySpan<byte> data)
        {
            if (!HasPzxMark(data))
            {
                throw new ArgumentException("A .pzx file starts with the letters PZXT; this one does not.", nameof(data));
            }

            List<TapeBlock> blocks = new List<TapeBlock>();
            int at = 0;
            while (at < data.Length)
            {
                if (at + BlockHeaderSize > data.Length)
                {
                    throw new ArgumentException("The .pzx file ends inside the header of block " + (blocks.Count + 1) + ".", nameof(data));
                }
                ReadOnlySpan<byte> tag = data.Slice(at, 4);
                uint size = DoubleWord(data, at + 4);
                at += BlockHeaderSize;
                if (size > (uint)(data.Length - at))
                {
                    throw new ArgumentException(
                        "Block " + (blocks.Count + 1) + " of the .pzx file (" + Encoding.ASCII.GetString(tag) + ") runs past the end of the file.",
                        nameof(data));
                }
                ReadOnlySpan<byte> body = data.Slice(at, (int)size);
                int start = at - BlockHeaderSize;
                int before = blocks.Count;
                at += (int)size;

                if (tag.SequenceEqual("PZXT"u8))
                {
                    // "Any implementation should accept only files whose major version it implements and reject
                    // anything else", and "not only in case of the first block".
                    if (body.Length < 2) throw Cut("PZXT", blocks.Count);
                    if (body[0] != 1)
                    {
                        throw new NotSupportedException("The .pzx file has version " + body[0] + "." + body[1] + "; this program reads version 1.");
                    }
                    blocks.Add(new TapeMarkBlock("tape: " + FirstText(body.Slice(2))));
                }
                else if (tag.SequenceEqual("PULS"u8))
                {
                    blocks.Add(ReadPulses(body, blocks.Count));
                }
                else if (tag.SequenceEqual("DATA"u8))
                {
                    blocks.Add(ReadData(body, blocks.Count));
                }
                else if (tag.SequenceEqual("PAUS"u8))
                {
                    if (body.Length < 4) throw Cut("PAUS", blocks.Count);
                    uint value = DoubleWord(body, 0);
                    blocks.Add(new TapePauseBlock(
                        (int)(value & 0x7FFFFFFF), (value & 0x80000000) != 0 ? TapeStartLevel.High : TapeStartLevel.Low, "pause"));
                }
                else if (tag.SequenceEqual("STOP"u8))
                {
                    // "1 48k only, other always"; "any implementation should treat any value it doesn't understand as 0".
                    if (body.Length < 2) throw Cut("STOP", blocks.Count);
                    bool only48K = (body[0] | (body[1] << 8)) == 1;
                    blocks.Add(new TapeMarkBlock(
                        only48K ? TapeControl.StopIf48K : TapeControl.Stop, 0, only48K ? "stop the tape if on a 48K" : "stop the tape"));
                }
                else if (tag.SequenceEqual("BRWS"u8))
                {
                    // "The text is the single line describing this target" of a jump ("PZX file format", BRWS).
                    string point = Encoding.ASCII.GetString(body);
                    blocks.Add(new TapeMarkBlock("browse point: " + point).Named(point));
                }
                else
                {
                    blocks.Add(new TapeMarkBlock("block " + Encoding.ASCII.GetString(tag) + " (not known, passed over)"));
                }
                for (int i = before; i < blocks.Count; i++) blocks[i].PlaceInFile(start, at - start);
            }
            return blocks.ToArray();
        }

        // PULS, by the pseudocode of the description: an optional repeat count (bit 15 set), then a duration of 15
        // bits, or of 31 bits in two words when bit 15 of the first is set.
        private static TapeBlock ReadPulses(ReadOnlySpan<byte> body, int number)
        {
            List<int> counts = new List<int>();
            List<int> durations = new List<int>();
            int at = 0;
            while (at < body.Length)
            {
                int count = 1;
                int duration = Word(body, ref at, number);
                if (duration > 0x8000)
                {
                    count = duration & 0x7FFF;
                    duration = Word(body, ref at, number);
                }
                if (duration >= 0x8000)
                {
                    duration &= 0x7FFF;
                    duration <<= 16;
                    duration |= Word(body, ref at, number);
                }
                counts.Add(count);
                durations.Add(duration);
            }
            return new TapePulseBlock(counts.ToArray(), durations.ToArray(), TapeStartLevel.Low, "pulses, " + counts.Count + " runs");
        }

        private static TapeBlock ReadData(ReadOnlySpan<byte> body, int number)
        {
            if (body.Length < 8) throw Cut("DATA", number);
            uint count = DoubleWord(body, 0);
            long bits = count & 0x7FFFFFFF;
            bool high = (count & 0x80000000) != 0;
            int tail = body[4] | (body[5] << 8);
            int zeroCount = body[6];
            int oneCount = body[7];
            int at = 8;
            long bytes = (bits + 7) / 8;
            if ((2L * (zeroCount + oneCount)) + bytes > body.Length - at) throw Cut("DATA", number);

            int[] zero = new int[zeroCount];
            for (int i = 0; i < zeroCount; i++) zero[i] = Word(body, ref at, number);
            int[] one = new int[oneCount];
            for (int i = 0; i < oneCount; i++) one[i] = Word(body, ref at, number);
            byte[] stream = body.Slice(at, (int)bytes).ToArray();
            return new TapeDataBlock(stream, bits, zero, one, high ? TapeStartLevel.High : TapeStartLevel.Low, tail, "data, " + bits + " bits");
        }

        // The texts of PZXT are strings that end with a zero byte; the first is the title.
        private static string FirstText(ReadOnlySpan<byte> body)
        {
            int end = body.IndexOf((byte)0);
            if (end < 0) end = body.Length;
            return Encoding.ASCII.GetString(body.Slice(0, end));
        }

        private static int Word(ReadOnlySpan<byte> body, ref int at, int number)
        {
            if (at + 2 > body.Length) throw Cut("PULS or DATA", number);
            int value = body[at] | (body[at + 1] << 8);
            at += 2;
            return value;
        }

        private static ArgumentException Cut(string tag, int number)
        {
            return new ArgumentException("Block " + (number + 1) + " of the .pzx file (" + tag + ") is cut short.", "data");
        }

        private static uint DoubleWord(ReadOnlySpan<byte> data, int offset)
        {
            return (uint)(data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16)) | ((uint)data[offset + 3] << 24);
        }
    }
}
