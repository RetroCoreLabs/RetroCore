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
    // Tells Kickstart about chip memory above 2 MB by changing its list of memory, as if it had counted further.
    // No real Amiga has such memory. Layout: exec/execbase.h, exec/nodes.h and exec/memory.h. An entry of the list
    // describes one block of memory and holds a chain of its free pieces; a piece starts with the address of the next one
    // and its own size.
    internal static class KickstartMemoryList
    {
        private const uint ExecBaseAt = 4;
        private const uint MemoryList = 322;

        private const uint EntryKind = 14;
        private const uint EntryFirstFree = 16;
        private const uint EntryLower = 20;
        private const uint EntryUpper = 24;
        private const uint EntryFreeBytes = 28;
        private const uint EntryBytes = 32;

        private const uint ChipKind = 0x0002;

        // Neither the list nor the chain of a sound system is near this long; it stops a broken one that goes in a circle.
        private const int MostSteps = 65536;

        // True when the list was changed.
        public static bool AddChipMemory(byte[] ram)
        {
            if (!TryFindEntry(ram, out uint entry)) return false;
            uint size = (uint)ram.Length;
            uint upper = Long(ram, entry + EntryUpper);
            if (upper >= size) return false;
            uint added = size - upper;

            // The address that points to the last free piece, and that piece.
            uint link = entry + EntryFirstFree;
            uint piece = 0;
            for (int i = 0; Long(ram, link) != 0; i++)
            {
                piece = link = Long(ram, link);
                if (i == MostSteps || !IsInside(ram, piece, 8)) return false;
            }

            if (piece != 0 && piece + Long(ram, piece + 4) == upper)
            {
                Put(ram, piece + 4, Long(ram, piece + 4) + added);
            }
            else
            {
                Put(ram, upper, 0);
                Put(ram, upper + 4, added);
                Put(ram, link, upper);
            }
            Put(ram, entry + EntryUpper, size);
            Put(ram, entry + EntryFreeBytes, Long(ram, entry + EntryFreeBytes) + added);
            return true;
        }

        // The entry for chip memory. The list ends with a node whose "next" is 0.
        private static bool TryFindEntry(byte[] ram, out uint entry)
        {
            entry = 0;
            uint execBase = Long(ram, ExecBaseAt);
            if (execBase == 0 || !IsInside(ram, execBase, MemoryList + 4)) return false;
            entry = Long(ram, execBase + MemoryList);
            for (int i = 0; i < MostSteps && IsInside(ram, entry, EntryBytes) && Long(ram, entry) != 0; i++)
            {
                if ((Long(ram, entry + EntryKind - 2) & ChipKind) != 0 && Long(ram, entry + EntryLower) < 0x10000) return true;
                entry = Long(ram, entry);
            }
            return false;
        }

        private static bool IsInside(byte[] ram, uint address, uint bytes) => (address & 1) == 0 && address < ram.Length && ram.Length - address >= bytes;

        private static uint Long(byte[] ram, uint address) => BinaryPrimitives.ReadUInt32BigEndian(ram.AsSpan((int)address));

        private static void Put(byte[] ram, uint address, uint value) => BinaryPrimitives.WriteUInt32BigEndian(ram.AsSpan((int)address), value);
    }
}
