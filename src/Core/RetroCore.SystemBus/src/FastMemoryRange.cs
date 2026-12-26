//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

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
    }
}
