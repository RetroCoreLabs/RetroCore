//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;

namespace RetroCore.Machines.ZXSpectrum.Snapshot
{
    /// <summary>
    /// Reads and writes saved game files of the kind <c>.szx</c> (zx-state).
    /// </summary>
    /// <remarks>
    /// Layout from "The zx-state File Format", version 1.5 (Jonathan Needle), pages "zx-state header", "ZXSTBLOCK
    /// header", ZXSTZ80REGS, ZXSTSPECREGS, ZXSTRAMPAGE, ZXSTAYBLOCK and ZXSTCREATOR.
    /// <para><b>File</b></para>
    /// Eight bytes: the letters <c>ZXST</c>, major and minor version, the machine and a flag byte. Then blocks, each
    /// with four letters and a length of four bytes, low byte first. "Any unrecognised blocks should be skipped without
    /// reporting an error."
    /// <para><b>Blocks read</b></para>
    ///  - <c>Z80R</c>: the processor.
    ///  - <c>SPCR</c>: border, port <c>$7FFD</c> and, on a +2A and a +3, port <c>$1FFD</c>.
    ///  - <c>RAMP</c>: one memory bank of 16 KB, packed with zlib when bit 0 of its flags is set.
    ///  - <c>AY</c> and two zero bytes: the sound chip.
    /// <para><b>The disk drive of the +3</b></para>
    /// A file of a +3 is written with the block <c>+3</c> (ZXSTPLUS3): one drive or two, and the motor as bit 3 of port
    /// <c>$1FFD</c> has it. The blocks <c>DSK</c> (ZXSTDSKFILE), which name the disk file in a drive, are not written,
    /// and both kinds are skipped when a file is read: the state holds no disk, so the disks that are in the drives stay
    /// there.
    /// <para><b>Blocks that stop the load</b></para>
    /// A block for an add-on that changes what the processor sees and that is not built: Multiface, Beta 128, Plus D,
    /// Opus Discovery, a ROM of the user's own, an Interface 2 cartridge, and a ZX Interface 1 whose ROM is switched in.
    /// <para><b>Left out, and named</b></para>
    /// A ZX Interface 1 that is plugged in with its ROM switched out: the game is loaded without it, and
    /// <see cref="SpectrumSnapshot.DroppedAddOn"/> names it.
    /// </remarks>
    public static class SzxFile
    {
        private const int HeaderSize = 8;
        private const int BlockHeaderSize = 8;
        private const int ProcessorBlockSize = 37;
        private const int MachineBlockSize = 8;
        private const int SoundBlockSize = 18;
        private const int BankBlockHeaderSize = 3;
        private const int CreatorBlockSize = 36;

        // Machine numbers of the header.
        private const int Machine16K = 0;
        private const int Machine48K = 1;
        private const int Machine128K = 2;
        private const int MachinePlus2 = 3;
        private const int MachinePlus2A = 4;
        private const int MachinePlus3 = 5;

        // ZXSTPLUS3: "chNumDrives The number of drives connected. Either 1 or 2", "fMotorOn ... 0 or 1 (on)".
        private const int DiskBlockSize = 2;

        // ZXSTZF_SUPPRESS_INTS: "The last instruction executed was an EI instruction, an invalid $DD or $FD prefix".
        private const int SuppressInterruptsFlag = 0x01;

        // ZXSTRF_COMPRESSED.
        private const int PackedFlag = 0x01;

        // ZXSTAYF_FULLERBOX.
        private const int FullerBoxFlag = 0x01;

        // The version this writer follows: 1.4 has every field written here (wMemPtr is written as 0, "not supported").
        private const byte MajorVersion = 1;
        private const byte MinorVersion = 4;

