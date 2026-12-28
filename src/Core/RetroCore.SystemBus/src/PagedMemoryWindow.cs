//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Chips;

namespace RetroCore.SystemBus
{
    /// <summary>
    /// Page tables of plain memory on a <see cref="SystemBus"/>, which a CPU may read and write
    /// through straight, for as long as that moves the same byte as going through the bus and
    /// nothing else would have seen the access.
    /// </summary>
    /// <remarks>
    /// <para>The paged counterpart of <see cref="DirectMemoryWindow"/>, of two kinds. On a board
    /// whose chip set decodes the memory they are the tables of that <see cref="IPagedMemoryDevice"/>
    /// (<see cref="SystemBus.OpenPagedMemoryWindow(IPagedMemoryDevice)"/>); on a board whose RAM and
    /// ROM are ranges of the bus, the bus makes them from its ranges
    /// (<see cref="SystemBus.OpenPagedMemoryWindow(uint)"/>, which says which pages are in them).</para>
    /// <para>The bus keeps <see cref="ReadPages"/> and
    /// <see cref="WritePages"/> up to date: they are a device's tables only while no memory
    /// intercept is installed, no memory streamer is attached, nobody subscribes to
    /// <see cref="SystemBus.MemoryAccessed"/>, the mapper's per-access logging is off, no enabled
    /// overlay and no fast range covers any address the tables cover, and the device is on
    /// (<see cref="IPagedMemoryDevice.EnabledChanged"/> tells the bus) and the first one in the bus's
    /// memory mapper (so no other device can answer before it). Otherwise they
    /// are null, and the CPU goes through the bus as before, so a debugger that starts watching
    /// memory sees every access from then on.</para>
    /// </remarks>
    public sealed class PagedMemoryWindow
    {
        // The pages of the tables the bus makes of its own memory: 4 KB, so that an option ROM of
        // a few KB does not take the RAM next to it away.
        internal const int OwnPageShift = 12;
        internal const int OwnPageBytes = 1 << OwnPageShift;

        /// <summary>
        /// The device whose tables these are; null for the bus's own memory.
        /// </summary>
        public readonly IPagedMemoryDevice? Device;

        // The tables, kept while ReadPages and WritePages are null.
        internal readonly byte[]?[] ReadTable;
        internal readonly byte[]?[] WriteTable;

        // The bus's address mask (SystemBus.SetAddressBusMask), applied first as the bus does.
        internal uint BusMask;

        private readonly int _pageShift;
        private readonly uint _offsetMask;
        private readonly uint _addressMask;
        private readonly int[] _readBase;
        private readonly int[] _writeBase;

        // The last address the tables cover.
        internal readonly uint LastAddress;

        /// <summary>
        /// The read page table while a read from it is the same as a bus read; null
        /// while it is not.
        /// </summary>
        public byte[]?[]? ReadPages;

        /// <summary>
        /// The write page table while a write into it is the same as a bus write; null
        /// while it is not.
        /// </summary>
        public byte[]?[]? WritePages;

        /// <summary>
        /// Makes a closed window on one device's tables; the bus opens it.
        /// </summary>
        /// <param name="device">
        /// The paged device.
        /// </param>
        internal PagedMemoryWindow(IPagedMemoryDevice device)
        {
            Device = device;
            ReadTable = device.DirectReadPages;
            WriteTable = device.DirectWritePages;
            _pageShift = device.DirectPageShift;
            _offsetMask = (1u << device.DirectPageShift) - 1u;
            _addressMask = device.DirectAddressMask;
            LastAddress = device.DirectLastAddress;
            _readBase = device.DirectReadPageBase;
            _writeBase = device.DirectWritePageBase;
            BusMask = 0xFFFFFFFFu;
        }

        /// <summary>
        /// Makes a closed window with empty tables for the bus's own memory; the bus fills the
        /// tables (<see cref="SetPage"/>) and opens it.
        /// </summary>
        /// <param name="lastAddress">The last address to cover; the last one of a page.</param>
        internal PagedMemoryWindow(uint lastAddress)
        {
            int pages = (int)(lastAddress >> OwnPageShift) + 1;
            ReadTable = new byte[]?[pages];
            WriteTable = new byte[]?[pages];
            _pageShift = OwnPageShift;
            _offsetMask = OwnPageBytes - 1u;
            _addressMask = 0xFFFFFFFFu;
            LastAddress = lastAddress;
            _readBase = new int[pages];
            _writeBase = new int[pages];
            BusMask = 0xFFFFFFFFu;
        }

        /// <summary>
        /// Puts one page of the bus's own memory in the tables.
        /// </summary>
        /// <param name="page">The page's number.</param>
        /// <param name="read">The array its bytes are read from, or null to read over the bus.</param>
        /// <param name="readBase">Where in that array the page begins.</param>
        /// <param name="write">The array its bytes are written to, or null to write over the bus.</param>
        /// <param name="writeBase">Where in that array the page begins.</param>
        internal void SetPage(int page, byte[]? read, int readBase, byte[]? write, int writeBase)
        {
            ReadTable[page] = read;
            _readBase[page] = readBase;
            WriteTable[page] = write;
            _writeBase[page] = writeBase;
        }

