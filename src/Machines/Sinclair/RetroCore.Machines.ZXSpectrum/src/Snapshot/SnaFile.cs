//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;

namespace RetroCore.Machines.ZXSpectrum.Snapshot
{
    /// <summary>
    /// Reads and writes saved game files of the kind <c>.sna</c>, for the 48K and for the 128K.
    /// </summary>
    /// <remarks>
    /// Layout from the comp.sys.sinclair FAQ, "File Formats" (World of Spectrum, formats.htm revision 1.13 of
    /// 18 September 2005), section "SNA Format".
    /// <para><b>The 27 bytes at the start</b></para>
    ///  - 0: I.
    ///  - 1: HL', DE', BC', AF', two bytes each, low byte first.
    ///  - 9: HL, DE, BC, IY, IX.
    ///  - 19: bit 2 is IFF2.
    ///  - 20: R.
    ///  - 21: AF, SP.
    ///  - 25: interrupt mode, 0 to 2.
    ///  - 26: border colour, 0 to 7.
    /// <para><b>48K, 49179 bytes</b></para>
    /// The 49152 bytes of <c>$4000</c> to <c>$FFFF</c> follow. The program counter is not in the file: it lies on the
    /// stack, and "a RETN command is required to start the program".
    /// <para><b>128K, 131103 or 147487 bytes</b></para>
    /// After the same 49179 bytes (banks 5, 2 and the bank that is at <c>$C000</c>) come the program counter, the last
    /// value of port <c>$7FFD</c>, a byte that is 1 when the TR-DOS ROM is switched in, and the banks not yet given, in
    /// rising order. When bank 5 or 2 is at <c>$C000</c> that bank is in the file twice and the file is 16 KB longer.
    /// </remarks>
    public static class SnaFile
    {
        /// <summary>
        /// Length of a 48K file: 27 bytes and 48 KB of memory.
        /// </summary>
        public const int Size48K = HeaderSize + 3 * SpectrumSnapshot.BankSize;

        /// <summary>
        /// Length of a 128K file in which the bank at <c>$C000</c> is neither 5 nor 2.
        /// </summary>
        public const int Size128K = Size48K + ExtraHeaderSize + 5 * SpectrumSnapshot.BankSize;

        /// <summary>
        /// Length of a 128K file in which bank 5 or 2 is at <c>$C000</c>, and so in the file twice.
        /// </summary>
        public const int Size128KLong = Size128K + SpectrumSnapshot.BankSize;

        private const int HeaderSize = 27;
        private const int ExtraHeaderSize = 4;
        private const int Iff2Bit = 0x04;

        /// <summary>
        /// Says whether bytes have the length of a <c>.sna</c> file; the format has no other mark.
        /// </summary>
        /// <param name="data">
        /// The bytes of a file.
        /// </param>
        /// <returns>
        /// True for one of the three lengths.
        /// </returns>
        public static bool HasSnaLength(ReadOnlySpan<byte> data)
        {
            return data.Length == Size48K || data.Length == Size128K || data.Length == Size128KLong;
        }

