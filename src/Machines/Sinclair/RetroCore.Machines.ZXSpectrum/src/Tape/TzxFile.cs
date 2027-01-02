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
    /// Reads tape files of the kind <c>.tzx</c>.
    /// </summary>
    /// <remarks>
    /// Layout from "TZX format", revision 1.20 of 19 December 2006. The file starts with <c>ZXTape!</c>, the byte
    /// <c>$1A</c> and a major and minor version; then blocks follow, each with an ID byte.
    /// <para><b>Blocks that are played</b></para>
    ///  - 10: standard speed data, with the pulse lengths of the ROM.
    ///  - 11: turbo speed data, with its own pulse lengths.
    ///  - 12: pure tone. 13: pulse sequence. 14: pure data.
    ///  - 15: direct recording. 18: CSW recording. 19: generalized data.
    ///  - 20: pause.
    /// <para><b>Blocks that steer the deck</b></para>
    ///  - 20 with a pause of 0: stop the tape. 2A: stop the tape if in 48K mode.
    ///  - 23: jump. 24 and 25: loop. 26 and 27: call and return. 2B: set signal level.
    /// <para><b>Blocks that are passed over</b></para>
    ///  - 21 and 22 (group), 30, 31, 32, 33, 35 (texts and information), 5A (glue).
    ///  - 28 (select): no list to choose from is shown; the tape plays on with the next block.
    ///  - 16 and 17 (Commodore 64 data), 34 (emulation info) and 40 (snapshot), which revision 1.20 calls deprecated.
    ///  - Any other ID, by the General Extension Rule: its length is in the four bytes after the ID.
    /// <para><b>Block numbers</b></para>
    /// Every block of the file, played or not, becomes one block of the tape, because jumps and calls count them all.
    /// </remarks>
    public static class TzxFile
    {
        private const int HeaderSize = 10;

        /// <summary>
        /// Says whether bytes start as a TZX file does.
        /// </summary>
        /// <param name="data">
        /// The bytes of a file.
        /// </param>
        /// <returns>
        /// True when the first eight bytes are <c>ZXTape!</c> and <c>$1A</c>.
        /// </returns>
        public static bool HasTzxMark(ReadOnlySpan<byte> data)
        {
            return data.Length >= HeaderSize && data.Slice(0, 8).SequenceEqual("ZXTape!\x1A"u8);
        }

        /// <summary>
        /// Reads a TZX file as the blocks a tape deck plays.
        /// </summary>
        /// <param name="data">
        /// The bytes of the file.
        /// </param>
        /// <returns>
        /// One block for each block of the file.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// The bytes do not start as a TZX file, or a block runs past the end of the file.
        /// </exception>
        /// <exception cref="NotSupportedException">
        /// The file has a major version other than 1.
        /// </exception>
        public static TapeBlock[] Read(ReadOnlySpan<byte> data)
        {
            if (!HasTzxMark(data))
            {
                throw new ArgumentException("A .tzx file starts with the text ZXTape! and the byte $1A; this one does not.", nameof(data));
            }
            if (data[8] != 1)
            {
                throw new NotSupportedException("The .tzx file has version " + data[8] + "." + data[9] + "; this program reads version 1.");
            }

            List<TapeBlock> blocks = new List<TapeBlock>();
            int at = HeaderSize;
            while (at < data.Length)
            {
                int start = at;
                int id = data[at++];
                blocks.Add(ReadBlock(id, data, ref at, blocks.Count).PlaceInFile(start, at - start));
            }
            return blocks.ToArray();
        }

        private static TapeBlock ReadBlock(int id, ReadOnlySpan<byte> data, ref int at, int number)
        {
            switch (id)
            {
                case 0x10:
                    {
                        ReadOnlySpan<byte> head = Take(data, ref at, 4, id, number);
                        int pause = Word(head, 0);
                        byte[] bytes = Take(data, ref at, Word(head, 2), id, number).ToArray();
                        return TapeGroupBlock.RomBlock(bytes, pause);
                    }

                case 0x11:
                    {
                        ReadOnlySpan<byte> head = Take(data, ref at, 18, id, number);
                        byte[] bytes = Take(data, ref at, Triple(head, 15), id, number).ToArray();
                        return TapeGroupBlock.TurboBlock(
                            bytes, Word(head, 0), Word(head, 10), Word(head, 2), Word(head, 4), Word(head, 6), Word(head, 8), head[12],
                            Word(head, 13), "turbo block, " + bytes.Length + " bytes");
                    }

                case 0x12:
                    {
                        ReadOnlySpan<byte> head = Take(data, ref at, 4, id, number);
                        return TapePulseBlock.Tone(Word(head, 0), Word(head, 2), "tone, " + Word(head, 2) + " pulses of " + Word(head, 0));
                    }

                case 0x13:
                    {
                        int count = Take(data, ref at, 1, id, number)[0];
                        ReadOnlySpan<byte> body = Take(data, ref at, count * 2, id, number);
                        int[] pulses = new int[count];
                        for (int i = 0; i < count; i++) pulses[i] = Word(body, i * 2);
                        return TapePulseBlock.Pulses(pulses, "pulses, " + count);
                    }

                case 0x14:
                    {
                        ReadOnlySpan<byte> head = Take(data, ref at, 10, id, number);
                        byte[] bytes = Take(data, ref at, Triple(head, 7), id, number).ToArray();
                        TapeBlock[] parts =
                        {
                            TapeDataBlock.TwoPulseBits(bytes, head[4], Word(head, 0), Word(head, 2), "data"),
                            TapePauseBlock.Milliseconds(Word(head, 5)),
                        };
                        return new TapeGroupBlock(parts, "pure data, " + bytes.Length + " bytes");
                    }

                case 0x15:
                    {
                        ReadOnlySpan<byte> head = Take(data, ref at, 8, id, number);
                        byte[] samples = Take(data, ref at, Triple(head, 5), id, number).ToArray();
                        TapeBlock[] parts =
                        {
                            new TapeSampleBlock(samples, head[4], Word(head, 0), "samples"),
                            TapePauseBlock.Milliseconds(Word(head, 2)),
                        };
                        return new TapeGroupBlock(parts, "direct recording, " + samples.Length + " bytes");
                    }

                case 0x18:
                    return ReadCswBlock(Counted(data, ref at, id, number), number);

                case 0x19:
                    return ReadGeneralized(Counted(data, ref at, id, number), number);

                case 0x20:
                    {
                        int pause = Word(Take(data, ref at, 2, id, number), 0);
                        if (pause == 0) return new TapeMarkBlock(TapeControl.Stop, 0, "stop the tape");
                        return TapePauseBlock.Milliseconds(pause);
                    }

                case 0x21:
                    {
                        int length = Take(data, ref at, 1, id, number)[0];
                        string name = Text(Take(data, ref at, length, id, number));
                        return new TapeMarkBlock("group: " + name).Named(name);
                    }

                case 0x22:
                    return new TapeMarkBlock("group end");

                case 0x23:
                    {
                        int offset = (short)Word(Take(data, ref at, 2, id, number), 0);
                        return new TapeMarkBlock(TapeControl.Jump, offset, "jump " + offset);
                    }

                case 0x24:
                    {
                        int times = Word(Take(data, ref at, 2, id, number), 0);
                        return new TapeMarkBlock(TapeControl.LoopStart, times, "loop " + times + " times");
                    }

                case 0x25:
                    return new TapeMarkBlock(TapeControl.LoopEnd, 0, "loop end");

                case 0x26:
                    {
                        int count = Word(Take(data, ref at, 2, id, number), 0);
                        ReadOnlySpan<byte> body = Take(data, ref at, count * 2, id, number);
                        int[] targets = new int[count];
                        for (int i = 0; i < count; i++) targets[i] = (short)Word(body, i * 2);
                        return TapeMarkBlock.Call(targets);
                    }

                case 0x27:
                    return new TapeMarkBlock(TapeControl.Return, 0, "return");

                case 0x28:
                    Take(data, ref at, Word(Take(data, ref at, 2, id, number), 0), id, number);
                    return new TapeMarkBlock("select block (no choice is shown)");

                case 0x2A:
                    Counted(data, ref at, id, number);
                    return new TapeMarkBlock(TapeControl.StopIf48K, 0, "stop the tape if in 48K mode");

                case 0x2B:
                    {
                        ReadOnlySpan<byte> body = Counted(data, ref at, id, number);
                        if (body.Length < 1) throw Short(id, number);
                        return TapeMarkBlock.SetLevel(body[0] != 0);
                    }

                case 0x30:
                    {
                        int length = Take(data, ref at, 1, id, number)[0];
                        string text = Text(Take(data, ref at, length, id, number));
                        return new TapeMarkBlock("text: " + text).Named(text);
                    }

                case 0x31:
                    {
                        ReadOnlySpan<byte> head = Take(data, ref at, 2, id, number);
                        return new TapeMarkBlock("message: " + Text(Take(data, ref at, head[1], id, number)));
                    }

                case 0x32:
                    Take(data, ref at, Word(Take(data, ref at, 2, id, number), 0), id, number);
                    return new TapeMarkBlock("archive info");

                case 0x33:
                    Take(data, ref at, Take(data, ref at, 1, id, number)[0] * 3, id, number);
                    return new TapeMarkBlock("hardware type");

                case 0x34:
                    Take(data, ref at, 8, id, number);
                    return new TapeMarkBlock("emulation info");

                case 0x35:
                    {
                        ReadOnlySpan<byte> head = Take(data, ref at, 20, id, number);
                        Take(data, ref at, checked((int)Math.Min(DoubleWord(head, 16), int.MaxValue)), id, number);
                        return new TapeMarkBlock("custom info: " + Text(head.Slice(0, 16)).TrimEnd());
                    }

                case 0x40:
                    {
                        ReadOnlySpan<byte> head = Take(data, ref at, 4, id, number);
                        Take(data, ref at, Triple(head, 1), id, number);
                        return new TapeMarkBlock("snapshot block (not loaded)");
                    }

                case 0x5A:
                    Take(data, ref at, 9, id, number);
                    return new TapeMarkBlock("glue");

                case 0x16:
                case 0x17:
                    {
                        // "Length of the WHOLE block including the data", with the length rule "[00,01,02,03]" and no
                        // "+04": the four bytes of the length count themselves.
                        if (at + 4 > data.Length) throw Short(id, number);
                        uint whole = DoubleWord(data, at);
                        if (whole < 4) throw Short(id, number);
                        Take(data, ref at, checked((int)Math.Min(whole, int.MaxValue)), id, number);
                        return new TapeMarkBlock("Commodore 64 data (not played)");
                    }

                default:
                    // "ALL custom blocks that will be added after version 1.10 will have the length of the block in
                    // first 4 bytes (long word) after the ID".
                    Counted(data, ref at, id, number);
                    return new TapeMarkBlock("block of kind $" + id.ToString("X2") + " (not known, passed over)");
            }
        }

        // ID 18: pause, sample rate, kind of packing, number of pulses, and the data of a CSW file.
        private static TapeBlock ReadCswBlock(ReadOnlySpan<byte> body, int number)
        {
            if (body.Length < 10) throw Short(0x18, number);
            int pause = Word(body, 0);
            int rate = Triple(body, 2);
            int packing = body[5];
            uint pulseCount = DoubleWord(body, 6);
            if (rate == 0)
            {
                throw new ArgumentException("Block " + (number + 1) + " of the .tzx file (CSW recording) has a sample rate of 0.", nameof(body));
            }
            uint[] pulses = CswFile.ReadPulses(body.Slice(10), packing, pulseCount);
            TapeBlock[] parts =
            {
                new TapeRunLengthBlock(pulses, rate, TapeStartLevel.Current, "pulses"),
                TapePauseBlock.Milliseconds(pause),
            };
            return new TapeGroupBlock(parts, "CSW recording, " + pulses.Length + " pulses at " + rate + " Hz");
        }

        // ID 19: a table of pilot and sync symbols with their runs, a table of data symbols with their stream, a pause.
        private static TapeBlock ReadGeneralized(ReadOnlySpan<byte> body, int number)
        {
            const int Id = 0x19;
            if (body.Length < 14) throw Short(Id, number);
            int pause = Word(body, 0);
            uint pilotSymbols = DoubleWord(body, 2);
            int pilotMaxPulses = body[6];
            int pilotTableSize = body[7] == 0 ? 256 : body[7];
            uint dataSymbols = DoubleWord(body, 8);
            int dataMaxPulses = body[12];
            int dataTableSize = body[13] == 0 ? 256 : body[13];
            int at = 14;

            List<TapeBlock> parts = new List<TapeBlock>(3);
            if (pilotSymbols > 0)
            {
                TapeSymbol[] table = ReadSymbols(body, ref at, pilotTableSize, pilotMaxPulses, number);
                if (pilotSymbols > (uint)((body.Length - at) / 3)) throw Short(Id, number);
                int[] symbols = new int[pilotSymbols];
                int[] counts = new int[pilotSymbols];
                for (int i = 0; i < symbols.Length; i++)
                {
                    symbols[i] = body[at];
                    counts[i] = Word(body, at + 1);
                    at += 3;
                    if (symbols[i] >= table.Length)
                    {
                        throw new ArgumentException(
                            "Block " + (number + 1) + " of the .tzx file uses pilot symbol " + symbols[i] + ", and its table has " + table.Length + ".",
                            nameof(body));
                    }
                }
                parts.Add(TapeSymbolBlock.Runs(table, symbols, counts, "pilot and sync"));
            }

            if (dataSymbols > 0)
            {
                TapeSymbol[] table = ReadSymbols(body, ref at, dataTableSize, dataMaxPulses, number);
                long bits = (long)TapeSymbolBlock.BitsPerSymbol(dataTableSize) * dataSymbols;
                long bytes = (bits + 7) / 8;
                if (bytes > body.Length - at) throw Short(Id, number);
                byte[] stream = body.Slice(at, (int)bytes).ToArray();
                parts.Add(TapeSymbolBlock.Stream(table, stream, dataSymbols, "data"));
            }

            parts.Add(TapePauseBlock.Milliseconds(pause));
            return new TapeGroupBlock(parts.ToArray(), "generalized data, " + pilotSymbols + " pilot and " + dataSymbols + " data symbols");
        }

        // SYMDEF[count]: a flag byte and maxPulses words each; "shorter waves are terminated by a zero-length pulse".
        private static TapeSymbol[] ReadSymbols(ReadOnlySpan<byte> body, ref int at, int count, int maxPulses, int number)
        {
            int size = 1 + (2 * maxPulses);
            if ((long)count * size > body.Length - at) throw Short(0x19, number);
            TapeSymbol[] table = new TapeSymbol[count];
            for (int i = 0; i < count; i++)
            {
                int used = 0;
                while (used < maxPulses && Word(body, at + 1 + (used * 2)) != 0) used++;
                int[] pulses = new int[used];
                for (int p = 0; p < used; p++) pulses[p] = Word(body, at + 1 + (p * 2));
                table[i] = new TapeSymbol(body[at] & 3, pulses);
                at += size;
            }
            return table;
        }

        // A block that follows the extension rule: four bytes of length, then the body.
        private static ReadOnlySpan<byte> Counted(ReadOnlySpan<byte> data, ref int at, int id, int number)
        {
            uint length = DoubleWord(Take(data, ref at, 4, id, number), 0);
            if (length > (uint)(data.Length - at)) throw Short(id, number);
            return Take(data, ref at, (int)length, id, number);
        }

        private static ReadOnlySpan<byte> Take(ReadOnlySpan<byte> data, ref int at, int count, int id, int number)
        {
            if (count < 0 || count > data.Length - at) throw Short(id, number);
            ReadOnlySpan<byte> part = data.Slice(at, count);
            at += count;
            return part;
        }

        private static ArgumentException Short(int id, int number)
        {
            return new ArgumentException(
                "Block " + (number + 1) + " of the .tzx file (kind $" + id.ToString("X2") + ") runs past the end of the file.", "data");
        }

        private static string Text(ReadOnlySpan<byte> bytes)
        {
            return Encoding.ASCII.GetString(bytes);
        }

        private static int Word(ReadOnlySpan<byte> data, int offset) => data[offset] | (data[offset + 1] << 8);

        private static int Triple(ReadOnlySpan<byte> data, int offset) => data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16);

        private static uint DoubleWord(ReadOnlySpan<byte> data, int offset)
        {
            return (uint)(data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16)) | ((uint)data[offset + 3] << 24);
        }
    }
}