        private static readonly string[] s_machineNames =
        {
            "the ZX Spectrum 16K", "the ZX Spectrum 48K", "the ZX Spectrum 128", "the ZX Spectrum +2", "the ZX Spectrum +2A",
            "the ZX Spectrum +3", "the ZX Spectrum +3e", "the Pentagon 128", "the Timex TC2048", "the Timex TC2068",
            "the Scorpion ZS-256", "the ZX Spectrum SE", "the Timex TS2068", "the Pentagon 512", "the Pentagon 1024",
            "the ZX Spectrum 48K for NTSC", "the ZX Spectrum 128Ke",
        };

        /// <summary>
        /// Says whether bytes start as a zx-state file does, with the letters <c>ZXST</c>.
        /// </summary>
        /// <param name="data">
        /// The bytes of a file.
        /// </param>
        /// <returns>
        /// True when the first four bytes are <c>ZXST</c>.
        /// </returns>
        public static bool HasSzxMark(ReadOnlySpan<byte> data)
        {
            return data.Length >= HeaderSize && data[0] == 'Z' && data[1] == 'X' && data[2] == 'S' && data[3] == 'T';
        }

        /// <summary>
        /// Reads a zx-state file.
        /// </summary>
        /// <param name="data">
        /// The bytes of the file.
        /// </param>
        /// <returns>
        /// The state.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// <paramref name="data"/> is not a zx-state file, a block runs past the end, a memory bank does not unpack to
        /// 16384 bytes, or the processor block, the machine block or a memory bank of the model is missing.
        /// </exception>
        /// <exception cref="NotSupportedException">
        /// The file has a major version other than 1, or is for a machine or an add-on that is not built; the message
        /// names it.
        /// </exception>
        public static SpectrumSnapshot Read(ReadOnlySpan<byte> data)
        {
            if (!HasSzxMark(data))
            {
                throw new ArgumentException("A .szx file starts with the letters ZXST; this one does not.", nameof(data));
            }
            if (data[4] != MajorVersion)
            {
                throw new NotSupportedException("The .szx file has version " + data[4] + "." + data[5] + "; this program reads version 1.");
            }

            int machine = data[6];
            SpectrumSnapshotModel model;
            switch (machine)
            {
                case Machine16K: model = SpectrumSnapshotModel.Spectrum16K; break;
                case Machine48K: model = SpectrumSnapshotModel.Spectrum48K; break;
                case Machine128K: model = SpectrumSnapshotModel.Spectrum128K; break;
                case MachinePlus2: model = SpectrumSnapshotModel.SpectrumPlus2; break;
                case MachinePlus2A: model = SpectrumSnapshotModel.SpectrumPlus2A; break;
                case MachinePlus3: model = SpectrumSnapshotModel.SpectrumPlus3; break;
                default:
                    string name = machine < s_machineNames.Length ? s_machineNames[machine] : "a machine this program does not know (number " + machine + ")";
                    throw new NotSupportedException("The .szx file is for " + name + ", which is not built.");
            }

            SpectrumSnapshot state = new SpectrumSnapshot(model);
            bool hasProcessor = false;
            bool hasMachine = false;
            int at = HeaderSize;
            while (at < data.Length)
            {
                if (at + BlockHeaderSize > data.Length)
                {
                    throw new ArgumentException("The .szx file ends inside the header of a block.", nameof(data));
                }
                uint id = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(at, 4));
                uint size = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(at + 4, 4));
                at += BlockHeaderSize;
                if (size > (uint)(data.Length - at))
                {
                    throw new ArgumentException("Block " + IdText(id) + " of the .szx file runs past the end of the file.", nameof(data));
                }
                ReadOnlySpan<byte> block = data.Slice(at, (int)size);
                at += (int)size;

                if (id == Id('Z', '8', '0', 'R'))
                {
                    ReadProcessor(block, state);
                    hasProcessor = true;
                }
                else if (id == Id('S', 'P', 'C', 'R'))
                {
                    ReadMachine(block, state);
                    hasMachine = true;
                }
                else if (id == Id('R', 'A', 'M', 'P'))
                {
                    ReadBank(block, state);
                }
                else if (id == Id('A', 'Y', '\0', '\0'))
                {
                    ReadSound(block, state);
                }
                else
                {
                    string? dropped = CheckAddOn(id, block);
                    if (dropped != null) state.DroppedAddOn = dropped;
                }
            }

