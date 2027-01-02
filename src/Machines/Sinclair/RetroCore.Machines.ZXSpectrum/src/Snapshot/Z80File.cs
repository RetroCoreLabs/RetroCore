//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.IO;

namespace RetroCore.Machines.ZXSpectrum.Snapshot
{
    /// <summary>
    /// Reads saved game files of the kind <c>.z80</c> in their versions 1, 2 and 3, and writes version 3.
    /// </summary>
    /// <remarks>
    /// Layout from "Z80 File Format" (World of Spectrum, z80format.htm revision 1.12 of 5 July 2004).
    /// <para><b>The 30 bytes at the start, all versions</b></para>
    ///  - 0: A, F. 2: BC. 4: HL. 6: program counter; 0 marks a file of version 2 or 3. 8: stack pointer.
    ///  - 10: I. 11: R, bit 7 not used.
    ///  - 12: bit 0 is bit 7 of R, bits 1 to 3 the border colour, bit 5 says the memory is packed (version 1 only). The
    ///    value 255 is read as 1.
    ///  - 13: DE. 15: BC'. 17: DE'. 19: HL'. 21: A'. 22: F'. 23: IY. 25: IX.
    ///  - 27: IFF1, 0 for interrupts off. 28: IFF2.
    ///  - 29: bits 0 and 1 are the interrupt mode; the other bits are settings of the program that wrote the file.
    /// <para><b>Version 1</b></para>
    /// The 48 KB of <c>$4000</c> to <c>$FFFF</c> follow, packed when bit 5 of byte 12 is set and then ended by
    /// <c>00 ED ED 00</c>.
    /// <para><b>Versions 2 and 3</b></para>
    /// A second header follows, whose first word is its length: 23 for version 2, 54 or 55 for version 3. Then memory
    /// blocks of 16 KB, each with a length word (<c>$FFFF</c> for 16384 bytes not packed) and a page number.
    /// <para><b>The +2A and the +3</b></para>
    /// Hardware number 7 is the +3 and 13 the +2A; bit 7 of byte 37 makes "any +3 machine" a +2A. The value of port
    /// <c>$1FFD</c> is byte 86, which only a second header of 55 bytes has. A file of a +2A or a +3 without it is
    /// refused, because the memory map cannot be known; such a machine is written with the 55 bytes, as number 7 and,
    /// for the +2A, with bit 7 of byte 37.
    /// <para><b>Packing</b></para>
    /// <c>ED ED count value</c> stands for a byte repeated. Only runs of five or more are packed, but a run of two or
    /// more <c>ED</c> bytes always is, and the byte straight after a single <c>ED</c> is never the start of a run.
    /// </remarks>
    public static class Z80File
    {
        private const int BaseHeaderSize = 30;
        private const int Version2ExtraSize = 23;
        private const int Version3ExtraSize = 54;
        private const int Version3LongExtraSize = 55;
        private const int BlockHeaderSize = 3;
        private const int NotPacked = 0xFFFF;
        private const byte Escape = 0xED;

        // Offsets in the second header, from the start of the file.
        private const int ExtraLengthAt = 30;
        private const int ProgramCounterAt = 32;
        private const int HardwareAt = 34;
        private const int Port7FFDAt = 35;
        private const int Interface1RomAt = 36;
        private const int OptionsAt = 37;
        private const int SoundSelectedAt = 38;
        private const int SoundRegistersAt = 39;
        private const int LowTStateAt = 55;
        private const int HighTStateAt = 57;
        private const int MgtRomAt = 59;
        private const int MultifaceRomAt = 60;

        // "** 86 1 Last OUT to port 0x1ffd", "present only if the word at position 30 is 55".
        private const int Port1FFDAt = 86;

        // Byte 34, values "other emulators have extended the .z80 format" with: "7 Spectrum +3", "13 Spectrum +2A".
        private const int HardwarePlus3 = 7;
        private const int HardwarePlus2A = 13;

