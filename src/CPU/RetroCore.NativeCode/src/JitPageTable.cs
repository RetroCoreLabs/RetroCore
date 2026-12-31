//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.InteropServices;

namespace RetroCore.NativeCode
{
    /// <summary>
    /// A table generated code looks guest pages up in before it reads or writes guest RAM itself:
    /// one entry per slot, found by guest page number, holding where that page lies in the RAM
    /// array.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The table is in native memory, so its address never moves and generated code can name it
    /// as a constant. Each entry is 16 bytes: the tag (the guest page number plus 1, so 0 is an
    /// empty slot) at <see cref="TagOffset"/>, and the byte offset of the page's first byte in the
    /// RAM array at <see cref="RamOffset"/>. Slot <c>i</c> is at <c>i * EntryBytes</c>; the slot of
    /// a page is its number masked with <see cref="SlotMask"/>.
    /// </para>
    /// <para>
    /// The CPU fills an entry only for a page every access to which, by the kind of access the
    /// table is for, may go straight to the RAM array with no other check, and empties the table
    /// whenever that may have stopped being true. A page that is not in the table makes the
    /// generated code leave before the access, and the CPU then makes it its own way.
    /// </para>
    /// </remarks>
    public sealed unsafe class JitPageTable : IDisposable
    {
        private readonly int _slots;
        private readonly int[] _used;
        private byte* _entries;
        private int _usedCount;

        /// <summary>
        /// Bytes per entry.
        /// </summary>
        public const int EntryBytes = 16;

        /// <summary>
        /// Byte offset of the tag in an entry: the guest page number plus 1, or 0 for an empty slot.
        /// </summary>
        public const int TagOffset = 0;

        /// <summary>
        /// Byte offset in an entry of the page's offset in the RAM array.
        /// </summary>
        public const int RamOffset = 8;

        // How many filled slots are remembered one by one, so emptying a lightly used table clears
        // only those; past this, emptying clears the whole table.
        private const int UsedSlotsKept = 64;

        /// <summary>
        /// An empty table of <paramref name="slots"/> entries.
        /// </summary>
        /// <param name="slots">
        /// How many entries; a positive power of two.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="slots"/> is not a positive power of two.
        /// </exception>
        public JitPageTable(int slots)
        {
            if (slots <= 0 || (slots & (slots - 1)) != 0) throw new ArgumentOutOfRangeException(nameof(slots), slots, "must be a positive power of two");
            _slots = slots;
            _used = new int[UsedSlotsKept];
            _entries = (byte*)NativeMemory.AllocZeroed((nuint)slots * EntryBytes);
        }

        /// <summary>
        /// The address of slot 0, for generated code.
        /// </summary>
        /// <exception cref="ObjectDisposedException">
        /// The table was disposed.
        /// </exception>
        public nint Address
        {
            get
            {
                ObjectDisposedException.ThrowIf(_entries == null, this);
                return (nint)_entries;
            }
        }

        /// <summary>
        /// The mask that turns a guest page number into its slot.
        /// </summary>
        public ulong SlotMask => (ulong)(_slots - 1);

        /// <summary>
        /// How many times an entry was written since the table was made.
        /// </summary>
        public long Fills { get; private set; }

        /// <summary>
        /// How many times the table was emptied since it was made.
        /// </summary>
        public long Clears { get; private set; }

        /// <summary>
        /// Puts guest page <paramref name="page"/> in its slot, replacing whatever was there.
        /// </summary>
        /// <param name="page">
        /// The guest page number.
        /// </param>
        /// <param name="ramOffset">
        /// The byte offset of the page's first byte in the RAM array.
        /// </param>
        public void Fill(ulong page, ulong ramOffset)
        {
            int slot = (int)(page & SlotMask);
            ulong* entry = (ulong*)(_entries + (long)slot * EntryBytes);
            if (entry[0] == 0 && _usedCount <= UsedSlotsKept)
            {
                if (_usedCount < UsedSlotsKept) _used[_usedCount] = slot;
                _usedCount++;
            }
            entry[0] = page + 1;
            entry[1] = ramOffset;
            Fills++;
        }

        /// <summary>
        /// True when guest page <paramref name="page"/> is in the table, with its RAM offset.
        /// </summary>
        /// <param name="page">
        /// The guest page number.
        /// </param>
        /// <param name="ramOffset">
        /// The byte offset of the page's first byte in the RAM array, when found.
        /// </param>
        /// <returns>
        /// True when the page's slot holds it.
        /// </returns>
        public bool TryFind(ulong page, out ulong ramOffset)
        {
            ulong* entry = (ulong*)(_entries + (long)(page & SlotMask) * EntryBytes);
            ramOffset = entry[1];
            return entry[0] == page + 1;
        }

        /// <summary>
        /// Empties the slot of guest page <paramref name="page"/>, whatever page it holds.
        /// </summary>
        /// <param name="page">
        /// The guest page number.
        /// </param>
        public void Forget(ulong page)
        {
            ulong* entry = (ulong*)(_entries + (long)(page & SlotMask) * EntryBytes);
            entry[0] = 0;
            entry[1] = 0;
        }

        /// <summary>
        /// Empties every entry.
        /// </summary>
        public void Clear()
        {
            if (_usedCount == 0) return;
            if (_usedCount <= UsedSlotsKept)
            {
                for (int i = 0; i < _usedCount; i++)
                {
                    ulong* entry = (ulong*)(_entries + (long)_used[i] * EntryBytes);
                    entry[0] = 0;
                    entry[1] = 0;
                }
            }
            else
            {
                NativeMemory.Clear(_entries, (nuint)_slots * EntryBytes);
            }
            _usedCount = 0;
            Clears++;
        }

        /// <summary>
        /// Frees the table's memory. Generated code that names it must not run afterwards.
        /// </summary>
        public void Dispose()
        {
            if (_entries == null) return;
            NativeMemory.Free(_entries);
            _entries = null;
        }
    }
}
