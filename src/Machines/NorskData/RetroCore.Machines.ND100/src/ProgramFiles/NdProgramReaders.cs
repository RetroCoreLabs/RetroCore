//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#nullable enable

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using RetroCore.Common.Format;
using RetroCore.Machines.ND100.Utilities.FileLoader;

namespace RetroCore.Machines.ND100.ProgramFiles
{
    /// <summary>
    /// Reads an ND-100 a.out file as a program.
    /// </summary>
    /// <remarks>
    /// In a file of the split kind code and data each begin at address 0 of their own address space.
    /// </remarks>
    [ProgramFileFormat("ND-100 a.out", Extensions = new[] { ".out" }, Processors = new[] { "ND-100" })]
    public sealed class NdAoutProgramReader : ProgramFileReader
    {
        /// <inheritdoc/>
        public override bool Recognises(ReadOnlySpan<byte> file) => NdAoutFile.Recognises(file);

        /// <inheritdoc/>
        public override ProgramImage Read(byte[] file)
        {
            NdAoutFile aout = NdAoutFile.Parse(file);
            ProgramImage image = new ProgramImage(Format.Name, bytesPerAddress: 2) { EntryPoint = aout.Start, Processor = "ND-100" };
            ulong dataBytes = (ulong)(aout.Data.Length + (aout.ClearedWords * 2));
            image.Add(new ProgramPart(0, aout.Code, (ulong)aout.Code.Length, aout.IsSplit ? ProgramSpace.Code : ProgramSpace.Any));
            if (dataBytes > 0)
            {
                image.Add(new ProgramPart(
                    aout.IsSplit ? 0 : (ulong)(aout.Code.Length / 2),
                    aout.Data,
                    dataBytes,
                    aout.IsSplit ? ProgramSpace.Data : ProgramSpace.Any));
            }
            return image;
        }
    }

    /// <summary>
    /// Reads a file in ND boot format (BPUN) as a program.
    /// </summary>
    /// <remarks>
    /// <para><b>The text before the "!"</b></para>
    /// It is a small loader for the operator's console: a location followed by "/", the words to put there,
    /// and at the end the location again. The loader's last two words are a jump (125001 octal) and the
    /// address it jumps to when the program is in memory, so that word is where the program starts.
    /// </remarks>
    [ProgramFileFormat("BPUN", Extensions = new[] { ".bpun" }, Processors = new[] { "ND-100" })]
    public sealed class BpunProgramReader : ProgramFileReader
    {
        /// <inheritdoc/>
        public override bool Recognises(ReadOnlySpan<byte> file)
        {
            // Paper tape: the high bit of each character is parity.
            bool hasDigits = false;
            for (int i = 0; i < file.Length; i++)
            {
                int c = file[i] & 0x7F;
                if (c == '!') return hasDigits;
                if (c >= '0' && c <= '7') hasDigits = true;
                else if (c != '/' && c != '\r' && c != '\n' && c != 0) return false;
            }
            return false;
        }

        /// <inheritdoc/>
        public override ProgramImage Read(byte[] file)
        {
            BPUN bpun = new BPUN();
            bool whole;
            try
            {
                whole = bpun.LoadBPUN(file);
            }
            catch (OverflowException)
            {
                whole = false;
            }
            if (!whole || bpun.Code == null) throw new InvalidDataException("The BPUN file is cut short or damaged.");
            if (!bpun.IsFloMon && bpun.Checksum != bpun.CalculatedChecksum)
            {
                throw new InvalidDataException("The check sum of the BPUN file is wrong: the file says " + Octal(bpun.Checksum) + ", its words add up to " + Octal(bpun.CalculatedChecksum) + " (octal).");
            }

            ProgramImage image = new ProgramImage(Format.Name, bytesPerAddress: 2) { EntryPoint = bpun.Boot, Processor = "ND-100" };
            byte[] code = bpun.Code.ToArray();
            image.Add(new ProgramPart(bpun.Address, code, (ulong)code.Length, ProgramSpace.Any));
            return image;
        }

