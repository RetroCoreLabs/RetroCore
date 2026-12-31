//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace RetroCore.CPU.Base
{
    /// <summary>
    /// The list of the last instructions a CPU ran, for the debugger.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It holds records, not addresses: the address of the first of up to <see cref="MostInRecord"/> instructions that
    /// lie one behind the other, how many they are, and which of them are 2 bytes long. A CPU's own routine writes one
    /// record for each instruction. Generated code writes one for each straight piece, where it counts the instructions
    /// anyway. The addresses are worked out in <see cref="Copy"/>, when somebody asks.
    /// </para>
    /// <para>
    /// A record is 64 bits: the address in bits 31:0, the number of instructions in bits 36:32, and from bit 37 on one
    /// bit for each instruction but the last, set when it is 2 bytes long and clear when it is 4. The length of the last
    /// one says nothing about the others, so its bit is always clear. 0 is a record nobody has written.
    /// </para>
    /// <para>
    /// The same address twice in a row is one entry (a jump to itself, an instruction that is started again). A second
    /// record for it can then stand in the list and add nothing, but the one behind it always adds an address. So there
    /// are twice as many records as addresses are handed out, and the list is never shorter than it could be.
    /// </para>
    /// </remarks>
    public sealed unsafe class RecentInstructions
    {
        /// <summary>
        /// The most addresses <see cref="Copy"/> gives.
        /// </summary>
        public const int Capacity = 256;

        /// <summary>
        /// The most instructions one record can hold.
        /// </summary>
        public const int MostInRecord = 27;

        /// <summary>
        /// The bytes from <see cref="Address"/> to the 32-bit number of the record written last.
        /// </summary>
        public const int NewestOffset = Records * 8;

        /// <summary>
        /// What the number of a record is cut to with AND, so that it goes round.
        /// </summary>
        public const int NewestMask = Records - 1;

        /// <summary>
        /// What one instruction more or less makes of a record that holds only 4-byte ones and at least one behind.
        /// </summary>
        public const long OneInstruction = 1L << CountShift;

        private const int Records = 2 * Capacity;
        private const int CountShift = 32;
        private const int ShortShift = 37;
        private const uint CountMask = 31;

        // The records, and behind them the number of the one written last. The array never moves: generated code has
        // its address.
        private readonly ulong[] _memory;
        private readonly ulong* _records;

        /// <summary>
        /// Creates an empty list.
        /// </summary>
        public RecentInstructions()
        {
            _memory = GC.AllocateArray<ulong>(Records + 1, pinned: true);
            _records = (ulong*)Unsafe.AsPointer(ref MemoryMarshal.GetArrayDataReference(_memory));
        }

        /// <summary>
        /// Where the records are in the memory of this computer, for generated code. They stay there.
        /// </summary>
        public nint Address => (nint)_records;

        /// <summary>
        /// Makes a record.
        /// </summary>
        /// <param name="address">
        /// The address of the first instruction.
        /// </param>
        /// <param name="count">
        /// How many instructions lie one behind the other from there; 1 to <see cref="MostInRecord"/>.
        /// </param>
        /// <param name="shortOnes">
        /// Bit n is set when instruction n, counted from 0, is 2 bytes long. The others are 4.
        /// </param>
        /// <returns>
        /// The record.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="count"/> does not fit.
        /// </exception>
        public static ulong Record(uint address, int count, uint shortOnes = 0)
        {
            if (count < 1 || count > MostInRecord) throw new ArgumentOutOfRangeException(nameof(count), count, $"a record holds 1 to {MostInRecord} instructions");
            return Pack(address, (uint)count, shortOnes);
        }

        /// <summary>
        /// Notes one instruction, unless it is the one noted last.
        /// </summary>
        /// <param name="address">
        /// Its address.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Note(uint address)
        {
            // As short as it can be: with a client connected this is done for each instruction.
            ulong* records = _records;
            uint* newest = (uint*)(records + Records);
            uint at = *newest;
            ulong record = address | (1ul << CountShift);
            if (records[at] == record) return;
            at = (at + 1) & NewestMask;
            records[at] = record;
            *newest = at;
        }

        /// <summary>
        /// Takes back the newest instructions, which were noted and then did not run: generated code notes a whole piece
        /// at its start and may have to leave in the middle.
        /// </summary>
        /// <param name="instructions">
        /// How many.
        /// </param>
        public void TakeBack(int instructions)
        {
            uint* newest = (uint*)(_records + Records);
            uint left = (uint)instructions;
            while (left != 0)
            {
                ulong record = _records[*newest];
                uint count = (uint)(record >> CountShift) & CountMask;
                if (count == 0) return;
                if (count > left)
                {
                    _records[*newest] = Pack((uint)record, count - left, (uint)(record >> ShortShift));
                    return;
                }
                left -= count;
                _records[*newest] = 0;
                *newest = (*newest - 1) & NewestMask;
            }
        }

        /// <summary>
        /// Copies the addresses of the newest instructions, the oldest of them first.
        /// </summary>
        /// <param name="destination">
        /// Where to; no more are copied than fit.
        /// </param>
        /// <returns>
        /// How many were copied, at most <see cref="Capacity"/>.
        /// </returns>
        public int Copy(Span<uint> destination)
        {
            // Backwards from the newest one, then the order is turned round.
            int most = Math.Min(destination.Length, Capacity);
            int copied = 0;
            uint newest = *(uint*)(_records + Records);
            Span<uint> addresses = stackalloc uint[(int)CountMask];
            for (uint i = 0; i < Records && copied < most; i++)
            {
                ulong record = _records[(newest - i) & NewestMask];
                int count = (int)((record >> CountShift) & CountMask);
                if (count == 0) break;
                uint address = (uint)record;
                for (int k = 0; k < count; k++)
                {
                    addresses[k] = address;
                    address += ((record >> (ShortShift + k)) & 1) != 0 ? 2u : 4u;
                }
                for (int k = count - 1; k >= 0 && copied < most; k--)
                {
                    if (copied != 0 && destination[copied - 1] == addresses[k]) continue;
                    destination[copied++] = addresses[k];
                }
            }
            destination.Slice(0, copied).Reverse();
            return copied;
        }

        /// <summary>
        /// Forgets all.
        /// </summary>
        public void Clear() => Array.Clear(_memory);

        private static ulong Pack(uint address, uint count, uint shortOnes)
            => address | ((ulong)count << CountShift) | ((ulong)(shortOnes & ((1u << (int)(count - 1)) - 1)) << ShortShift);
    }
}
