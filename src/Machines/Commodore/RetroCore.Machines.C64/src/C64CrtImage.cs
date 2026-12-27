//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace RetroCore.Machines.C64
{
    /// <summary>
    /// A parsed Commodore 64 <c>.crt</c> cartridge image — its EXROM/GAME lines and
    /// the ROML ($8000) / ROMH ($A000 or $E000) ROM contents.
    /// </summary>
    /// <remarks>
    /// The <c>.crt</c> container is the documented public CCS64 format: a 64-byte
    /// header followed by one or more "CHIP" packets. All multi-byte header fields
    /// are big-endian. This parser is written from that public spec, not from any
    /// third-party emulator source.
    ///
    /// Header layout:
    ///  - <c>$00</c> 16 bytes — the ASCII signature "C64 CARTRIDGE".
    ///  - <c>$10</c> 4 bytes  — total header length (big-endian, normally <c>$40</c>).
    ///  - <c>$14</c> 2 bytes  — format version.
    ///  - <c>$16</c> 2 bytes  — cartridge hardware type.
    ///  - <c>$18</c> 1 byte   — EXROM line (0 = asserted/active-low, 1 = inactive/high).
    ///  - <c>$19</c> 1 byte   — GAME line (same encoding).
    ///  - <c>$1A</c> 1 byte   — subtype, 0 in older files.
    ///  - <c>$20</c> 32 bytes — cartridge name (ASCII, NUL padded).
    ///
    /// Each CHIP packet:
    ///  - <c>$00</c> 4 bytes  — the ASCII signature "CHIP".
    ///  - <c>$04</c> 4 bytes  — total packet length including this 16-byte header (BE).
    ///  - <c>$08</c> 2 bytes  — chip type (0 = ROM, 1 = RAM, 2 = Flash).
    ///  - <c>$0A</c> 2 bytes  — bank number.
    ///  - <c>$0C</c> 2 bytes  — load address ($8000 / $A000 / $E000).
    ///  - <c>$0E</c> 2 bytes  — ROM image size.
    ///  - <c>$10</c> n bytes  — the ROM image.
    ///
    /// What a cartridge type does with its banks is in the folder Cartridges.
    /// </remarks>
    public sealed class C64CrtImage
    {
        private const int HeaderSignatureLength = 16;
        private const int ChipHeaderLength = 16;
        private const int HeaderLength = 0x40;
        private const int TypeEasyFlash = 32;
        private const int BankSize = 0x2000;
        private const int ChipTypeFlash = 2;

        // What a program finds in flash memory that was never written.
        private const byte ErasedFlash = 0xFF;

        private readonly byte[] _header;

        // Fills the parts of a bank that the file does not hold.
        private readonly byte _notInFile;

        // Per-bank ROM, indexed by CHIP-packet bank number. A non-banked cartridge
        // (Normal / Ultimax) has a single bank 0; a bank-switched cartridge (Ocean,
        // MagicDesk, …) carries one 8 KB ROML image per bank. Each entry is a full
        // 8 KB buffer (zero-filled when a bank supplies no ROMH).
        private readonly List<byte[]> _bankLow = new List<byte[]>();   // ROML  $8000-$9FFF per bank
        private readonly List<byte[]> _bankHigh = new List<byte[]>();  // ROMH  $A000/$E000 per bank

        /// <summary>Parse a <c>.crt</c> image from its raw bytes.</summary>
        /// <param name="data">
        /// The cartridge image bytes.
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="data"/> is not a recognised C64 <c>.crt</c> image.
        /// </exception>
        public C64CrtImage(byte[] data)
        {
            if (data == null || data.Length < 0x40 || !HasSignature(data, 0, "C64 CARTRIDGE"))
            {
                throw new ArgumentException("Not a C64 .crt cartridge image", nameof(data));
            }

            int headerLength = (int)ReadBE32(data, 0x10);
            if (headerLength < 0x40 || headerLength > data.Length)
            {
                headerLength = 0x40; // tolerate a bad length field — the spec default
            }

            HardwareType = ReadBE16(data, 0x16);
            // CRT byte: 0 = line asserted (low). The PLA model uses "true = high /
            // de-asserted", so a zero byte maps to a false (asserted) line.
            SubType = data[0x1A];
            _header = data.AsSpan(0, HeaderLength).ToArray();
            _notInFile = HardwareType == TypeEasyFlash ? ErasedFlash : (byte)0;
            Exrom = data[0x18] == 0 ? false : true;
            Game = data[0x19] == 0 ? false : true;
            Name = ReadAsciiName(data, 0x20, 32);

            ParseChips(data, headerLength);
        }

        /// <summary>The cartridge hardware type from the header (0 = normal).</summary>
        public int HardwareType { get; }

        /// <summary>
        /// The subtype from the header, for makers of several boards under one type number: 1 with type 36
        /// is a Nordic Replay. 0 in older files, where the byte was not used.
        /// </summary>
        public int SubType { get; }

        /// <summary>The EXROM line: true = high (de-asserted), false = asserted (low).</summary>
        public bool Exrom { get; }

        /// <summary>The GAME line: true = high (de-asserted), false = asserted (low).</summary>
        public bool Game { get; }

        /// <summary>The number of banks parsed (1 for a non-banked Normal/Ultimax cartridge).</summary>
        public int BankCount => _bankLow.Count;

        /// <summary>The 8 KB ROML image of bank 0, mapped at $8000-$9FFF.</summary>
        public byte[] RomLow => _bankLow.Count > 0 ? _bankLow[0] : EmptyBank;

        /// <summary>The 8 KB ROMH image of bank 0, mapped at $A000-$BFFF (16K) or $E000-$FFFF (Ultimax).</summary>
        public byte[] RomHigh => _bankHigh.Count > 0 ? _bankHigh[0] : EmptyBank;

        /// <summary>The cartridge name from the header (may be empty).</summary>
        public string Name { get; } = string.Empty;

        /// <summary>
        /// The 8 KB ROML image for a bank, or a zero-filled buffer when the bank is absent.
        /// </summary>
        /// <param name="bank">
        /// The bank number.
        /// </param>
        /// <returns>
        /// The bank's ROML bytes.
        /// </returns>
        public byte[] RomLowBank(int bank)
        {
            return bank >= 0 && bank < _bankLow.Count ? _bankLow[bank] : EmptyBank;
        }

        /// <summary>
        /// The 8 KB ROMH image for a bank, or a zero-filled buffer when the bank has none.
        /// </summary>
        /// <param name="bank">
        /// The bank number.
        /// </param>
        /// <returns>
        /// The bank's ROMH bytes.
        /// </returns>
        public byte[] RomHighBank(int bank)
        {
            return bank >= 0 && bank < _bankHigh.Count ? _bankHigh[bank] : EmptyBank;
        }

        // A shared zero-filled fallback bank (read-only use — callers must not mutate it).
        private static readonly byte[] EmptyBank = new byte[0x2000];

        // Walk every CHIP packet, placing each bank's ROM bytes into its ROML / ROMH buffers.
        private void ParseChips(byte[] data, int offset)
        {
            int pos = offset;
            while (pos + ChipHeaderLength <= data.Length && HasSignature(data, pos, "CHIP"))
            {
                int packetLength = (int)ReadBE32(data, pos + 0x04);
                int bank = ReadBE16(data, pos + 0x0A);
                int loadAddr = ReadBE16(data, pos + 0x0C);
                int imageSize = ReadBE16(data, pos + 0x0E);

                int dataStart = pos + ChipHeaderLength;
                int available = data.Length - dataStart;
                if (imageSize > available)
                {
                    imageSize = available; // truncated packet — copy what is there
                }

                if (bank >= 0)
                {
                    PlaceChip(data, dataStart, imageSize, loadAddr, bank);
                }

                // Advance by the declared packet length; fall back to the data we
                // actually consumed if the field is bogus, so the loop can't stall.
                int advance = packetLength >= ChipHeaderLength ? packetLength : ChipHeaderLength + imageSize;
                pos += advance;
            }
        }

        // Copy a chip's bytes into a bank's ROML / ROMH by CPU load address. A single
        // 16 KB chip at $8000 fills ROML ($8000-$9FFF) then ROMH ($A000-$BFFF);
        // separate chips may load at $8000, $A000 (16K) or $E000 (Ultimax).
        private void PlaceChip(byte[] data, int dataStart, int imageSize, int loadAddr, int bank)
        {
            EnsureBank(bank);
            byte[] low = _bankLow[bank];
            byte[] high = _bankHigh[bank];

            for (int i = 0; i < imageSize; i++)
            {
                int addr = loadAddr + i;
                if (addr >= 0x8000 && addr <= 0x9FFF)
                {
                    low[addr - 0x8000] = data[dataStart + i];
                }
                else if (addr >= 0xA000 && addr <= 0xBFFF)
                {
                    high[addr - 0xA000] = data[dataStart + i];
                }
                else if (addr >= 0xE000 && addr <= 0xFFFF)
                {
                    high[addr - 0xE000] = data[dataStart + i];
                }
                // Anything outside the cartridge windows is ignored.
            }
        }

        // Grow the per-bank lists so index <paramref name="bank"/> is valid, allocating
        // fresh zero-filled 8 KB buffers for any banks created along the way.
        private void EnsureBank(int bank)
        {
            while (_bankLow.Count <= bank)
            {
                _bankLow.Add(NewBank());
                _bankHigh.Add(NewBank());
            }
        }

        private byte[] NewBank()
        {
            byte[] bank = new byte[BankSize];
            Array.Fill(bank, _notInFile);
            return bank;
        }

        /// <summary>
        /// Makes a .crt file with the header of this one and other contents, for a cartridge whose flash
        /// memory was written. A bank that is all $FF is left out, as in the files the EasyFlash tools make.
        /// </summary>
        /// <param name="low">All banks of the chip at $8000 after each other.</param>
        /// <param name="high">All banks of the chip at $A000 or $E000.</param>
        /// <returns>The file.</returns>
        internal byte[] WithFlash(ReadOnlySpan<byte> low, ReadOnlySpan<byte> high)
        {
            using MemoryStream file = new MemoryStream();
            byte[] header = (byte[])_header.Clone();
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(0x10), HeaderLength);
            file.Write(header);
            for (int bank = 0; bank * BankSize < low.Length; bank++)
            {
                WriteFlashBank(file, bank, 0x8000, low.Slice(bank * BankSize, BankSize));
                WriteFlashBank(file, bank, 0xA000, high.Slice(bank * BankSize, BankSize));
            }
            return file.ToArray();
        }

        private static void WriteFlashBank(MemoryStream file, int bank, ushort address, ReadOnlySpan<byte> contents)
        {
            // Bank 0 is always there, so that the file is never without contents.
            if (bank != 0 && !contents.ContainsAnyExcept(ErasedFlash))
            {
                return;
            }
            Span<byte> header = stackalloc byte[ChipHeaderLength];
            "CHIP"u8.CopyTo(header);
            BinaryPrimitives.WriteUInt32BigEndian(header.Slice(4), ChipHeaderLength + BankSize);
            BinaryPrimitives.WriteUInt16BigEndian(header.Slice(8), ChipTypeFlash);
            BinaryPrimitives.WriteUInt16BigEndian(header.Slice(10), (ushort)bank);
            BinaryPrimitives.WriteUInt16BigEndian(header.Slice(12), address);
            BinaryPrimitives.WriteUInt16BigEndian(header.Slice(14), BankSize);
            file.Write(header);
            file.Write(contents);
        }

        private static bool HasSignature(byte[] data, int offset, string ascii)
        {
            if (offset + ascii.Length > data.Length)
            {
                return false;
            }
            for (int i = 0; i < ascii.Length; i++)
            {
                if (data[offset + i] != (byte)ascii[i])
                {
                    return false;
                }
            }
            return true;
        }

        private static string ReadAsciiName(byte[] data, int offset, int maxLength)
        {
            int end = offset;
            int limit = System.Math.Min(offset + maxLength, data.Length);
            while (end < limit && data[end] != 0)
            {
                end++;
            }
            return System.Text.Encoding.ASCII.GetString(data, offset, end - offset).Trim();
        }

        private static uint ReadBE32(byte[] data, int offset)
        {
            return (uint)((data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3]);
        }

        private static int ReadBE16(byte[] data, int offset)
        {
            return (data[offset] << 8) | data[offset + 1];
        }
    }
}
