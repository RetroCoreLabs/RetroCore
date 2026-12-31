//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using RetroCore.Abstractions.Cpu;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The tag and data arrays of the microSPARC-I instruction and data caches, as the diagnostic ASIs see them.
    /// </summary>
    /// <remarks>
    /// <para><b>Source</b></para>
    /// TI TMS390S10 microSPARC Reference Guide, Revision 02 (15 December 1992):
    ///  - data cache, chapter 5: 2 KB direct mapped, 128 lines of 16 bytes. ASI 0xF reads and writes
    ///    the data array at VA[10:0], any size (5.0.2). ASI 0xE reads and writes a tag with a word
    ///    access, VA[10:4] picking one of the 128 (5.0.4). Tag layout Figure 5.2.
    ///  - instruction cache, chapter 6: 4 KB, 128 lines of 32 bytes. ASI 0xD reads and writes the
    ///    data array with a word access at VA[11:2] (6.0.2). ASI 0xC reads and writes a tag with a
    ///    word access, VA[11:5] picking one of the 128 (6.0.4). Tag layout Figure 6.2.
    ///  - ASI 0x36 and 0x37: a flash clear resets every valid bit of one cache (Table 11.1).
    /// Chapter 11 gives the data cache ASI range as 0x0 to 0x3FF, which disagrees with the 2 KB of
    /// chapter 5. The boot PROM tests the data array from 0 to 0x7FF, so chapter 5 is followed.
    /// <para><b>Lookups</b></para>
    /// The caches are virtually indexed and physically tagged (5.0.1, 6.0.1). The index bits, VA
    /// 10:4 and VA 11:5, lie inside the 4 KB page offset, so the physical address gives the same
    /// line. A hit is a set valid bit and a tag equal to PA 26:11 (data) or PA 26:12 (instruction).
    /// The fills and write-through are done by <see cref="Sun4mBus.MicroSparcMemorySystem"/>.
    /// <para><b>Power-on contents</b></para>
    /// Not documented; the arrays start at zero, valid bits clear.
    /// </remarks>
    public sealed class MicroSparcCacheArrays
    {
        private readonly byte[] _dataArray = new byte[DataCacheBytes];
        private readonly uint[] _dataTags = new uint[LineCount];
        private readonly uint[] _instructionArray = new uint[InstructionCacheBytes / 4];
        private readonly uint[] _instructionTags = new uint[LineCount];

        private const int DataCacheBytes = 2048;
        private const int InstructionCacheBytes = 4096;
        private const int LineCount = 128;
        private const uint DataTagMask = 0x07FF_F801u;        // Figure 5.2: PA tag 26:11, valid bit 0
        private const uint InstructionTagMask = 0x07FF_F001u; // Figure 6.2: PA tag 26:12, valid bit 0
        private const uint ValidBit = 1u;

        /// <summary>
        /// Reads one byte of the data cache data array (ASI 0xF).
        /// </summary>
        /// <param name="virtualAddress">
        /// The address of the access; bits 10:0 are used.
        /// </param>
        /// <returns>
        /// The byte held in the array.
        /// </returns>
        public byte ReadDataByte(uint virtualAddress) => _dataArray[virtualAddress & (DataCacheBytes - 1)];

        /// <summary>
        /// Writes one byte of the data cache data array (ASI 0xF).
        /// </summary>
        /// <param name="virtualAddress">
        /// The address of the access; bits 10:0 are used.
        /// </param>
        /// <param name="value">
        /// The byte to store.
        /// </param>
        public void WriteDataByte(uint virtualAddress, byte value) => _dataArray[virtualAddress & (DataCacheBytes - 1)] = value;

        /// <summary>
        /// Reads a halfword or word of the data cache data array in one step.
        /// </summary>
        /// <param name="virtualAddress">
        /// The address of the access, aligned to its size; bits 10:0 are used.
        /// </param>
        /// <param name="widthBytes">
        /// 2 or 4.
        /// </param>
        /// <returns>
        /// The bytes, the first one most significant.
        /// </returns>
        public uint ReadDataWide(uint virtualAddress, int widthBytes)
        {
            ReadOnlySpan<byte> bytes = _dataArray.AsSpan((int)(virtualAddress & (DataCacheBytes - 1)), widthBytes);
            return widthBytes == 4 ? BinaryPrimitives.ReadUInt32BigEndian(bytes) : BinaryPrimitives.ReadUInt16BigEndian(bytes);
        }

        /// <summary>
        /// Writes a halfword or word of the data cache data array.
        /// </summary>
        /// <param name="virtualAddress">
        /// The address of the access, aligned to <paramref name="widthBytes"/>; bits 10:0 are used.
        /// </param>
        /// <param name="widthBytes">
        /// 2 or 4.
        /// </param>
        /// <param name="value">
        /// The value, right-aligned; the first byte is the high one.
        /// </param>
        public void WriteDataWide(uint virtualAddress, int widthBytes, uint value)
        {
            Span<byte> bytes = _dataArray.AsSpan((int)(virtualAddress & (DataCacheBytes - 1)), widthBytes);
            if (widthBytes == 4)
            {
                BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
            }
            else
            {
                BinaryPrimitives.WriteUInt16BigEndian(bytes, (ushort)value);
            }
        }

        /// <summary>
        /// Writes one doubleword of a line fill into the data cache data array.
        /// </summary>
        /// <param name="virtualAddress">
        /// The doubleword's address; bits 10:3 are used.
        /// </param>
        /// <param name="value">
        /// The eight bytes, the first one most significant.
        /// </param>
        public void WriteDataDoubleword(uint virtualAddress, ulong value)
        {
            BinaryPrimitives.WriteUInt64BigEndian(_dataArray.AsSpan((int)(virtualAddress & (DataCacheBytes - 8)), 8), value);
        }

        /// <summary>
        /// Reads a data cache tag (ASI 0xE).
        /// </summary>
        /// <param name="virtualAddress">
        /// The address of the access; bits 10:4 pick the line.
        /// </param>
        /// <returns>
        /// The tag; unimplemented bits read as zero.
        /// </returns>
        public uint ReadDataTag(uint virtualAddress) => _dataTags[(virtualAddress >> 4) & (LineCount - 1)];

        /// <summary>
        /// Writes a data cache tag (ASI 0xE).
        /// </summary>
        /// <param name="virtualAddress">
        /// The address of the access; bits 10:4 pick the line.
        /// </param>
        /// <param name="value">
        /// The tag; only the implemented bits are kept.
        /// </param>
        public void WriteDataTag(uint virtualAddress, uint value) => _dataTags[(virtualAddress >> 4) & (LineCount - 1)] = value & DataTagMask;

        /// <summary>
        /// Reads a word of the instruction cache data array (ASI 0xD).
        /// </summary>
        /// <param name="virtualAddress">
        /// The address of the access; bits 11:2 pick the word.
        /// </param>
        /// <returns>
        /// The word held in the array.
        /// </returns>
        public uint ReadInstructionWord(uint virtualAddress) => _instructionArray[(virtualAddress >> 2) & (InstructionCacheBytes / 4 - 1)];

        /// <summary>
        /// Writes a word of the instruction cache data array (ASI 0xD).
        /// </summary>
        /// <param name="virtualAddress">
        /// The address of the access; bits 11:2 pick the word.
        /// </param>
        /// <param name="value">
        /// The word to store.
        /// </param>
        public void WriteInstructionWord(uint virtualAddress, uint value) => _instructionArray[(virtualAddress >> 2) & (InstructionCacheBytes / 4 - 1)] = value;

        /// <summary>
        /// Reads an instruction cache tag (ASI 0xC).
        /// </summary>
        /// <param name="virtualAddress">
        /// The address of the access; bits 11:5 pick the line.
        /// </param>
        /// <returns>
        /// The tag; unimplemented bits read as zero.
        /// </returns>
        public uint ReadInstructionTag(uint virtualAddress) => _instructionTags[(virtualAddress >> 5) & (LineCount - 1)];

        /// <summary>
        /// Writes an instruction cache tag (ASI 0xC).
        /// </summary>
        /// <param name="virtualAddress">
        /// The address of the access; bits 11:5 pick the line.
        /// </param>
        /// <param name="value">
        /// The tag; only the implemented bits are kept.
        /// </param>
        public void WriteInstructionTag(uint virtualAddress, uint value)
        {
            _instructionTags[(virtualAddress >> 5) & (LineCount - 1)] = value & InstructionTagMask;
        }

        /// <summary>
        /// Says whether the data cache holds the line of a physical address.
        /// </summary>
        /// <param name="physicalAddress">
        /// The address; bits 10:4 pick the line, bits 26:11 are compared with its tag.
        /// </param>
        /// <returns>
        /// True on a hit.
        /// </returns>
        public bool DataHit(uint physicalAddress)
        {
            // Every write of a tag leaves only the bits of the mask, so one comparison is the tag and the valid bit.
            return _dataTags[(physicalAddress >> 4) & (LineCount - 1)] == ((physicalAddress & DataTagMask) | ValidBit);
        }

        /// <summary>
        /// Marks the data cache line of a physical address as filled from it (5.0.3).
        /// </summary>
        /// <param name="physicalAddress">
        /// The address the line was filled from.
        /// </param>
        public void SetDataLineValid(uint physicalAddress)
        {
            _dataTags[(physicalAddress >> 4) & (LineCount - 1)] = (physicalAddress & DataTagMask & ~ValidBit) | ValidBit;
        }

        /// <summary>
        /// Says whether the instruction cache holds the line of a physical address.
        /// </summary>
        /// <param name="physicalAddress">
        /// The address; bits 11:5 pick the line, bits 26:12 are compared with its tag.
        /// </param>
        /// <returns>
        /// True on a hit.
        /// </returns>
        public bool InstructionHit(uint physicalAddress)
        {
            return _instructionTags[(physicalAddress >> 5) & (LineCount - 1)] == ((physicalAddress & InstructionTagMask) | ValidBit);
        }

        /// <summary>
        /// Puts a byte the debugger wrote to main memory into the lines that hold its address.
        /// </summary>
        /// <param name="physicalAddress">
        /// The address in main memory.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void UpdateByte(uint physicalAddress, byte value)
        {
            if (DataHit(physicalAddress))
            {
                WriteDataByte(physicalAddress, value);
            }
            if (InstructionHit(physicalAddress))
            {
                int shift = 8 * (3 - (int)(physicalAddress & 3));
                WriteInstructionWord(physicalAddress, (ReadInstructionWord(physicalAddress) & ~(0xFFu << shift)) | ((uint)value << shift));
            }
        }

        /// <summary>
        /// Marks the instruction cache line of a physical address as filled from it (6.0.3).
        /// </summary>
        /// <param name="physicalAddress">
        /// The address the line was filled from.
        /// </param>
        public void SetInstructionLineValid(uint physicalAddress)
        {
            _instructionTags[(physicalAddress >> 5) & (LineCount - 1)] = (physicalAddress & InstructionTagMask & ~ValidBit) | ValidBit;
        }

        /// <summary>
        /// Resets the valid bit of the instruction cache line a FLUSH instruction addresses (6.0.7).
        /// </summary>
        /// <param name="virtualAddress">
        /// The FLUSH address; bits 11:5 pick the line, whatever the tag holds.
        /// </param>
        public void FlushInstructionLine(uint virtualAddress)
        {
            _instructionTags[(virtualAddress >> 5) & (LineCount - 1)] &= ~ValidBit;
        }

        /// <summary>
        /// Resets the valid bit of every instruction cache tag (ASI 0x36).
        /// </summary>
        public void FlashClearInstruction()
        {
            for (int i = 0; i < LineCount; i++)
            {
                _instructionTags[i] &= ~ValidBit;
            }
        }

        /// <summary>
        /// Resets the valid bit of every data cache tag (ASI 0x37).
        /// </summary>
        public void FlashClearData()
        {
            for (int i = 0; i < LineCount; i++)
            {
                _dataTags[i] &= ~ValidBit;
            }
        }
    }
}
