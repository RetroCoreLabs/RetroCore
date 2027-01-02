//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;

namespace RetroCore.CPU.Microcode.ND500UC
{
    /// <summary>
    /// The memory seam the microengine's memory operations will target (the ND-500
    /// data/instruction memory channels, or the 5MPM shared-memory window at
    /// integration time).
    /// </summary>
    /// <remarks>
    /// Addresses are BYTE addresses; multi-byte accesses are big-endian, matching the
    /// ND-500 memory order. Widths are 1, 2 or 4 bytes (TYP,BY / TYP,HW / TYP,W).
    /// The init path issues NO memory operations at all - verified by tracing
    /// CONT-STORE-10611 from address 0 to IDLE, 56 words, not one with the memory-request
    /// bit set - which is why this interface could be a bare seam at milestone 1.
    /// <para>CORRECTED 2026-09-28. The note here used to add that "the engine
    /// currently throws when a word sets MEMRQ". That stopped being true at milestone 3b: memory
    /// requests are real, they go through the MMS channels, and a word setting MEMRQ is ordinary
    /// rather than fatal.</para>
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

        /// <summary>
        /// Reads a big-endian value, when there is memory at the address.
        /// </summary>
        /// <remarks>
        /// A memory that has an end, or holes, answers false for an address with nothing behind it, and the processor then does what the machine does
        /// when memory does not answer. A memory that does not say otherwise answers for every address.
        /// </remarks>
        /// <param name="byteAddress">
        /// The byte address of the most significant byte.
        /// </param>
        /// <param name="byteWidth">
        /// The access width: 1, 2 or 4 bytes.
        /// </param>
        /// <param name="value">
        /// The value, right-aligned; 0 when there is no memory there.
        /// </param>
        /// <returns>
        /// True when the memory answered.
        /// </returns>
        bool TryRead(uint byteAddress, int byteWidth, out uint value)
        {
            value = Read(byteAddress, byteWidth);
            return true;
        }

        /// <summary>
        /// Writes a big-endian value, when there is memory at the address.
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
        /// <returns>
        /// True when the memory answered; false when there is no memory there, and nothing was written.
        /// </returns>
        bool TryWrite(uint byteAddress, int byteWidth, uint value)
        {
            Write(byteAddress, byteWidth, value);
            return true;
        }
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

        // Apart from the check, which runs at every access.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private InvalidOperationException OutsideMemory(uint byteAddress, int byteWidth, bool writing)
        {
            return new InvalidOperationException(
                $"{(writing ? "write" : "read")} of {byteWidth} byte(s) at 0x{byteAddress:X8} is outside this "
                + $"{Bytes.Length}-byte flat memory (no MMU behind it). Either the program computed a wild "
                + "address, or the bench needs more memory than it was given.");
        }

        /// <summary>
        /// Rejects an access that runs off the end of this flat memory, naming the
        /// address, so the caller gets a DIAGNOSIS instead of a bare
        /// <see cref="IndexOutOfRangeException"/>.
        /// </summary>
        /// <remarks>
        /// This memory is a flat array with no MMU behind it, so a program that
        /// computes a wild address just walks off the end. That surfaced as
        /// <c>IndexOutOfRangeException: Index was outside the bounds of the array</c>
        /// - true, useless, and indistinguishable from an engine defect. INIT's 36
        /// golden vectors died that way and the message named neither the address
        /// nor the width. Reading an exception is how the LIND/CIND hole was found;
        /// an exception that says nothing wastes that.
        /// <para>One bounds check per ACCESS, not per byte - the array indexing was
        /// already checking every byte, so this is not a new cost.</para>
        /// </remarks>
        private void RequireInRange(uint byteAddress, int byteWidth, bool writing)
        {
            if (byteAddress + (ulong)(uint)byteWidth > (ulong)Bytes.Length)
            {
                throw OutsideMemory(byteAddress, byteWidth, writing);
            }
        }

        /// <inheritdoc/>
        public uint Read(uint byteAddress, int byteWidth)
        {
            RequireInRange(byteAddress, byteWidth, false);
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
            RequireInRange(byteAddress, byteWidth, true);
            for (int i = byteWidth - 1; i >= 0; i--)
            {
                Bytes[byteAddress + (uint)i] = (byte)value;
                value >>= 8;
            }
        }

        /// <inheritdoc/>
        public bool TryRead(uint byteAddress, int byteWidth, out uint value)
        {
            value = 0;
            if (byteAddress + (ulong)(uint)byteWidth > (ulong)Bytes.Length)
            {
                return false;
            }

            for (int i = 0; i < byteWidth; i++)
            {
                value = (value << 8) | Bytes[byteAddress + i];
            }

            return true;
        }

        /// <inheritdoc/>
        public bool TryWrite(uint byteAddress, int byteWidth, uint value)
        {
            if (byteAddress + (ulong)(uint)byteWidth > (ulong)Bytes.Length)
            {
                return false;
            }

            for (int i = byteWidth - 1; i >= 0; i--)
            {
                Bytes[byteAddress + (uint)i] = (byte)value;
                value >>= 8;
            }

            return true;
        }
    }
}
