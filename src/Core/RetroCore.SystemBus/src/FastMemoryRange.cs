//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace RetroCore.SystemBus
{
    /// <summary>
    /// Fast memory range for direct RAM/ROM array access with address masking.
    ///
    /// Address masking simulates authentic hardware behaviour where incomplete
    /// address decoding causes ROM/RAM to appear mirrored at multiple addresses.
    ///
    /// Example: 8KB ROM in 64KB space (0xF0000-0xFFFFF)
    /// - Mask = 0x1FFF (8KB - 1)
    /// - Reading 0xF0000: (0x00000 AND 0x1FFF) = 0x0000 (ROM start)
    /// - Reading 0xF2000: (0x02000 AND 0x1FFF) = 0x0000 (mirrored)
    /// - Reading 0xFFFF0: (0x0FFF0 AND 0x1FFF) = 0x1FF0 (reset vector)
    /// </summary>
    public readonly struct FastMemoryRange
    {
        /// <summary>Start address of this range (inclusive).</summary>
        public readonly uint StartAddress;

        /// <summary>End address of this range (inclusive).</summary>
        public readonly uint EndAddress;

        /// <summary>Backing byte array that stores the memory contents.</summary>
        public readonly byte[] Data;

        /// <summary>Address mask that produces the offset into <see cref="Data"/> (enables ROM mirroring when Data is smaller than the region).</summary>
        public readonly uint AddressMask;

        /// <summary>True for ROM regions — writes are silently discarded.</summary>
        public readonly bool IsReadOnly;

        /// <summary>Architecture-specific memory type code stored on the range for fast <c>GetMemoryType</c> lookups.</summary>
        public readonly ushort MemoryType;

        /// <summary>Construct a fast memory range with all fields set.</summary>
        public FastMemoryRange(uint start, uint end, byte[] data, uint addressMask, bool readOnly, ushort memoryType = 0)
        {
            StartAddress = start;
            EndAddress = end;
            Data = data;
            AddressMask = addressMask;
            IsReadOnly = readOnly;
            MemoryType = memoryType;
        }

        /// <summary>Read one byte, applying mirroring via <see cref="AddressMask"/>.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public byte Read(uint address)
        {
            uint offset = (address - StartAddress) & AddressMask;
            return Data[offset];
        }

        /// <summary>Write one byte, honouring <see cref="IsReadOnly"/> (ROM writes are ignored).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Write(uint address, byte value)
        {
            if (!IsReadOnly)
            {
                uint offset = (address - StartAddress) & AddressMask;
                Data[offset] = value;
            }
        }

        /// <summary>
        /// Reads two neighbouring bytes; both must lie in the range.
        /// </summary>
        /// <param name="address">
        /// The address of the first byte.
        /// </param>
        /// <param name="bigEndian">
        /// True when the first byte is the high one.
        /// </param>
        /// <returns>
        /// The word.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ushort Read16(uint address, bool bigEndian)
        {
            uint offset = address - StartAddress;
            // Not mirrored: the bytes are neighbours in the array as well.
            if (AddressMask == uint.MaxValue)
            {
                ReadOnlySpan<byte> bytes = Data.AsSpan((int)offset, 2);
                return bigEndian ? BinaryPrimitives.ReadUInt16BigEndian(bytes) : BinaryPrimitives.ReadUInt16LittleEndian(bytes);
            }
            // Each offset is masked on its own, so that a word at the end of a mirrored ROM takes its second byte from
            // the start of the ROM, as two byte reads do.
            uint b0 = Data[offset & AddressMask];
            uint b1 = Data[(offset + 1) & AddressMask];
            return (ushort)(bigEndian ? (b0 << 8) | b1 : (b1 << 8) | b0);
        }

        /// <summary>
        /// Reads four neighbouring bytes; all must lie in the range.
        /// </summary>
        /// <param name="address">
        /// The address of the first byte.
        /// </param>
        /// <param name="bigEndian">
        /// True when the first byte is the highest one.
        /// </param>
        /// <returns>
        /// The long word.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint Read32(uint address, bool bigEndian)
        {
            uint offset = address - StartAddress;
            if (AddressMask == uint.MaxValue)
            {
                ReadOnlySpan<byte> bytes = Data.AsSpan((int)offset, 4);
                return bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(bytes) : BinaryPrimitives.ReadUInt32LittleEndian(bytes);
            }
            // As in Read16.
            uint b0 = Data[offset & AddressMask];
            uint b1 = Data[(offset + 1) & AddressMask];
            uint b2 = Data[(offset + 2) & AddressMask];
            uint b3 = Data[(offset + 3) & AddressMask];
            return bigEndian ? (b0 << 24) | (b1 << 16) | (b2 << 8) | b3 : (b3 << 24) | (b2 << 16) | (b1 << 8) | b0;
        }

        /// <summary>
        /// Writes two neighbouring bytes, which must both lie in the range; ROM ignores them.
        /// </summary>
        /// <param name="address">
        /// The address of the first byte.
        /// </param>
        /// <param name="value">
        /// The word.
        /// </param>
        /// <param name="bigEndian">
        /// True when the first byte is the high one.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Write16(uint address, ushort value, bool bigEndian)
        {
            if (IsReadOnly) return;
            uint offset = address - StartAddress;
            if (AddressMask == uint.MaxValue)
            {
                Span<byte> bytes = Data.AsSpan((int)offset, 2);
                if (bigEndian) BinaryPrimitives.WriteUInt16BigEndian(bytes, value);
                else BinaryPrimitives.WriteUInt16LittleEndian(bytes, value);
                return;
            }
            // As in Read16.
            Data[offset & AddressMask] = (byte)(bigEndian ? value >> 8 : value);
            Data[(offset + 1) & AddressMask] = (byte)(bigEndian ? value : value >> 8);
        }

        /// <summary>
        /// Writes four neighbouring bytes, which must all lie in the range; ROM ignores them.
        /// </summary>
        /// <param name="address">
        /// The address of the first byte.
        /// </param>
        /// <param name="value">
        /// The long word.
        /// </param>
        /// <param name="bigEndian">
        /// True when the first byte is the highest one.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Write32(uint address, uint value, bool bigEndian)
        {
            if (IsReadOnly) return;
            uint offset = address - StartAddress;
            if (AddressMask == uint.MaxValue)
            {
                Span<byte> bytes = Data.AsSpan((int)offset, 4);
                if (bigEndian) BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
                else BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
                return;
            }
            // As in Read16; the lowest address first.
            uint inOrder = bigEndian ? BinaryPrimitives.ReverseEndianness(value) : value;
            Data[offset & AddressMask] = (byte)inOrder;
            Data[(offset + 1) & AddressMask] = (byte)(inOrder >> 8);
            Data[(offset + 2) & AddressMask] = (byte)(inOrder >> 16);
            Data[(offset + 3) & AddressMask] = (byte)(inOrder >> 24);
        }
    }
}