        // Byte 37.
        private const int SoundInUseBit = 0x04;
        private const int FullerBoxBit = 0x40;
        private const int ModifyHardwareBit = 0x80;

        // "In these 1/200s intervals, the low T state counter counts down from 17471 to 0 (17726 in 128K modes)".
        private const int QuarterFrame48K = 17472;
        private const int QuarterFrame128K = 17727;

        /// <summary>
        /// Says whether bytes can be a <c>.z80</c> file. The format has no mark of its own, so this looks at what must
        /// be true of each version.
        /// </summary>
        /// <param name="data">
        /// The bytes of a file.
        /// </param>
        /// <returns>
        /// True when the lengths in the file fit a file of version 1, 2 or 3.
        /// </returns>
        public static bool HasZ80Shape(ReadOnlySpan<byte> data)
        {
            if (data.Length <= BaseHeaderSize) return false;
            if (Word(data, 6) != 0)
            {
                // Version 1: not packed it has one length only; packed it ends with the end mark.
                bool packed = (FlagByte(data) & 0x20) != 0;
                if (!packed) return data.Length == BaseHeaderSize + 3 * SpectrumSnapshot.BankSize;
                return data.Length >= BaseHeaderSize + 4 && data.Slice(data.Length - 4).SequenceEqual(EndMark);
            }

            if (data.Length < BaseHeaderSize + 2) return false;
            int extra = Word(data, ExtraLengthAt);
            if (extra != Version2ExtraSize && extra != Version3ExtraSize && extra != Version3LongExtraSize) return false;

            // Every block must lie inside the file, and the blocks must end where the file ends.
            int at = BaseHeaderSize + 2 + extra;
            if (at >= data.Length) return false;
            while (at < data.Length)
            {
                if (at + BlockHeaderSize > data.Length) return false;
                int length = Word(data, at);
                at += BlockHeaderSize + (length == NotPacked ? SpectrumSnapshot.BankSize : length);
            }
            return at == data.Length;
        }

        /// <summary>
        /// Reads a <c>.z80</c> file of version 1, 2 or 3.
        /// </summary>
        /// <param name="data">
        /// The bytes of the file.
        /// </param>
        /// <returns>
        /// The state. A memory page the file does not hold is all zeros.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// <paramref name="data"/> is not a <c>.z80</c> file: too short, a second header of a length no version has, or
        /// a memory block that runs past the end.
        /// </exception>
        /// <exception cref="NotSupportedException">
        /// The file is for a machine or an add-on that is not built; the message names it.
        /// </exception>
        public static SpectrumSnapshot Read(ReadOnlySpan<byte> data)
        {
            if (data.Length <= BaseHeaderSize)
            {
                throw new ArgumentException("A .z80 file starts with 30 bytes of registers; this one is " + data.Length + " bytes long.", nameof(data));
            }

            ushort programCounter = Word(data, 6);
            if (programCounter != 0)
            {
                SpectrumSnapshot old = new SpectrumSnapshot(SpectrumSnapshotModel.Spectrum48K);
                ReadBaseHeader(data, old);
                old.PC = programCounter;
                ReadVersion1Memory(data, old);
                return old;
            }

            if (data.Length < BaseHeaderSize + 2)
            {
                throw new ArgumentException("The .z80 file ends inside its second header.", nameof(data));
            }
            int extra = Word(data, ExtraLengthAt);
            if (extra != Version2ExtraSize && extra != Version3ExtraSize && extra != Version3LongExtraSize)
            {
                throw new ArgumentException(
                    "The second header of the .z80 file is " + extra + " bytes long; version 2 has 23 and version 3 has 54 or 55.", nameof(data));
            }
            int memoryAt = BaseHeaderSize + 2 + extra;
            if (data.Length < memoryAt)
            {
                throw new ArgumentException("The .z80 file ends inside its second header.", nameof(data));
            }

            bool version3 = extra != Version2ExtraSize;
            SpectrumSnapshotModel model = ModelOf(data[HardwareAt], version3, data[OptionsAt], out string? dropped);
            RefuseAddOns(data, version3, model);

            SpectrumSnapshot state = new SpectrumSnapshot(model);
            state.DroppedAddOn = dropped;
            ReadBaseHeader(data, state);
            state.PC = Word(data, ProgramCounterAt);
            if (state.HasPaging)
            {
                state.Port7FFD = data[Port7FFDAt];
                state.HasSoundRegisters = true;
            }
            else
            {
                state.HasSoundRegisters = (data[OptionsAt] & SoundInUseBit) != 0;
            }
            if (state.HasPlus3Paging)
            {
                if (extra != Version3LongExtraSize)
                {
                    throw new NotSupportedException(
                        "The .z80 file is for the ZX Spectrum " + (model == SpectrumSnapshotModel.SpectrumPlus3 ? "+3" : "+2A")
                        + " and does not hold the value of port $1FFD (its second header is " + extra
                        + " bytes long, not 55), so the memory map of the machine cannot be set up.");
                }
                state.Port1FFD = data[Port1FFDAt];
            }
            if (state.HasSoundRegisters)
            {
                state.SoundRegisterSelected = data[SoundSelectedAt];
                data.Slice(SoundRegistersAt, SpectrumSnapshot.SoundRegisterCount).CopyTo(state.SoundRegisters);
            }
            if (version3)
            {
                state.FrameTState = FrameTStateOf(Word(data, LowTStateAt), data[HighTStateAt], state.HasPaging);
            }

            ReadBlocks(data, memoryAt, state);
            return state;
        }

