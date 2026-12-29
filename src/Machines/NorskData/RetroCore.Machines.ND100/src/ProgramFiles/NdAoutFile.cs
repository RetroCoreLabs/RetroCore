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
using System.Text;

namespace RetroCore.Machines.ND100.ProgramFiles
{
    /// <summary>
    /// One entry of the symbol table of an ND-100 a.out file.
    /// </summary>
    public readonly struct NdAoutSymbol
    {
        /// <summary>
        /// Gets the name as it stands in the file.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// Gets the type: the low byte of the type word.
        /// </summary>
        public byte Type { get; }

        /// <summary>
        /// Gets the high byte of the type word: for a source line the low eight bits of its number.
        /// </summary>
        public byte Description { get; }

        /// <summary>
        /// Gets the value: for most types a word address.
        /// </summary>
        public ushort Value { get; }

        /// <summary>
        /// Creates an entry.
        /// </summary>
        /// <param name="name">
        /// The name.
        /// </param>
        /// <param name="type">
        /// The type word.
        /// </param>
        /// <param name="value">
        /// The value.
        /// </param>
        public NdAoutSymbol(string name, ushort type, ushort value)
        {
            Name = name;
            Type = (byte)type;
            Description = (byte)(type >> 8);
            Value = value;
        }
    }

    /// <summary>
    /// The parts of an ND-100 a.out file, as the linker <c>nd100-ld</c> writes it.
    /// </summary>
    /// <remarks>
    /// <para><b>Layout</b></para>
    /// Eight 16-bit words: magic number, sizes of code, data, cleared data and symbol table, start
    /// address, size of the zero page, flag. Then code, data, the relocation words for both, the symbol
    /// table (eight bytes an entry) and the names. All sizes count 16-bit words.
    /// <para><b>Order of the bytes</b></para>
    /// The linker writes the low byte of a word first, or the high byte first with its option
    /// <c>--big-endian</c>. The magic number tells which. The four-byte numbers (place of a name) have the
    /// same order.
    /// </remarks>
    public sealed class NdAoutFile
    {
        /// <summary>
        /// Code and data in one address space (407 octal).
        /// </summary>
        public const ushort MagicOneSpace = 0x107;

        /// <summary>
        /// Code and data in an address space each (411 octal).
        /// </summary>
        public const ushort MagicSplit = 0x109;

        private const int HeaderBytes = 16;
        private const int SymbolBytes = 8;

        private NdAoutFile()
        {
        }

        /// <summary>
        /// Gets a value indicating whether code and data have an address space each.
        /// </summary>
        public bool IsSplit { get; private set; }

        /// <summary>
        /// Gets the code, high byte of each word first.
        /// </summary>
        public byte[] Code { get; private set; } = Array.Empty<byte>();

        /// <summary>
        /// Gets the data, high byte of each word first.
        /// </summary>
        public byte[] Data { get; private set; } = Array.Empty<byte>();

        /// <summary>
        /// Gets the number of words to clear after the data.
        /// </summary>
        public int ClearedWords { get; private set; }

        /// <summary>
        /// Gets the word address the program starts at.
        /// </summary>
        public ushort Start { get; private set; }

        /// <summary>
        /// Gets the symbol table.
        /// </summary>
        public IReadOnlyList<NdAoutSymbol> Symbols { get; private set; } = Array.Empty<NdAoutSymbol>();

        /// <summary>
        /// Tells by the first two bytes whether a file is an ND-100 a.out file, of any kind.
        /// </summary>
        /// <remarks>
        /// The kinds are 405, 407, 410, 411, 430 and 431 octal. The size must also be large enough for
        /// what the header names, because other files can begin with the same two bytes.
        /// </remarks>
        /// <param name="file">
        /// The file.
        /// </param>
        /// <returns>
        /// True when it is one.
        /// </returns>
        public static bool Recognises(ReadOnlySpan<byte> file)
        {
            if (file.Length < HeaderBytes) return false;
            if (!TryGetOrder(file, out bool lowFirst)) return false;
            int words = Word(file, 2, lowFirst) + Word(file, 4, lowFirst) + Word(file, 8, lowFirst);
            return file.Length >= HeaderBytes + (words * 2);
        }

