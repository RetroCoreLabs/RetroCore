//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Chips;

namespace RetroCore.SystemBus
{
    /// <summary>
    /// The page tables of an <see cref="IPagedMemoryDevice"/> on a <see cref="SystemBus"/>, which a
    /// CPU may read and write plain memory through straight, for as long as that moves the same
    /// byte as going through the bus and nothing else would have seen the access.
    /// </summary>
    /// <remarks>
    /// <para>Opened with <see cref="SystemBus.OpenPagedMemoryWindow"/>; the paged counterpart of
    /// <see cref="DirectMemoryWindow"/>. The bus keeps <see cref="ReadPages"/> and
    /// <see cref="WritePages"/> up to date: they are the device's tables only while no memory
    /// intercept is installed, no memory streamer is attached, nobody subscribes to
    /// <see cref="SystemBus.MemoryAccessed"/>, the mapper's per-access logging is off, no enabled
    /// overlay and no fast range covers any address the tables cover, and the device is the first
    /// one in the bus's memory mapper (so no other device can answer before it). Otherwise they
    /// are null, and the CPU goes through the bus as before, so a debugger that starts watching
    /// memory sees every access from then on.</para>
    /// <para>The device's own on/off switch (<see cref="IChip.IsEnabled"/>) can change without
    /// the bus knowing, so <see cref="TryRead"/> and <see cref="TryWrite"/> ask it on every
    /// access.</para>
    /// </remarks>
    public sealed class PagedMemoryWindow
    {
        /// <summary>
        /// The device whose tables these are.
        /// </summary>
        public readonly IPagedMemoryDevice Device;

        // The device's tables, kept while ReadPages and WritePages are null.
        internal readonly byte[]?[] ReadTable;
        internal readonly byte[]?[] WriteTable;

        // The bus's address mask (SystemBus.SetAddressBusMask), applied first as the bus does.
        internal uint BusMask;

        private readonly int _pageShift;
        private readonly uint _offsetMask;
        private readonly uint _addressMask;
        private readonly uint _lastAddress;
        private readonly int[] _readBase;
        private readonly int[] _writeBase;

        /// <summary>
        /// The device's read page table while a read from it is the same as a bus read; null
        /// while it is not.
        /// </summary>
        public byte[]?[]? ReadPages;

        /// <summary>
        /// The device's write page table while a write into it is the same as a bus write; null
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
            _lastAddress = device.DirectLastAddress;
            _readBase = device.DirectReadPageBase;
            _writeBase = device.DirectWritePageBase;
            BusMask = 0xFFFFFFFFu;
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
            byte[]?[]? pages = ReadPages;
            uint a = address & BusMask;
            if (pages != null && a <= _lastAddress)
            {
                uint decoded = a & _addressMask;
                int page = (int)(decoded >> _pageShift);
                byte[]? cells = pages[page];
                if (cells != null && Device.IsEnabled)
                {
                    value = cells[_readBase[page] + (int)(decoded & _offsetMask)];
                    return true;
                }
            }
            value = 0;
            return false;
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
            byte[]?[]? pages = WritePages;
            uint a = address & BusMask;
            if (pages != null && a <= _lastAddress)
            {
                uint decoded = a & _addressMask;
                int page = (int)(decoded >> _pageShift);
                byte[]? cells = pages[page];
                if (cells != null && Device.IsEnabled)
                {
                    cells[_writeBase[page] + (int)(decoded & _offsetMask)] = value;
                    return true;
                }
            }
            return false;
        }
    }
}
