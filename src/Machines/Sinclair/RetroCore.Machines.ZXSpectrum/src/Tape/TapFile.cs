//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

namespace RetroCore.Machines.ZXSpectrum.Tape
{
    /// <summary>
    /// Reads and writes tape files of the kind <c>.tap</c>.
    /// </summary>
    /// <remarks>
    /// Layout from the comp.sys.sinclair FAQ, "File Formats" (World of Spectrum, formats.htm revision 1.13 of
    /// 18 September 2005), section "TAP Format": a row of blocks, each "preceded by a length word" with the low byte
    /// first, then the bytes as the ROM puts them on tape - the flag byte, the content and a checksum that is the XOR
    /// of all bytes before it.
    /// <para><b>Timing</b></para>
    /// The file holds no pulse lengths. Every block is played with those of the ROM and a pause of one second after
    /// it, as "TZX format", revision 1.20, ID 10, gives them for a block saved by the ROM.
    /// </remarks>
    public static class TapFile
    {
        /// <summary>
        /// Flag byte of a header block as the ROM saves it.
        /// </summary>
        public const byte HeaderFlag = 0x00;

        /// <summary>
        /// Flag byte of a data block as the ROM saves it.
        /// </summary>
        public const byte DataFlag = 0xFF;

        /// <summary>
        /// Says whether bytes can be a <c>.tap</c> file: the lengths in it lead exactly to its end.
        /// </summary>
        /// <param name="data">
        /// The bytes of a file.
        /// </param>
        /// <returns>
        /// True when the bytes are one or more whole blocks and nothing else.
        /// </returns>
        public static bool IsWholeTap(ReadOnlySpan<byte> data)
        {
            if (data.Length < 2) return false;
            int at = 0;
            while (at < data.Length)
            {
                if (at + 2 > data.Length) return false;
                at += 2 + (data[at] | (data[at + 1] << 8));
            }
            return at == data.Length;
        }

        /// <summary>
        /// Splits a <c>.tap</c> file into the bytes of its blocks.
        /// </summary>
        /// <param name="data">
        /// The bytes of the file.
        /// </param>
        /// <returns>
        /// For each block its bytes: flag, content and checksum. A last block that the file ends inside is left out.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// The file holds no whole block.
        /// </exception>
        public static byte[][] ReadBlocks(ReadOnlySpan<byte> data)
        {
            List<byte[]> blocks = new List<byte[]>();
            int at = 0;
            while (at + 2 <= data.Length)
            {
                int length = data[at] | (data[at + 1] << 8);
                // A last block that is cut off is dropped and the blocks before it are kept: a tape whose end is
                // missing still loads as far as it goes, as the real tape would.
                if (at + 2 + length > data.Length) break;
                blocks.Add(data.Slice(at + 2, length).ToArray());
                at += 2 + length;
            }
            if (blocks.Count == 0)
            {
                throw new ArgumentException("The .tap file holds no whole block.", nameof(data));
            }
            return blocks.ToArray();
        }

        /// <summary>
        /// Reads a <c>.tap</c> file as the blocks a tape deck plays.
        /// </summary>
        /// <param name="data">
        /// The bytes of the file.
        /// </param>
        /// <returns>
        /// One block for each block of the file, with the pulse lengths of the ROM.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// The file holds no whole block.
        /// </exception>
        public static TapeBlock[] Read(ReadOnlySpan<byte> data)
        {
            return ToTape(ReadBlocks(data));
        }

        /// <summary>
        /// Makes the blocks a tape deck plays from the bytes of tape blocks.
        /// </summary>
        /// <param name="blocks">
        /// For each block its bytes: flag, content and checksum.
        /// </param>
        /// <returns>
        /// One block for each, with the pulse lengths of the ROM and a pause of one second.
        /// </returns>
        public static TapeBlock[] ToTape(byte[][] blocks)
        {
            ArgumentNullException.ThrowIfNull(blocks);
            TapeBlock[] tape = new TapeBlock[blocks.Length];
            long offset = 0;
            for (int i = 0; i < blocks.Length; i++)
            {
                // In the file each block is its length of two bytes and then its bytes, one after the other.
                long length = 2 + blocks[i].Length;
                tape[i] = TapeGroupBlock.RomBlock(blocks[i], TapeTiming.PauseMilliseconds).PlaceInFile(offset, length);
                offset += length;
            }
            return tape;
        }

        /// <summary>
        /// Makes the bytes of one tape block from its content.
        /// </summary>
        /// <param name="flag">
        /// The flag byte: <see cref="HeaderFlag"/> or <see cref="DataFlag"/> for what the ROM saves.
        /// </param>
        /// <param name="content">
        /// The bytes between flag and checksum.
        /// </param>
        /// <returns>
        /// Flag, content and the checksum: the XOR of the flag and all content bytes.
        /// </returns>
        public static byte[] MakeBlock(byte flag, ReadOnlySpan<byte> content)
        {
            byte[] block = new byte[content.Length + 2];
            block[0] = flag;
            content.CopyTo(block.AsSpan(1));
            byte checksum = flag;
            for (int i = 0; i < content.Length; i++) checksum ^= content[i];
            block[block.Length - 1] = checksum;
            return block;
        }

        /// <summary>
        /// Says whether the last byte of a tape block is the XOR of the bytes before it, as the ROM checks on loading.
        /// </summary>
        /// <param name="block">
        /// The bytes of the block: flag, content and checksum.
        /// </param>
        /// <returns>
        /// True when the checksum fits; false also for a block of less than two bytes.
        /// </returns>
        public static bool HasGoodChecksum(ReadOnlySpan<byte> block)
        {
            if (block.Length < 2) return false;
            byte checksum = 0;
            for (int i = 0; i < block.Length; i++) checksum ^= block[i];
            return checksum == 0;
        }

        /// <summary>
        /// Writes tape blocks as a <c>.tap</c> file.
        /// </summary>
        /// <param name="blocks">
        /// For each block its bytes: flag, content and checksum.
        /// </param>
        /// <returns>
        /// The bytes of the file.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// A block is longer than 65535 bytes, which the length word cannot hold.
        /// </exception>
        public static byte[] Write(byte[][] blocks)
        {
            ArgumentNullException.ThrowIfNull(blocks);
            using MemoryStream file = new MemoryStream();
            for (int i = 0; i < blocks.Length; i++) AppendBlock(file, blocks[i]);
            return file.ToArray();
        }

        /// <summary>
        /// Writes one tape block at the place a stream stands: its length and its bytes.
        /// </summary>
        /// <param name="file">
        /// The stream.
        /// </param>
        /// <param name="block">
        /// The bytes of the block: flag, content and checksum.
        /// </param>
        /// <exception cref="ArgumentException">
        /// The block is longer than 65535 bytes.
        /// </exception>
        public static void AppendBlock(Stream file, ReadOnlySpan<byte> block)
        {
            ArgumentNullException.ThrowIfNull(file);
            if (block.Length > 0xFFFF)
            {
                throw new ArgumentException("A block of a .tap file holds 65535 bytes at most; this one has " + block.Length + ".", nameof(block));
            }
            file.WriteByte((byte)block.Length);
            file.WriteByte((byte)(block.Length >> 8));
            file.Write(block);
        }
    }
}