            if (!hasProcessor || !hasMachine)
            {
                throw new ArgumentException("The .szx file has no " + (hasProcessor ? "SPCR" : "Z80R") + " block, so it is not whole.", nameof(data));
            }
            CheckBanks(state);
            if (!state.HasPaging) state.Port7FFD = 0;
            if (!state.HasPlus3Paging) state.Port1FFD = 0;
            return state;
        }

        /// <summary>
        /// Writes a state as a zx-state file of version 1.4, with memory banks packed with zlib.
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
            using MemoryStream file = new MemoryStream();

            Span<byte> buffer = stackalloc byte[64];
            buffer.Clear();
            buffer[0] = (byte)'Z';
            buffer[1] = (byte)'X';
            buffer[2] = (byte)'S';
            buffer[3] = (byte)'T';
            buffer[4] = MajorVersion;
            buffer[5] = MinorVersion;
            buffer[6] = MachineNumber(state.Model);
            buffer[7] = 0;   // ZXSTMF_ALTERNATETIMINGS not set
            file.Write(buffer.Slice(0, HeaderSize));

            // ZXSTCREATOR: a name of 32 characters, then major and minor version of the program as two words.
            buffer.Clear();
            PutBlockHeader(buffer, Id('C', 'R', 'T', 'R'), CreatorBlockSize);
            "RetroCore"u8.CopyTo(buffer.Slice(BlockHeaderSize));
            file.Write(buffer.Slice(0, BlockHeaderSize + CreatorBlockSize));

            buffer.Clear();
            PutBlockHeader(buffer, Id('Z', '8', '0', 'R'), ProcessorBlockSize);
            Span<byte> body = buffer.Slice(BlockHeaderSize);
            PutWord(body, 0, state.AF);
            PutWord(body, 2, state.BC);
            PutWord(body, 4, state.DE);
            PutWord(body, 6, state.HL);
            PutWord(body, 8, state.AltAF);
            PutWord(body, 10, state.AltBC);
            PutWord(body, 12, state.AltDE);
            PutWord(body, 14, state.AltHL);
            PutWord(body, 16, state.IX);
            PutWord(body, 18, state.IY);
            PutWord(body, 20, state.SP);
            PutWord(body, 22, state.PC);
            body[24] = state.I;
            body[25] = state.R;
            body[26] = (byte)(state.IFF1 ? 1 : 0);
            body[27] = (byte)(state.IFF2 ? 1 : 0);
            body[28] = (byte)state.InterruptMode;
            BinaryPrimitives.WriteUInt32LittleEndian(
                body.Slice(29, 4), state.FrameTState == SpectrumSnapshot.FrameTStateUnknown ? 0u : (uint)state.FrameTState);
            // chHoldIntReqCycles (33) stays 0: how long the ULA still holds the interrupt line is not in the state.
            // ZXSTZF_HALTED is never written: see ReadProcessor.
            body[34] = (byte)(state.InterruptHeldOff ? SuppressInterruptsFlag : 0);
            // wMemPtr (35): "Set to 0 (zero) if not supported".
            file.Write(buffer.Slice(0, BlockHeaderSize + ProcessorBlockSize));

            buffer.Clear();
            PutBlockHeader(buffer, Id('S', 'P', 'C', 'R'), MachineBlockSize);
            body = buffer.Slice(BlockHeaderSize);
            body[0] = (byte)(state.Border & 0x07);
            body[1] = is128K ? state.Port7FFD : (byte)0;
            // ch1ffd (2): "Should be set to 0 (zero) for other models" than the +2A and the +3. chFe (3), the last value
            // written to port $FE, is not in the state: 0.
            body[2] = state.HasPlus3Paging ? state.Port1FFD : (byte)0;
            file.Write(buffer.Slice(0, BlockHeaderSize + MachineBlockSize));

            if (state.Model == SpectrumSnapshotModel.SpectrumPlus3)
            {
                // ZXSTPLUS3, block id '+', '3', 0, 0: "chNumDrives The number of drives connected. Either 1 or 2".
                buffer.Clear();
                PutBlockHeader(buffer, Id('+', '3', '\0', '\0'), DiskBlockSize);
                body = buffer.Slice(BlockHeaderSize);
                body[0] = (byte)(state.DiskDrives == 2 ? 2 : 1);
                body[1] = (byte)((state.Port1FFD >> 3) & 1);
                file.Write(buffer.Slice(0, BlockHeaderSize + DiskBlockSize));
            }

            if (is128K)
            {
                for (int bank = 0; bank < SpectrumSnapshot.BankCount; bank++) WriteBank(file, bank, state.Bank(bank));
            }
            else
            {
                // "For 16k Spectrums, only page 5 (0x4000 - 0x7fff) is saved."
                WriteBank(file, 5, state.Bank(5));
                if (!state.Is16K)
                {
                    WriteBank(file, 2, state.Bank(2));
                    WriteBank(file, 0, state.Bank(0));
                }
            }

            // "The state of the AY chip found in all 128k Spectrums". On a 128K chFlags is 0, "for other machines which
            // have a built-in AY chip"; a 48K state with sound registers is written as ZXSTAYF_128AY (2), the chip on
            // the ports of the 128K.
            if (state.HasSoundRegisters)
            {
                buffer.Clear();
                PutBlockHeader(buffer, Id('A', 'Y', '\0', '\0'), SoundBlockSize);
                body = buffer.Slice(BlockHeaderSize);
                body[0] = (byte)(is128K ? 0 : 2);
                body[1] = state.SoundRegisterSelected;
                state.SoundRegisters.AsSpan(0, SpectrumSnapshot.SoundRegisterCount).CopyTo(body.Slice(2));
                file.Write(buffer.Slice(0, BlockHeaderSize + SoundBlockSize));
            }
            return file.ToArray();
        }

        private static void ReadProcessor(ReadOnlySpan<byte> block, SpectrumSnapshot state)
        {
            if (block.Length < ProcessorBlockSize)
            {
                throw new ArgumentException("The Z80R block of the .szx file is " + block.Length + " bytes long; it must be 37.", nameof(block));
            }
            state.AF = Word(block, 0);
            state.BC = Word(block, 2);
            state.DE = Word(block, 4);
            state.HL = Word(block, 6);
            state.AltAF = Word(block, 8);
            state.AltBC = Word(block, 10);
            state.AltDE = Word(block, 12);
            state.AltHL = Word(block, 14);
            state.IX = Word(block, 16);
            state.IY = Word(block, 18);
            state.SP = Word(block, 20);
            state.PC = Word(block, 22);
            state.I = block[24];
            state.R = block[25];
            state.IFF1 = block[26] != 0;
            state.IFF2 = block[27] != 0;
            if (block[28] > 2)
            {
                throw new ArgumentException("The .szx file has interrupt mode " + block[28] + "; only 0, 1 and 2 exist.", nameof(block));
            }
            state.InterruptMode = block[28];
            uint cycles = BinaryPrimitives.ReadUInt32LittleEndian(block.Slice(29, 4));
            state.FrameTState = cycles > int.MaxValue ? SpectrumSnapshot.FrameTStateUnknown : (int)cycles;
            state.InterruptHeldOff = (block[34] & SuppressInterruptsFlag) != 0;
            // ZXSTZF_HALTED (2) is not used. The page does not say whether the program counter of a halted processor
            // is at the HALT or behind it. Without the flag the worst case is that the program goes on one interrupt
            // early; with it and the wrong guess it would go on one byte too far.
        }

        private static void ReadMachine(ReadOnlySpan<byte> block, SpectrumSnapshot state)
        {
            if (block.Length < MachineBlockSize)
            {
                throw new ArgumentException("The SPCR block of the .szx file is " + block.Length + " bytes long; it must be 8.", nameof(block));
            }
            state.Border = block[0] & 0x07;
            state.Port7FFD = block[1];
            state.Port1FFD = block[2];
        }

        private static void ReadBank(ReadOnlySpan<byte> block, SpectrumSnapshot state)
        {
            if (block.Length < BankBlockHeaderSize)
            {
                throw new ArgumentException("A RAMP block of the .szx file is too short.", nameof(block));
            }
            int flags = Word(block, 0);
            int bank = block[2];
            if (bank >= SpectrumSnapshot.BankCount)
            {
                throw new NotSupportedException(
                    "The .szx file holds memory bank " + bank + "; this machine has the banks 0 to 7. The file is for a machine with more memory.");
            }

            ReadOnlySpan<byte> stored = block.Slice(BankBlockHeaderSize);
            if ((flags & PackedFlag) == 0)
            {
                if (stored.Length != SpectrumSnapshot.BankSize)
                {
                    throw new ArgumentException("Memory bank " + bank + " of the .szx file is " + stored.Length + " bytes long, not 16384.", nameof(block));
                }
                state.SetBank(bank, stored);
                return;
            }

            byte[] memory = state.Bank(bank);
            int got = 0;
            try
            {
                using MemoryStream packed = new MemoryStream(stored.ToArray(), writable: false);
                using ZLibStream unpack = new ZLibStream(packed, CompressionMode.Decompress);
                while (got < memory.Length)
                {
                    int read = unpack.Read(memory, got, memory.Length - got);
                    if (read == 0) break;
                    got += read;
                }
                if (got == memory.Length && unpack.ReadByte() >= 0) got++;
            }
            catch (InvalidDataException ex)
            {
                throw new ArgumentException("Memory bank " + bank + " of the .szx file cannot be unpacked: " + ex.Message, nameof(block), ex);
            }
            if (got != memory.Length)
            {
                throw new ArgumentException("Memory bank " + bank + " of the .szx file does not unpack to 16384 bytes.", nameof(block));
            }
        }

        private static void ReadSound(ReadOnlySpan<byte> block, SpectrumSnapshot state)
        {
            if (block.Length < SoundBlockSize)
            {
                throw new ArgumentException("The AY block of the .szx file is " + block.Length + " bytes long; it must be 18.", nameof(block));
            }
            if (!state.HasPaging && (block[0] & FullerBoxFlag) != 0)
            {
                throw new NotSupportedException("The .szx file uses a Fuller Box, which is not built.");
            }
            state.HasSoundRegisters = true;
            state.SoundRegisterSelected = block[1];
            block.Slice(2, SpectrumSnapshot.SoundRegisterCount).CopyTo(state.SoundRegisters);
        }

        // The blocks of add-ons that change what the processor sees. Every other block is passed over. An Interface 1
        // that is plugged in with its ROM switched out is left out and named in the answer: the game is loaded
        // without it.
        private static string? CheckAddOn(uint id, ReadOnlySpan<byte> block)
        {
            string? addOn = null;
            if (id == Id('I', 'F', '1', '\0'))
            {
                // wFlags: ZXSTIF1F_ENABLED (1), ZXSTIF1F_PAGED (4) "the Interface 1 ROM is currently paged in".
                if (block.Length >= 2 && (block[0] & 0x01) != 0)
                {
                    if ((block[0] & 0x04) == 0) return "the ZX Interface 1";
                    addOn = "the ROM of the ZX Interface 1, which was switched in when the file was saved";
                }
            }
            else if (id == Id('M', 'F', 'C', 'E'))
            {
                // ZXSTMF_DISABLED ($10) in chFlags, the second byte.
                if (block.Length >= 2 && (block[1] & 0x10) == 0) addOn = "a Multiface";
            }
            else if (id == Id('B', '1', '2', '8'))
            {
                // ZXSTBETAF_CONNECTED (1) in dwFlags.
                if (block.Length >= 4 && (block[0] & 0x01) != 0) addOn = "the Beta 128 disk interface";
            }
            else if (id == Id('P', 'L', 'S', 'D'))
            {
                addOn = "the Plus D disk interface";
            }
            else if (id == Id('O', 'P', 'U', 'S'))
            {
                addOn = "the Opus Discovery disk interface";
            }
            else if (id == Id('R', 'O', 'M', '\0'))
            {
                addOn = "a ROM of its own in place of the Sinclair ROM";
            }
            else if (id == Id('I', 'F', '2', 'R'))
            {
                addOn = "a ROM cartridge in the ZX Interface 2";
            }

            if (addOn != null)
            {
                throw new NotSupportedException("The .szx file needs " + addOn + ", which is not built.");
            }
            return null;
        }

        // The number of a model in the header ("Machine identifiers": ZXSTMID_16K 0, ZXSTMID_48K 1, ZXSTMID_128K 2,
        // ZXSTMID_PLUS2 3, ZXSTMID_PLUS2A 4, ZXSTMID_PLUS3 5).
        private static byte MachineNumber(SpectrumSnapshotModel model)
        {
            switch (model)
            {
                case SpectrumSnapshotModel.Spectrum16K: return Machine16K;
                case SpectrumSnapshotModel.Spectrum128K: return Machine128K;
                case SpectrumSnapshotModel.SpectrumPlus2: return MachinePlus2;
                case SpectrumSnapshotModel.SpectrumPlus2A: return MachinePlus2A;
                case SpectrumSnapshotModel.SpectrumPlus3: return MachinePlus3;
                default: return Machine48K;
            }
        }

        // ZXSTRAMPAGE: "For 16k Spectrums, only page 5 (0x4000 - 0x7fff) is saved. For 48k Spectrums ... pages 5, 2 and
        // 0 are saved. For 128k Spectrums ... all pages (0-7)".
        private static void CheckBanks(SpectrumSnapshot state)
        {
            bool is128K = state.HasPaging;
            for (int bank = 0; bank < SpectrumSnapshot.BankCount; bank++)
            {
                bool needed = is128K || bank == 5 || (!state.Is16K && (bank == 2 || bank == 0));
                if (needed && !state.HasBank(bank))
                {
                    throw new ArgumentException("The .szx file has no memory bank " + bank + ", so it is not whole.", nameof(state));
                }
            }
        }

        private static void WriteBank(MemoryStream file, int bank, byte[] memory)
        {
            byte[] packed;
            using (MemoryStream buffer = new MemoryStream())
            {
                using (ZLibStream pack = new ZLibStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
                {
                    pack.Write(memory, 0, memory.Length);
                }
                packed = buffer.ToArray();
            }

            Span<byte> header = stackalloc byte[BlockHeaderSize + BankBlockHeaderSize];
            PutBlockHeader(header, Id('R', 'A', 'M', 'P'), BankBlockHeaderSize + packed.Length);
            PutWord(header, BlockHeaderSize, PackedFlag);
            header[BlockHeaderSize + 2] = (byte)bank;
            file.Write(header);
            file.Write(packed);
        }

        // "It is a 4 byte sequence compressed into a DWORD": the first letter is the first byte in the file.
        private static uint Id(char a, char b, char c, char d)
        {
            return (uint)(a | (b << 8) | (c << 16) | (d << 24));
        }

        private static string IdText(uint id)
        {
            Span<char> text = stackalloc char[4];
            for (int i = 0; i < 4; i++)
            {
                char letter = (char)((id >> (8 * i)) & 0xFF);
                text[i] = letter >= ' ' && letter < (char)0x7F ? letter : '?';
            }
            return new string(text);
        }

        private static void PutBlockHeader(Span<byte> buffer, uint id, int size)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(0, 4), id);
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(4, 4), (uint)size);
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