        /// <summary>
        /// Reads a <c>.sna</c> file.
        /// </summary>
        /// <param name="data">
        /// The bytes of the file.
        /// </param>
        /// <returns>
        /// The state. For a 48K file the program counter is taken off the stack and the stack pointer is two higher than
        /// in the file, as after the RETN the format asks for.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// <paramref name="data"/> has none of the three lengths, or holds an interrupt mode above 2.
        /// </exception>
        /// <exception cref="NotSupportedException">
        /// The file was made with the TR-DOS ROM switched in; that needs a Beta Disk interface.
        /// </exception>
        public static SpectrumSnapshot Read(ReadOnlySpan<byte> data)
        {
            if (!HasSnaLength(data))
            {
                throw new ArgumentException(
                    "A .sna file is " + Size48K + ", " + Size128K + " or " + Size128KLong + " bytes long, not " + data.Length + ".",
                    nameof(data));
            }

            bool is128K = data.Length != Size48K;
            SpectrumSnapshot state = new SpectrumSnapshot(is128K ? SpectrumSnapshotModel.Spectrum128K : SpectrumSnapshotModel.Spectrum48K);
            state.I = data[0];
            state.AltHL = Word(data, 1);
            state.AltDE = Word(data, 3);
            state.AltBC = Word(data, 5);
            state.AltAF = Word(data, 7);
            state.HL = Word(data, 9);
            state.DE = Word(data, 11);
            state.BC = Word(data, 13);
            state.IY = Word(data, 15);
            state.IX = Word(data, 17);
            // The file has only IFF2, which the FAQ calls "for all practical purposes ... the interrupt-enabled flag":
            // both flip-flops get it.
            state.IFF2 = (data[19] & Iff2Bit) != 0;
            state.IFF1 = state.IFF2;
            state.R = data[20];
            state.AF = Word(data, 21);
            state.SP = Word(data, 23);
            if (data[25] > 2)
            {
                throw new ArgumentException("The .sna file has interrupt mode " + data[25] + "; only 0, 1 and 2 exist.", nameof(data));
            }
            state.InterruptMode = data[25];
            state.Border = data[26] & 0x07;

            if (is128K)
            {
                Read128K(data, state);
            }
            else
            {
                state.SetBank(5, data.Slice(HeaderSize, SpectrumSnapshot.BankSize));
                state.SetBank(2, data.Slice(HeaderSize + SpectrumSnapshot.BankSize, SpectrumSnapshot.BankSize));
                state.SetBank(0, data.Slice(HeaderSize + 2 * SpectrumSnapshot.BankSize, SpectrumSnapshot.BankSize));

                // The RETN: the program counter comes off the stack. The two bytes stay in memory as they are; the FAQ
                // tells of a trick that sets them to zero for some files, and does not say when it is right.
                int low = state.ReadMemory(state.SP);
                int high = state.ReadMemory((state.SP + 1) & 0xFFFF);
                state.PC = (ushort)(low | (high << 8));
                state.SP = (ushort)(state.SP + 2);
            }
            return state;
        }

        /// <summary>
        /// Writes a state as a <c>.sna</c> file: 49179 bytes for a 48K, 131103 or 147487 bytes for a 128K.
        /// </summary>
        /// <param name="state">
        /// The state.
        /// </param>
        /// <returns>
        /// The bytes of the file.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// <paramref name="state"/> is null.
        /// </exception>
        /// <exception cref="NotSupportedException">
        /// The state is of a 48K and its stack pointer is below <c>$4002</c>: the format keeps the program counter on the
        /// stack, and the two bytes would lie in the ROM. Or the state is of a 16K, which the format has no way to name,
        /// or of a +2A or a +3, whose port <c>$1FFD</c> the format has no place for.
        /// </exception>
        public static byte[] Write(SpectrumSnapshot state)
        {
            ArgumentNullException.ThrowIfNull(state);
            if (state.Is16K)
            {
                // The format has no place for the model: the file would be one of a 48K, and it keeps the program
                // counter on the stack, which on a 16K can point above the memory.
                throw new NotSupportedException(
                    "A .sna file cannot say that it comes from a ZX Spectrum 16K; it would be a saved game of a 48K. Save as .z80 or .szx.");
            }
            if (state.HasPlus3Paging)
            {
                // The 128K form has one byte for port $7FFD and no place for port $1FFD, which picks two of the four
                // ROMs and the memory maps of RAM only. A file without it would start in the wrong ROM.
                throw new NotSupportedException(
                    "A .sna file has no place for port $1FFD of the ZX Spectrum +2A and +3, so the machine could not be set up from it. Save as .z80 or .szx.");
            }
            bool is128K = state.HasPaging;
            int top = state.TopBank;
            bool topTwice = is128K && (top == 5 || top == 2);
            byte[] file = new byte[is128K ? (topTwice ? Size128KLong : Size128K) : Size48K];

            ushort stackPointer = state.SP;
            if (!is128K)
            {
                if (stackPointer < 0x4002)
                {
                    throw new NotSupportedException(
                        "A 48K .sna file keeps the program counter on the stack, and the stack pointer is $" + stackPointer.ToString("X4")
                        + ", so the two bytes would lie in the ROM. Save as .z80 or .szx.");
                }
                stackPointer = (ushort)(stackPointer - 2);
            }

            file[0] = state.I;
            PutWord(file, 1, state.AltHL);
            PutWord(file, 3, state.AltDE);
            PutWord(file, 5, state.AltBC);
            PutWord(file, 7, state.AltAF);
            PutWord(file, 9, state.HL);
            PutWord(file, 11, state.DE);
            PutWord(file, 13, state.BC);
            PutWord(file, 15, state.IY);
            PutWord(file, 17, state.IX);
            // The one flag of the file is read back into both flip-flops, so it holds IFF1: whether interrupts are on.
            file[19] = (byte)(state.IFF1 ? Iff2Bit : 0);
            file[20] = state.R;
            PutWord(file, 21, state.AF);
            PutWord(file, 23, stackPointer);
            file[25] = (byte)state.InterruptMode;
            file[26] = (byte)(state.Border & 0x07);

            state.Bank(5).CopyTo(file.AsSpan(HeaderSize));
            state.Bank(2).CopyTo(file.AsSpan(HeaderSize + SpectrumSnapshot.BankSize));
            state.Bank(top).CopyTo(file.AsSpan(HeaderSize + 2 * SpectrumSnapshot.BankSize));

            if (!is128K)
            {
                // The program counter goes on the stack, in the copy only: the state itself is not changed.
                PutStackByte(file, stackPointer, (byte)state.PC);
                PutStackByte(file, (ushort)(stackPointer + 1), (byte)(state.PC >> 8));
                return file;
            }

            PutWord(file, Size48K, state.PC);
            file[Size48K + 2] = state.Port7FFD;
            file[Size48K + 3] = 0;   // the TR-DOS ROM is not switched in: there is no Beta Disk interface
            int at = Size48K + ExtraHeaderSize;
            for (int bank = 0; bank < SpectrumSnapshot.BankCount; bank++)
            {
                if (bank == 5 || bank == 2 || bank == top) continue;
                state.Bank(bank).CopyTo(file.AsSpan(at));
                at += SpectrumSnapshot.BankSize;
            }
            return file;
        }