        /// <summary>
        /// Writes a state as a <c>.z80</c> file of version 3, with packed memory blocks.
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
        public static byte[] Write(SpectrumSnapshot state)
        {
            ArgumentNullException.ThrowIfNull(state);
            bool is128K = state.HasPaging;

            // A +2A and a +3 get the header of 55 bytes, the only one with a place for port $1FFD.
            int extra = state.HasPlus3Paging ? Version3LongExtraSize : Version3ExtraSize;

            using MemoryStream file = new MemoryStream();
            Span<byte> header = stackalloc byte[BaseHeaderSize + 2 + extra];
            header.Clear();
            header[0] = (byte)(state.AF >> 8);
            header[1] = (byte)state.AF;
            PutWord(header, 2, state.BC);
            PutWord(header, 4, state.HL);
            PutWord(header, 6, 0);   // 0 here marks version 2 or 3; the program counter is at 32
            PutWord(header, 8, state.SP);
            header[10] = state.I;
            header[11] = (byte)(state.R & 0x7F);
            header[12] = (byte)(((state.R >> 7) & 1) | ((state.Border & 0x07) << 1));
            PutWord(header, 13, state.DE);
            PutWord(header, 15, state.AltBC);
            PutWord(header, 17, state.AltDE);
            PutWord(header, 19, state.AltHL);
            header[21] = (byte)(state.AltAF >> 8);
            header[22] = (byte)state.AltAF;
            PutWord(header, 23, state.IY);
            PutWord(header, 25, state.IX);
            header[27] = (byte)(state.IFF1 ? 1 : 0);
            header[28] = (byte)(state.IFF2 ? 1 : 0);
            // Bits 2 to 7 are settings of the program that made the format (issue 2 keyboard, double interrupts, video
            // synchronisation, its joystick choice). They are written as 0; bits 6 and 7 as 0 mean its cursor joystick.
            header[29] = (byte)(state.InterruptMode & 0x03);

            PutWord(header, ExtraLengthAt, (ushort)extra);
            PutWord(header, ProgramCounterAt, state.PC);
            header[HardwareAt] = (byte)(state.HasPlus3Paging ? HardwarePlus3 : is128K ? 4 : 0);   // version 3: 0 is 48k, 4 is 128k
            header[Port7FFDAt] = is128K ? state.Port7FFD : (byte)0;
            if (state.HasPlus3Paging) header[Port1FFDAt] = state.Port1FFD;
            // Bit 0 (R register emulation) and bit 1 (LDIR emulation) are settings of the program that made the format;
            // they are written as 1 because this machine counts R and does LDIR as the processor does.
            // Bit 7: "any 48K machine becomes a 16K machine, any 128K machines becomes a +2". The table of byte 34 also
            // has the number 12 for the +2, added by other programs; the bit is written instead, because a reader that
            // does not know it still loads the file, as a 128. The same for the +2A: "any +3 machine becomes a +2A".
            bool modified = state.Is16K || state.Model == SpectrumSnapshotModel.SpectrumPlus2 || state.Model == SpectrumSnapshotModel.SpectrumPlus2A;
            header[OptionsAt] = (byte)(0x03 | (state.HasSoundRegisters && !is128K ? SoundInUseBit : 0) | (modified ? ModifyHardwareBit : 0));
            if (state.HasSoundRegisters)
            {
                header[SoundSelectedAt] = state.SoundRegisterSelected;
                state.SoundRegisters.AsSpan(0, SpectrumSnapshot.SoundRegisterCount).CopyTo(header.Slice(SoundRegistersAt));
            }
            if (state.FrameTState != SpectrumSnapshot.FrameTStateUnknown)
            {
                int quarter = is128K ? QuarterFrame128K : QuarterFrame48K;
                int inFrame = state.FrameTState % (quarter * 4);
                PutWord(header, LowTStateAt, (ushort)(quarter - 1 - (inFrame % quarter)));
                header[HighTStateAt] = (byte)(((inFrame / quarter) + 3) & 3);
            }
            file.Write(header);

            if (is128K)
            {
                for (int bank = 0; bank < SpectrumSnapshot.BankCount; bank++)
                {
                    WriteBlock(file, bank + 3, state.Bank(bank));
                }
            }
            else if (state.Is16K)
            {
                // "In 48K mode, pages 4,5 and 8 are saved", and the text names no other rule for a 16K. Pages 4 and 5
                // are addresses where a 16K has no memory: they are written full of $FF, so a reader that does not know
                // the bit for the 16K gets a whole 48K file.
                byte[] noMemory = new byte[SpectrumSnapshot.BankSize];
                noMemory.AsSpan().Fill(0xFF);
                WriteBlock(file, 4, noMemory);
                WriteBlock(file, 5, noMemory);
                WriteBlock(file, 8, state.Bank(5));
            }
            else
            {
                WriteBlock(file, 4, state.Bank(2));
                WriteBlock(file, 5, state.Bank(0));
                WriteBlock(file, 8, state.Bank(5));
            }
            return file.ToArray();
        }