        /// <summary>
        /// Takes a file apart.
        /// </summary>
        /// <param name="file">
        /// The file.
        /// </param>
        /// <returns>
        /// Its parts.
        /// </returns>
        /// <exception cref="InvalidDataException">
        /// Not an a.out file, cut short, or of a kind that needs an operating system to load it.
        /// </exception>
        public static NdAoutFile Parse(ReadOnlySpan<byte> file)
        {
            if (file.Length < HeaderBytes || !TryGetOrder(file, out bool lowFirst)) throw new InvalidDataException("Not an ND-100 a.out file.");
            ushort magic = Word(file, 0, lowFirst);
            if (magic != MagicOneSpace && magic != MagicSplit)
            {
                throw new InvalidDataException("An ND-100 a.out file of kind " + Convert.ToString(magic, 8)
                    + " (octal) cannot be loaded; the kinds that can are 407 (one address space) and 411 (code and data apart).");
            }

            int codeWords = Word(file, 2, lowFirst);
            int dataWords = Word(file, 4, lowFirst);
            int symbolBytes = Word(file, 8, lowFirst) * 2;
            int zeroPageWords = Word(file, 12, lowFirst);
            if (zeroPageWords != 0) throw new InvalidDataException("The a.out file has a zero page, which the ND-100 does not have.");

            int code = HeaderBytes;
            int data = code + (codeWords * 2);
            int relocation = data + (dataWords * 2);
            if (file.Length < relocation) throw new InvalidDataException("The a.out file is cut short: its code and data need " + relocation + " bytes, it has " + file.Length + ".");

            NdAoutFile result = new NdAoutFile
            {
                IsSplit = magic == MagicSplit,
                Code = HighByteFirst(file.Slice(code, codeWords * 2), lowFirst),
                Data = HighByteFirst(file.Slice(data, dataWords * 2), lowFirst),
                ClearedWords = Word(file, 6, lowFirst),
                Start = Word(file, 10, lowFirst),
            };

            // Flag 0: the relocation words are there, one for each word of code and data.
            bool hasRelocation = Word(file, 14, lowFirst) == 0;
            int symbols = relocation + (hasRelocation ? (codeWords + dataWords) * 2 : 0);
            if (symbolBytes > 0) result.Symbols = ReadSymbols(file, symbols, symbolBytes, lowFirst);
            return result;
        }

        private static NdAoutSymbol[] ReadSymbols(ReadOnlySpan<byte> file, int start, int length, bool lowFirst)
        {
            if (file.Length < start + length) throw new InvalidDataException("The a.out file is cut short: its symbol table ends outside the file.");
            ReadOnlySpan<byte> names = file.Slice(start + length);
            NdAoutSymbol[] symbols = new NdAoutSymbol[length / SymbolBytes];
            for (int i = 0; i < symbols.Length; i++)
            {
                ReadOnlySpan<byte> entry = file.Slice(start + (i * SymbolBytes), SymbolBytes);
                uint place = lowFirst ? BinaryPrimitives.ReadUInt32LittleEndian(entry) : BinaryPrimitives.ReadUInt32BigEndian(entry);
                symbols[i] = new NdAoutSymbol(NameAt(names, place), Word(entry, 4, lowFirst), Word(entry, 6, lowFirst));
            }
            return symbols;
        }

        private static string NameAt(ReadOnlySpan<byte> names, uint place)
        {
            if (place >= (uint)names.Length) return string.Empty;
            ReadOnlySpan<byte> name = names.Slice((int)place);
            int end = name.IndexOf((byte)0);
            return Encoding.Latin1.GetString(end < 0 ? name : name.Slice(0, end));
        }

        private static bool TryGetOrder(ReadOnlySpan<byte> file, out bool lowFirst)
        {
            lowFirst = true;
            if (IsMagic(Word(file, 0, true))) return true;
            lowFirst = false;
            return IsMagic(Word(file, 0, false));
        }

        private static bool IsMagic(ushort word) => word is 0x105 or MagicOneSpace or 0x108 or MagicSplit or 0x118 or 0x119;

        private static ushort Word(ReadOnlySpan<byte> bytes, int at, bool lowFirst)
        {
            return lowFirst ? BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(at)) : BinaryPrimitives.ReadUInt16BigEndian(bytes.Slice(at));
        }

        // The ND-100 keeps the high byte of a word at the lower byte address.
        private static byte[] HighByteFirst(ReadOnlySpan<byte> words, bool lowFirst)
        {
            byte[] bytes = words.ToArray();
            if (!lowFirst) return bytes;
            for (int i = 0; i < bytes.Length; i += 2)
            {
                (bytes[i], bytes[i + 1]) = (bytes[i + 1], bytes[i]);
            }
            return bytes;
        }
    }
}