        /// <summary>
        /// Reads one byte of plain memory from the read table, when the window is open and the
        /// address is on a page of plain memory.
        /// </summary>
        /// <param name="address">
        /// The bus address, as the CPU would pass it to <c>ReadMemory</c>.
        /// </param>
        /// <param name="value">
        /// The byte read, or 0 when nothing was read.
        /// </param>
        /// <returns>
        /// True when the byte was read; false when the caller must read through the bus.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryRead(uint address, out byte value)
        {
            byte[]? cells = Find(ReadPages, _readBase, address, 1, out int index);
            value = cells != null ? cells[index] : (byte)0;
            return cells != null;
        }

        /// <summary>
        /// Reads a 16-bit word, low byte first, when both bytes are on one page of plain memory.
        /// </summary>
        /// <param name="address">The bus address of the low byte.</param>
        /// <param name="value">The word read, or 0 when nothing was read.</param>
        /// <returns>True when the word was read; false when the caller must read through the bus.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryReadWord(uint address, out ushort value)
        {
            byte[]? cells = Find(ReadPages, _readBase, address, 2, out int index);
            value = cells != null ? BinaryPrimitives.ReadUInt16LittleEndian(cells.AsSpan(index, 2)) : (ushort)0;
            return cells != null;
        }

        /// <summary>
        /// Reads a 32-bit dword, lowest byte first, when all four bytes are on one page of plain
        /// memory.
        /// </summary>
        /// <param name="address">The bus address of the lowest byte.</param>
        /// <param name="value">The dword read, or 0 when nothing was read.</param>
        /// <returns>True when the dword was read; false when the caller must read through the bus.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryReadDword(uint address, out uint value)
        {
            byte[]? cells = Find(ReadPages, _readBase, address, 4, out int index);
            value = cells != null ? BinaryPrimitives.ReadUInt32LittleEndian(cells.AsSpan(index, 4)) : 0u;
            return cells != null;
        }

        /// <summary>
        /// Reads the aligned 16 bytes an address lies in, when they are all on one page of plain memory.
        /// </summary>
        /// <param name="address">A bus address in the block.</param>
        /// <param name="low">The first eight bytes, the lowest address in the low 8 bits.</param>
        /// <param name="high">The other eight.</param>
        /// <returns>True when the block was read; false when the caller must read through the bus.</returns>
        public bool TryReadBlock(uint address, out ulong low, out ulong high)
        {
            byte[]? cells = Find(ReadPages, _readBase, address & ~15u, 16, out int index);
            if (cells == null)
            {
                low = 0ul;
                high = 0ul;
                return false;
            }
            ReadOnlySpan<byte> block = cells.AsSpan(index, 16);
            low = BinaryPrimitives.ReadUInt64LittleEndian(block);
            high = BinaryPrimitives.ReadUInt64LittleEndian(block.Slice(8));
            return true;
        }

        /// <summary>
        /// Writes one byte of plain memory into the write table, when the window is open and the
        /// address is on a page of plain memory.
        /// </summary>
        /// <param name="address">
        /// The bus address, as the CPU would pass it to <c>WriteMemory</c>.
        /// </param>
        /// <param name="value">
        /// The byte to write.
        /// </param>
        /// <returns>
        /// True when the byte was written; false when the caller must write through the bus
        /// (nothing was written).
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryWrite(uint address, byte value)
        {
            byte[]? cells = Find(WritePages, _writeBase, address, 1, out int index);
            if (cells != null) cells[index] = value;
            return cells != null;
        }

        /// <summary>
        /// Writes a 16-bit word, low byte first, when both bytes are on one page of plain memory.
        /// </summary>
        /// <param name="address">The bus address of the low byte.</param>
        /// <param name="value">The word to write.</param>
        /// <returns>True when the word was written; false when the caller must write through the bus (nothing was written).</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryWriteWord(uint address, ushort value)
        {
            byte[]? cells = Find(WritePages, _writeBase, address, 2, out int index);
            if (cells != null) BinaryPrimitives.WriteUInt16LittleEndian(cells.AsSpan(index, 2), value);
            return cells != null;
        }

        /// <summary>
        /// Writes a 32-bit dword, lowest byte first, when all four bytes are on one page of plain
        /// memory.
        /// </summary>
        /// <param name="address">The bus address of the lowest byte.</param>
        /// <param name="value">The dword to write.</param>
        /// <returns>True when the dword was written; false when the caller must write through the bus (nothing was written).</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryWriteDword(uint address, uint value)
        {
            byte[]? cells = Find(WritePages, _writeBase, address, 4, out int index);
            if (cells != null) BinaryPrimitives.WriteUInt32LittleEndian(cells.AsSpan(index, 4), value);
            return cells != null;
        }

        // The array that holds all bytes of an access, and the index of its first byte; null when
        // the window is closed, a byte is above the tables, the page is not plain memory, the
        // device is switched off, or the access reaches the next page (which may be another bank
        // or a register).
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private byte[]? Find(byte[]?[]? pages, int[] pageBase, uint address, uint bytes, out int index)
        {
            index = 0;
            uint a = address & BusMask;
            if (pages == null || a > LastAddress) return null;
            uint decoded = a & _addressMask;
            uint offset = decoded & _offsetMask;
            if (offset > _offsetMask + 1u - bytes) return null;
            int page = (int)(decoded >> _pageShift);
            byte[]? cells = pages[page];
            if (cells == null) return null;
            index = pageBase[page] + (int)offset;
            return cells;
        }
    }
}