        /// <summary>
        /// Packs bytes the way a <c>.z80</c> file does.
        /// </summary>
        /// <param name="plain">
        /// The bytes to pack.
        /// </param>
        /// <returns>
        /// The packed bytes, without an end mark.
        /// </returns>
        public static byte[] Pack(ReadOnlySpan<byte> plain)
        {
            using MemoryStream packed = new MemoryStream(plain.Length);
            int at = 0;
            bool afterSingleEscape = false;
            while (at < plain.Length)
            {
                byte value = plain[at];
                int run = 1;
                while (at + run < plain.Length && plain[at + run] == value && run < 255) run++;

                // "Every byte directly following a single ED is not taken into a block".
                if (afterSingleEscape)
                {
                    packed.WriteByte(value);
                    at++;
                    afterSingleEscape = value == Escape;
                    continue;
                }

                if (run >= 5 || (value == Escape && run >= 2))
                {
                    packed.WriteByte(Escape);
                    packed.WriteByte(Escape);
                    packed.WriteByte((byte)run);
                    packed.WriteByte(value);
                    at += run;
                    afterSingleEscape = false;
                    continue;
                }

                packed.WriteByte(value);
                at++;
                afterSingleEscape = value == Escape;
            }
            return packed.ToArray();
        }

        /// <summary>
        /// Unpacks bytes that a <c>.z80</c> file holds packed.
        /// </summary>
        /// <param name="packed">
        /// The packed bytes, without an end mark.
        /// </param>
        /// <param name="plain">
        /// Where the bytes go. Bytes of it that the packed data does not reach are left as they are.
        /// </param>
        /// <returns>
        /// How many bytes were written to <paramref name="plain"/>.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// The packed data holds more bytes than <paramref name="plain"/> has room for.
        /// </exception>
        public static int Unpack(ReadOnlySpan<byte> packed, Span<byte> plain)
        {
            int from = 0;
            int to = 0;
            while (from < packed.Length)
            {
                if (from + 3 < packed.Length && packed[from] == Escape && packed[from + 1] == Escape)
                {
                    int count = packed[from + 2];
                    byte value = packed[from + 3];
                    if (to + count > plain.Length)
                    {
                        throw new ArgumentException("The packed memory of the .z80 file is longer than the memory it is for.", nameof(packed));
                    }
                    plain.Slice(to, count).Fill(value);
                    to += count;
                    from += 4;
                    continue;
                }

                if (to >= plain.Length)
                {
                    throw new ArgumentException("The packed memory of the .z80 file is longer than the memory it is for.", nameof(packed));
                }
                plain[to++] = packed[from++];
            }
            return to;
        }