        private static string Octal(int value) => Convert.ToString(value, 8).PadLeft(6, '0');
    }

    /// <summary>
    /// Reads a SINTRAN program file (PROG).
    /// </summary>
    /// <remarks>
    /// <para><b>Layout</b></para>
    /// A block of 256 words, high byte first: start address, restart address, first and last address of
    /// bank 1, first and last address of bank 2. Bank 1 follows at byte 512, bank 2 at byte 131584 (the block
    /// and 64K words). Bank 2 is there when its last address is not below its first and the seventh word is
    /// 0; that is the test SINTRAN III makes.
    /// <para><b>Recognising one</b></para>
    /// The file has no mark. The header must fit the file: the start address inside bank 1, and the file
    /// long enough for its banks. Ask for the file's name too before trusting it.
    /// </remarks>
    [ProgramFileFormat("PROG", Extensions = new[] { ".prog" }, Processors = new[] { "ND-100" })]
    public sealed class ProgProgramReader : ProgramFileReader
    {
        private const int Bank1Start = 512;
        private const int Bank2Start = 131584;

        /// <inheritdoc/>
        public override bool Recognises(ReadOnlySpan<byte> file)
        {
            if (file.Length <= Bank1Start) return false;
            int start = Word(file, 0);
            int first = Word(file, 2);
            int last = Word(file, 3);
            return first <= start && start <= last && file.Length >= Bank1Start + (Words(first, last) * 2);
        }

        /// <inheritdoc/>
        public override ProgramImage Read(byte[] file)
        {
            if (!Recognises(file)) throw new InvalidDataException("Not a whole PROG file: its first words do not fit its length.");
            ProgramImage image = new ProgramImage(Format.Name, bytesPerAddress: 2) { EntryPoint = (ulong)Word(file, 0), Processor = "ND-100" };

            int first2 = Word(file, 4);
            int last2 = Word(file, 5);
            bool hasBank2 = last2 >= first2 && Word(file, 6) == 0;
            AddBank(image, file, Bank1Start, Word(file, 2), Word(file, 3), hasBank2 ? ProgramSpace.Code : ProgramSpace.Any);
            if (hasBank2) AddBank(image, file, Bank2Start, first2, last2, ProgramSpace.Data);
            return image;
        }

        private static void AddBank(ProgramImage image, byte[] file, int from, int first, int last, ProgramSpace space)
        {
            int length = Words(first, last) * 2;
            if (file.Length < from + length) throw new InvalidDataException("The PROG file is cut short: it needs " + (from + length) + " bytes and has " + file.Length + ".");
            image.Add(new ProgramPart((ulong)first, file.AsMemory(from, length), (ulong)length, space));
        }

        private static int Words(int first, int last) => last - first + 1;

        private static int Word(ReadOnlySpan<byte> file, int index) => BinaryPrimitives.ReadUInt16BigEndian(file.Slice(index * 2));
    }

    /// <summary>
    /// The program files an ND-100 takes.
    /// </summary>
    public static class NdProgramFiles
    {
        // Told apart by what is in the file.
        private static readonly ProgramFileReader[] s_marked =
        {
            new NdAoutProgramReader(),
            new BpunProgramReader(),
            new SRecordProgramReader(),
            new IntelHexProgramReader(),
        };

        private static readonly ProgProgramReader s_prog = new ProgProgramReader();

        /// <summary>
        /// Finds the reader for a file.
        /// </summary>
        /// <param name="path">
        /// The file's name, or null when it has none. A PROG file is only taken for one when its name ends in
        /// PROG, because nothing in the file says so.
        /// </param>
        /// <param name="file">
        /// The file.
        /// </param>
        /// <returns>
        /// The reader, or null for a file in none of the formats.
        /// </returns>
        public static ProgramFileReader? FindReader(string? path, ReadOnlySpan<byte> file)
        {
            ProgramFileReader? marked = ProgramFileReader.Find(s_marked, file);
            if (marked != null) return marked;
            return path != null && path.EndsWith("PROG", StringComparison.OrdinalIgnoreCase) ? s_prog : null;
        }
    }
}
