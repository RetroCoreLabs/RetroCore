//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.Microcode.ND5000UC
{
    /// <summary>
    /// The memory seam the microengine's memory operations target.
    /// </summary>
    /// <remarks>
    /// Addresses are BYTE addresses (the ADACT address arithmetic works in bytes - the
    /// SINTRAN halfword offset is byte/2, MAILBOX-MICROCODE-PSEUDOCODE.md section 3.10).
    /// Multi-byte accesses are big-endian, matching the ND-500/5000 memory order. Widths
    /// are 1, 2 or 4 bytes (TYP,BY / TYP,HW / TYP,W|TYP,F); 64-bit types are wired when
    /// needed. Implementations map this onto plain RAM, the 5MPM shared-memory window, or
    /// RetroCore's SystemBus at integration time.
    /// </remarks>
    public interface IMicroMemory
    {
        /// <summary>
        /// Reads a big-endian value.
        /// </summary>
        /// <param name="byteAddress">
        /// The byte address of the most significant byte.
        /// </param>
        /// <param name="byteWidth">
        /// The access width: 1, 2 or 4 bytes.
        /// </param>
        /// <returns>
        /// The value, right-aligned.
        /// </returns>
        uint Read(uint byteAddress, int byteWidth);

        /// <summary>
        /// Writes a big-endian value.
        /// </summary>
        /// <param name="byteAddress">
        /// The byte address of the most significant byte.
        /// </param>
        /// <param name="byteWidth">
        /// The access width: 1, 2 or 4 bytes.
        /// </param>
        /// <param name="value">
        /// The value, right-aligned; bits above the width are ignored.
        /// </param>
        void Write(uint byteAddress, int byteWidth, uint value);
    }

    /// <summary>
    /// Simple byte-array-backed memory for tests and bring-up.
    /// </summary>
    public sealed class ArrayMicroMemory : IMicroMemory
    {
        /// <summary>
        /// The backing bytes. Public array per the hot-path rules; tests inspect it
        /// directly.
        /// </summary>
        public readonly byte[] Bytes;

        /// <summary>
        /// Creates a zero-filled memory.
        /// </summary>
        /// <param name="size">
        /// The size in bytes.
        /// </param>
        public ArrayMicroMemory(int size)
        {
            Bytes = new byte[size];
        }

        /// <inheritdoc/>
        public uint Read(uint byteAddress, int byteWidth)
        {
            uint value = 0;
            for (int i = 0; i < byteWidth; i++)
            {
                value = (value << 8) | Bytes[byteAddress + i];
            }
            return value;
        }

        /// <inheritdoc/>
        public void Write(uint byteAddress, int byteWidth, uint value)
        {
            for (int i = byteWidth - 1; i >= 0; i--)
            {
                Bytes[byteAddress + (uint)i] = (byte)value;
                value >>= 8;
            }
        }
    }
}