        // The end mark of the packed memory of version 1.
        private static ReadOnlySpan<byte> EndMark => new byte[] { 0x00, Escape, Escape, 0x00 };

        // Byte 12, with the rule "if byte 12 is 255, it has to be regarded as being 1".
        private static int FlagByte(ReadOnlySpan<byte> data) => data[12] == 255 ? 1 : data[12];

        private static void ReadBaseHeader(ReadOnlySpan<byte> data, SpectrumSnapshot state)
        {
            int flags = FlagByte(data);
            state.AF = (ushort)((data[0] << 8) | data[1]);
            state.BC = Word(data, 2);
            state.HL = Word(data, 4);
            state.SP = Word(data, 8);
            state.I = data[10];
            state.R = (byte)((data[11] & 0x7F) | ((flags & 1) << 7));
            state.Border = (flags >> 1) & 0x07;
            state.DE = Word(data, 13);
            state.AltBC = Word(data, 15);
            state.AltDE = Word(data, 17);
            state.AltHL = Word(data, 19);
            state.AltAF = (ushort)((data[21] << 8) | data[22]);
            state.IY = Word(data, 23);
            state.IX = Word(data, 25);
            state.IFF1 = data[27] != 0;
            state.IFF2 = data[28] != 0;
            int mode = data[29] & 0x03;
            if (mode == 3)
            {
                throw new ArgumentException("The .z80 file has interrupt mode 3; only 0, 1 and 2 exist.", nameof(data));
            }
            state.InterruptMode = mode;
        }

        private static void ReadVersion1Memory(ReadOnlySpan<byte> data, SpectrumSnapshot state)
        {
            ReadOnlySpan<byte> memory = data.Slice(BaseHeaderSize);
            Span<byte> plain = new byte[3 * SpectrumSnapshot.BankSize];
            if ((FlagByte(data) & 0x20) != 0)
            {
                // The packed block runs to the end mark 00 ED ED 00. A block that stops short leaves the rest of the
                // memory at zero.
                int end = memory.IndexOf(EndMark);
                if (end < 0)
                {
                    throw new ArgumentException("The packed memory of the .z80 file has no end mark 00 ED ED 00.", nameof(data));
                }
                Unpack(memory.Slice(0, end), plain);
            }
            else
            {
                if (memory.Length != plain.Length)
                {
                    throw new ArgumentException(
                        "A .z80 file of version 1 that is not packed holds 49152 bytes of memory; this one holds " + memory.Length + ".", nameof(data));
                }
                memory.CopyTo(plain);
            }
            state.SetBank(5, plain.Slice(0, SpectrumSnapshot.BankSize));
            state.SetBank(2, plain.Slice(SpectrumSnapshot.BankSize, SpectrumSnapshot.BankSize));
            state.SetBank(0, plain.Slice(2 * SpectrumSnapshot.BankSize, SpectrumSnapshot.BankSize));
        }