        private static void Read128K(ReadOnlySpan<byte> data, SpectrumSnapshot state)
        {
            state.PC = Word(data, Size48K);
            state.Port7FFD = data[Size48K + 2];
            if (data[Size48K + 3] != 0)
            {
                throw new NotSupportedException(
                    "The .sna file was saved with the TR-DOS ROM switched in. That needs a Beta Disk interface, which this machine does not have.");
            }

            int top = state.TopBank;
            bool topTwice = top == 5 || top == 2;
            if ((data.Length == Size128KLong) != topTwice)
            {
                throw new ArgumentException(
                    "The .sna file says bank " + top + " is at $C000, and its length of " + data.Length + " bytes does not fit that.",
                    nameof(data));
            }

            state.SetBank(5, data.Slice(HeaderSize, SpectrumSnapshot.BankSize));
            state.SetBank(2, data.Slice(HeaderSize + SpectrumSnapshot.BankSize, SpectrumSnapshot.BankSize));
            // The third 16 KB is what the processor saw at $C000. When that is bank 5 or 2 it is the same bank again; the
            // first copy is used, and the FAQ does not say which one counts if they differ.
            if (!topTwice)
            {
                state.SetBank(top, data.Slice(HeaderSize + 2 * SpectrumSnapshot.BankSize, SpectrumSnapshot.BankSize));
            }

            int at = Size48K + ExtraHeaderSize;
            for (int bank = 0; bank < SpectrumSnapshot.BankCount; bank++)
            {
                if (bank == 5 || bank == 2 || bank == top) continue;
                state.SetBank(bank, data.Slice(at, SpectrumSnapshot.BankSize));
                at += SpectrumSnapshot.BankSize;
            }
        }

        private static ushort Word(ReadOnlySpan<byte> data, int offset)
        {
            return BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset, 2));
        }

        private static void PutWord(byte[] file, int offset, ushort value)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(offset, 2), value);
        }

        // A byte of the 48K memory image in the file, by its address in the machine.
        private static void PutStackByte(byte[] file, ushort address, byte value)
        {
            if (address >= 0x4000) file[HeaderSize + address - 0x4000] = value;
        }
    }
}
