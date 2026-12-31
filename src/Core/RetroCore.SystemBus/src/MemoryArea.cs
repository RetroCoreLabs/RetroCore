//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Numerics;
using RetroCore.Abstractions.Memory;

namespace RetroCore.SystemBus
{
    /// <summary>
    /// A run of addresses on the flat bus that the same RAM, ROM or overlay answers, or that goes to the devices.
    /// </summary>
    /// <remarks>
    /// It is what the search through the overlays and the memory ranges finds for an address, together with how far
    /// to both sides the answer is the same. It is never changed; when the map changes, another
    /// <see cref="MemoryAreaTable"/> is used.
    /// </remarks>
    internal sealed class MemoryArea
    {
        /// <summary>
        /// The table it is in.
        /// </summary>
        public readonly MemoryAreaTable Table;

        /// <summary>
        /// The first address.
        /// </summary>
        public readonly uint Start;

        /// <summary>
        /// How many addresses from <see cref="Start"/> are in the area.
        /// </summary>
        public readonly uint Bytes;

        /// <summary>
        /// How many addresses from <see cref="Start"/> begin a word that lies in the area with both bytes.
        /// </summary>
        public readonly uint Words;

        /// <summary>
        /// The same for a long.
        /// </summary>
        public readonly uint Longs;

        /// <summary>
        /// <see cref="Words"/> when memory answers a read, else 0.
        /// </summary>
        public readonly uint ReadWords;

        /// <summary>
        /// <see cref="Longs"/> when memory answers a read, else 0.
        /// </summary>
        public readonly uint ReadLongs;

        /// <summary>
        /// <see cref="Words"/> when <see cref="WriteData"/> takes a write, else 0.
        /// </summary>
        public readonly uint WriteWords;

        /// <summary>
        /// <see cref="Longs"/> when <see cref="WriteData"/> takes a write, else 0.
        /// </summary>
        public readonly uint WriteLongs;

        /// <summary>
        /// The memory that answers a read, or null when a device does.
        /// </summary>
        public readonly byte[]? ReadData;

        /// <summary>
        /// The memory that takes a write, or null when <see cref="IsForDevices"/> says it is a device, or when a write
        /// does more than store: it ends an overlay or is dropped.
        /// </summary>
        public readonly byte[]? WriteData;

        /// <summary>
        /// The address of the first byte of <see cref="ReadData"/>.
        /// </summary>
        public readonly uint ReadBase;

        /// <summary>
        /// The address of the first byte of <see cref="WriteData"/>.
        /// </summary>
        public readonly uint WriteBase;

        /// <summary>
        /// The offset bits of <see cref="ReadData"/>: memory smaller than its range repeats.
        /// </summary>
        public readonly uint ReadMask;

        /// <summary>
        /// The offset bits of <see cref="WriteData"/>.
        /// </summary>
        public readonly uint WriteMask;

        /// <summary>
        /// Who answers a read, as the listeners of the bus are told: "overlay" or "ram".
        /// </summary>
        public readonly string ReadBy = string.Empty;

        /// <summary>
        /// Who takes a write, in the same words.
        /// </summary>
        public readonly string WriteBy = string.Empty;

        /// <summary>
        /// True when no overlay and no memory range has the area: every access goes to the devices.
        /// </summary>
        public readonly bool IsForDevices;

        /// <summary>
        /// The area found before this one, or null.
        /// </summary>
        public readonly MemoryArea? Next;

        /// <summary>
        /// Makes an area with no address in it, for a place in the table nobody has asked for.
        /// </summary>
        /// <param name="table">
        /// The table it is in.
        /// </param>
        public MemoryArea(MemoryAreaTable table)
        {
            Table = table;
        }

        /// <summary>
        /// Searches the overlays and then the ranges, the first that has the address answers.
        /// </summary>
        /// <param name="table">
        /// The table it is in.
        /// </param>
        /// <param name="next">
        /// The area found before this one.
        /// </param>
        /// <param name="address">
        /// An address in the area.
        /// </param>
        /// <param name="last">
        /// The last address of the bus.
        /// </param>
        /// <param name="overlays">
        /// The overlays that are on, in the order in which they are asked.
        /// </param>
        /// <param name="ranges">
        /// The memory ranges, in the order in which they are asked.
        /// </param>
        public MemoryArea(MemoryAreaTable table, MemoryArea? next, uint address, uint last, MemoryOverlay[] overlays, FastMemoryRange[] ranges)
        {
            Table = table;
            Next = next;
            uint first = 0;
            bool isWriteKnown = false;
            IsForDevices = true;
            for (int i = 0; i < overlays.Length; i++)
            {
                ref readonly MemoryOverlay overlay = ref overlays[i];
                if (!Narrow(address, overlay.StartAddress, overlay.EndAddress, ref first, ref last) || ReadData != null) continue;
                IsForDevices = false;
                ReadData = overlay.Data;
                ReadBase = overlay.StartAddress;
                ReadMask = uint.MaxValue;
                ReadBy = "overlay";
                // The silicon decodes a ROM overlay for reads only, so a plain one lets the write go on to the ranges.
                isWriteKnown = !overlay.ReadOnly || overlay.DisableOnWrite || overlay.DropsWrites;
                if (overlay.ReadOnly) continue;
                WriteData = overlay.Data;
                WriteBase = overlay.StartAddress;
                WriteMask = uint.MaxValue;
                WriteBy = "overlay";
            }
            for (int i = 0; i < ranges.Length; i++)
            {
                ref readonly FastMemoryRange range = ref ranges[i];
                if (!Narrow(address, range.StartAddress, range.EndAddress, ref first, ref last)) continue;
                IsForDevices = false;
                if (ReadData == null)
                {
                    ReadData = range.Data;
                    ReadBase = range.StartAddress;
                    ReadMask = range.AddressMask;
                    ReadBy = "ram";
                }
                // A write passes over a ROM range to RAM behind it.
                if (isWriteKnown || range.IsReadOnly) continue;
                isWriteKnown = true;
                WriteData = range.Data;
                WriteBase = range.StartAddress;
                WriteMask = range.AddressMask;
                WriteBy = "ram";
            }

            Start = first;
            uint more = last - first;
            // The whole address space is one more than fits; its last address is then searched for each time.
            Bytes = more == uint.MaxValue ? more : more + 1;
            // Bytes that are not neighbours in the memory cannot be read together.
            if (!IsRun(ReadMask) || !IsRun(WriteMask)) return;
            Words = more;
            Longs = more < 3 ? 0 : more - 2;
            if (ReadData != null)
            {
                ReadWords = Words;
                ReadLongs = Longs;
            }
            if (WriteData == null) return;
            WriteWords = Words;
            WriteLongs = Longs;
        }

        // Cuts the area so that it is wholly inside or wholly outside a range; true when it is inside.
        private static bool Narrow(uint address, uint start, uint end, ref uint first, ref uint last)
        {
            if (address < start)
            {
                if (start - 1 < last) last = start - 1;
                return false;
            }
            if (address > end)
            {
                if (end + 1 > first) first = end + 1;
                return false;
            }
            if (start > first) first = start;
            if (end < last) last = end;
            return true;
        }

        private static bool IsRun(uint mask) => mask == uint.MaxValue || BitOperations.IsPow2(mask + 1);
    }
}