        private static void ReadBlocks(ReadOnlySpan<byte> data, int at, SpectrumSnapshot state)
        {
            bool is128K = state.HasPaging;
            while (at < data.Length)
            {
                if (at + BlockHeaderSize > data.Length)
                {
                    throw new ArgumentException("The .z80 file ends inside the header of a memory block.", nameof(data));
                }
                int length = Word(data, at);
                int page = data[at + 2];
                at += BlockHeaderSize;
                int stored = length == NotPacked ? SpectrumSnapshot.BankSize : length;
                if (at + stored > data.Length)
                {
                    throw new ArgumentException("Memory block " + page + " of the .z80 file runs past the end of the file.", nameof(data));
                }

                int bank = BankOfPage(page, is128K);
                // A 16K has memory in page 8 only; what a file holds for the addresses above it is left out.
                if (state.Is16K && bank != 5) bank = -1;
                if (bank >= 0)
                {
                    ReadOnlySpan<byte> block = data.Slice(at, stored);
                    if (length == NotPacked) state.SetBank(bank, block);
                    else Unpack(block, state.Bank(bank));
                }
                // The other page numbers hold ROMs (0, 1, 2, 11): the machine keeps the ROM it has.
                at += stored;
            }
        }

        // The table "The pages are numbered, depending on the hardware mode".
        private static int BankOfPage(int page, bool is128K)
        {
            if (is128K) return page >= 3 && page <= 10 ? page - 3 : -1;
            switch (page)
            {
                case 4: return 2;   // $8000-$BFFF
                case 5: return 0;   // $C000-$FFFF
                case 8: return 5;   // $4000-$7FFF
                default: return -1;
            }
        }

        private static void WriteBlock(MemoryStream file, int page, byte[] bank)
        {
            byte[] packed = Pack(bank);
            Span<byte> header = stackalloc byte[BlockHeaderSize];
            // A block that packing does not make shorter is written as it is, with the length $FFFF.
            if (packed.Length >= bank.Length)
            {
                PutWord(header, 0, NotPacked);
                header[2] = (byte)page;
                file.Write(header);
                file.Write(bank);
                return;
            }
            PutWord(header, 0, (ushort)packed.Length);
            header[2] = (byte)page;
            file.Write(header);
            file.Write(packed);
        }

