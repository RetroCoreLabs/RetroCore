//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;

namespace RetroCore.Machines.Amiga.Board
{
    // Kickstart's list of free memory, as it lies in chip memory. The structures are in Commodore's include files
    // exec/execbase.h, exec/lists.h, exec/nodes.h and exec/memory.h; how they are used is in the ROM Kernel
    // Reference Manual, Libraries, the chapter on memory allocation.
    internal static class KickstartMemoryList
    {
        // Kickstart counts chip memory to here.
        private const uint LargestCounted = 0x200000;

        // The address of ExecBase is always at 4.
        private const uint ExecBasePointer = 4;

        // struct ExecBase: MemList, whose first long word is lh_Head.
        private const uint MemList = 322;

        // struct MemHeader: a struct Node of 14 bytes, then the fields. mh_Upper is the last address and one.
        private const uint NextHeader = 0;
        private const uint Attributes = 14;
        private const uint First = 16;
        private const uint Lower = 20;
        private const uint Upper = 24;
        private const uint Free = 28;
        private const uint HeaderSize = 32;
        private const int ChipAttribute = 2;

        // struct MemChunk: one free piece. The pieces lie in the order of their addresses.
        private const uint NextChunk = 0;
        private const uint Bytes = 4;

        // MEM_BLOCKSIZE: every piece begins at a multiple of this and is a multiple of it long.
        private const uint BlockSize = 8;

        // A choice: a longer list of memory areas goes round in a circle.
        private const int MostHeaders = 64;

        /// <summary>
        /// Gives the chip memory above 2 MB to Kickstart, as FreeMem gives back a block that was in use.
        /// </summary>
        /// <param name="ram">
        /// The whole chip memory; Kickstart has made its list in it.
        /// </param>
        /// <returns>
        /// True when the list was changed; false when there is nothing to add or the list is not whole.
        /// </returns>
        public static bool AddChipMemory(byte[] ram)
        {
            uint end = (uint)ram.Length & ~(BlockSize - 1);
            if (end <= LargestCounted) return false;
            if (!FindChipHeader(ram, out uint header)) return false;
            uint start = Long(ram, header + Upper);
            // Below 2 MB nobody can tell who owns what lies above the end of the entry.
            if (start < LargestCounted || start >= end || start % BlockSize != 0) return false;
            if (!FindLastChunk(ram, header, start, out uint last)) return false;

            uint size = end - start;
            SetLong(ram, header + Upper, end);
            SetLong(ram, header + Free, Long(ram, header + Free) + size);
            if (last != 0 && last + Long(ram, last + Bytes) == start)
            {
                // The last free piece reaches up to the new memory: they become one piece.
                SetLong(ram, last + Bytes, Long(ram, last + Bytes) + size);
                return true;
            }
            SetLong(ram, start + NextChunk, 0);
            SetLong(ram, start + Bytes, size);
            SetLong(ram, last != 0 ? last + NextChunk : header + First, start);
            return true;
        }

        private static bool FindChipHeader(byte[] ram, out uint header)
        {
            header = 0;
            uint execBase = Long(ram, ExecBasePointer);
            if (!IsInside(ram, execBase, MemList + 4)) return false;
            uint node = Long(ram, execBase + MemList);
            for (int i = 0; i < MostHeaders; i++)
            {
                // The end of the list is a node with no successor: lh_Tail, which is always 0.
                if (!IsInside(ram, node, 4)) return false;
                uint next = Long(ram, node + NextHeader);
                if (next == 0 || !IsInside(ram, node, HeaderSize)) return false;
                if ((BinaryPrimitives.ReadUInt16BigEndian(ram.AsSpan((int)(node + Attributes))) & ChipAttribute) != 0)
                {
                    header = node;
                    return true;
                }
                node = next;
            }
            return false;
        }

        // Goes through all free pieces; last is 0 when there are none. False when one is not where it can be, or when
        // together they are not mh_Free: exec stops the machine on such a list, so it is left as it is.
        private static bool FindLastChunk(byte[] ram, uint header, uint upper, out uint last)
        {
            last = 0;
            uint free = 0;
            uint lowest = Long(ram, header + Lower);
            uint chunk = Long(ram, header + First);
            while (chunk != 0)
            {
                // Each piece lies above the one before it, so the walk comes to an end.
                if (chunk < lowest || chunk >= upper || chunk % BlockSize != 0) return false;
                uint size = Long(ram, chunk + Bytes);
                if (size == 0 || size % BlockSize != 0 || size > upper - chunk) return false;
                free += size;
                last = chunk;
                lowest = chunk + size;
                chunk = Long(ram, chunk + NextChunk);
            }
            return free == Long(ram, header + Free);
        }

        private static bool IsInside(byte[] ram, uint address, uint size) =>
            (address & 1) == 0 && address != 0 && address <= (uint)ram.Length - size;

        private static uint Long(byte[] ram, uint address) => BinaryPrimitives.ReadUInt32BigEndian(ram.AsSpan((int)address));

        private static void SetLong(byte[] ram, uint address, uint value) => BinaryPrimitives.WriteUInt32BigEndian(ram.AsSpan((int)address), value);
    }
}