        // The table of byte 34, with the values other programs added. A machine "+ If.1" is the same machine with the
        // ZX Interface 1 plugged in: the file is loaded as that machine, and the interface is named as left out. The
        // file holds nothing of the interface but whether its ROM is switched in, and that case is refused.
        private static SpectrumSnapshotModel ModelOf(int hardware, bool version3, int options, out string? dropped)
        {
            const string Interface1 = "the ZX Interface 1";
            dropped = null;
            bool modified = (options & ModifyHardwareBit) != 0;
            string? notBuilt = null;
            SpectrumSnapshotModel model = SpectrumSnapshotModel.Spectrum48K;
            switch (hardware)
            {
                case 0:
                    break;
                case 1:
                    dropped = Interface1;
                    break;
                case 2:
                    notBuilt = "a 48K with the SamRam";
                    break;
                case 3:
                    if (version3) notBuilt = "a 48K with an M.G.T. disk interface";
                    else model = SpectrumSnapshotModel.Spectrum128K;
                    break;
                case 4:
                    model = SpectrumSnapshotModel.Spectrum128K;
                    if (!version3) dropped = Interface1;
                    break;
                case 5:
                    if (version3)
                    {
                        model = SpectrumSnapshotModel.Spectrum128K;
                        dropped = Interface1;
                    }
                    else
                    {
                        notBuilt = "a machine this program does not know (hardware 5)";
                    }
                    break;
                case 6:
                    notBuilt = version3 ? "a 128K with an M.G.T. disk interface" : "a machine this program does not know (hardware 6)";
                    break;
                case HardwarePlus3:
                case 8:
                    // 8 was "mistakenly used by some versions of XZX-Pro to indicate a +3".
                    model = SpectrumSnapshotModel.SpectrumPlus3;
                    break;
                case 9:
                    notBuilt = "the Pentagon 128";
                    break;
                case 10:
                    notBuilt = "the Scorpion 256";
                    break;
                case 11:
                    notBuilt = "the Didaktik-Kompakt";
                    break;
                case 12:
                    model = SpectrumSnapshotModel.SpectrumPlus2;
                    break;
                case HardwarePlus2A:
                    model = SpectrumSnapshotModel.SpectrumPlus2A;
                    break;
                case 14:
                    notBuilt = "the Timex TC2048";
                    break;
                case 15:
                    notBuilt = "the Timex TC2068";
                    break;
                case 128:
                    notBuilt = "the Timex TS2068";
                    break;
                default:
                    notBuilt = "a machine this program does not know (hardware " + hardware + ")";
                    break;
            }

            // "If bit 7 of byte 37 is set, the hardware types are modified slightly: any 48K machine becomes a 16K machine,
            // any 128K machines becomes a +2 and any +3 machine becomes a +2A".
            if (notBuilt == null && modified)
            {
                if (model == SpectrumSnapshotModel.Spectrum48K) model = SpectrumSnapshotModel.Spectrum16K;
                else if (model == SpectrumSnapshotModel.Spectrum128K) model = SpectrumSnapshotModel.SpectrumPlus2;
                else if (model == SpectrumSnapshotModel.SpectrumPlus3) model = SpectrumSnapshotModel.SpectrumPlus2A;
            }
            if (notBuilt != null)
            {
                throw new NotSupportedException("The .z80 file is for " + notBuilt + ", which is not built.");
            }
            return model;
        }

        private static void RefuseAddOns(ReadOnlySpan<byte> data, bool version3, SpectrumSnapshotModel model)
        {
            if (data[Interface1RomAt] == 0xFF)
            {
                throw new NotSupportedException("The .z80 file was saved with the ROM of the ZX Interface 1 switched in, and that interface is not built.");
            }
            bool hasOwnSoundChip = model != SpectrumSnapshotModel.Spectrum48K && model != SpectrumSnapshotModel.Spectrum16K;
            if (!hasOwnSoundChip && (data[OptionsAt] & SoundInUseBit) != 0 && (data[OptionsAt] & FullerBoxBit) != 0)
            {
                throw new NotSupportedException("The .z80 file uses a Fuller Audio Box, which is not built.");
            }
            if (!version3) return;
            if (data[MgtRomAt] == 0xFF)
            {
                throw new NotSupportedException("The .z80 file was saved with the ROM of an M.G.T. disk interface switched in, and that interface is not built.");
            }
            if (data[MultifaceRomAt] == 0xFF)
            {
                throw new NotSupportedException("The .z80 file was saved with the ROM of a Multiface switched in, and the Multiface is not built.");
            }
        }

        // "The hi T state counter counts up modulo 4. Just after the ULA generates its once-in-every-20-ms interrupt, it
        // is 3, and is increased by one every 5 emulated milliseconds. In these 1/200s intervals, the low T state counter
        // counts down from 17471 to 0 (17726 in 128K modes)".
        private static int FrameTStateOf(int low, int high, bool is128K)
        {
            int quarter = is128K ? QuarterFrame128K : QuarterFrame48K;
            if (low >= quarter) return SpectrumSnapshot.FrameTStateUnknown;
            return (((high + 1) & 3) * quarter) + (quarter - 1 - low);
        }

        private static ushort Word(ReadOnlySpan<byte> data, int offset)
        {
            return BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset, 2));
        }

        private static void PutWord(Span<byte> data, int offset, ushort value)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(data.Slice(offset, 2), value);
        }
    }
}
