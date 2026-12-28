//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// Tells that a chip was switched on or off (<see cref="IChip.IsEnabled"/>).
    /// </summary>
    public delegate void ChipEnabledChangedHandler();

    /// <summary>
    /// A memory device whose plain memory is two tables of fixed-size pages, one for reads and
    /// one for writes, each page either an array of bytes the access can use straight or nothing
    /// (the access must go through <see cref="IMemoryDevice.ReadByte"/> or
    /// <see cref="IMemoryDevice.WriteByte"/>).
    /// </summary>
    /// <remarks>
    /// <para>A chipset that decodes DRAM banks, shadow RAM and the ISA bus by page (the CS4031
    /// on the 486 PC/AT board) keeps such a table already. Handing it out lets the bus give a CPU
    /// a <c>PagedMemoryWindow</c>: the CPU reads a byte of plain memory from the table instead of
    /// going through the bus, the mapper and <see cref="IMemoryDevice.ReadByte"/> for every byte.</para>
    /// <para>The device promises, for every address A no higher than
    /// <see cref="DirectLastAddress"/>, with page P = (A &amp; <see cref="DirectAddressMask"/>)
    /// &gt;&gt; <see cref="DirectPageShift"/> and offset O = A &amp; ((1 &lt;&lt;
    /// <see cref="DirectPageShift"/>) - 1): when <c>DirectReadPages[P]</c> is not null,
    /// <see cref="IMemoryDevice.IsMappedAddress"/> is true for A, and
    /// <see cref="IMemoryDevice.ReadByte"/> of A returns
    /// <c>DirectReadPages[P][DirectReadPageBase[P] + O]</c> and has no other effect. A page whose
    /// read does anything else (a register, the ISA bus, a fault) is null in the table. In the same
    /// way, when <c>DirectWritePages[P]</c> is not null, <see cref="IMemoryDevice.WriteByte"/> of
    /// A stores the byte at <c>DirectWritePages[P][DirectWritePageBase[P] + O]</c> and does nothing
    /// else; a page whose write does anything more (two banks taking the same byte, a register,
    /// the ISA bus) is null.</para>
    /// <para>The arrays are the device's own, changed in place whenever its memory map changes,
    /// so a reader always sees the current map.</para>
    /// </remarks>
    public interface IPagedMemoryDevice : IMemoryDevice
    {
        /// <summary>
        /// Raised after <see cref="IChip.IsEnabled"/> has changed: the bus closes the window on the tables
        /// of a device that is off, so a CPU need not ask at every access.
        /// </summary>
        event ChipEnabledChangedHandler? EnabledChanged;

        /// <summary>
        /// The page size as a power of two: a page is 1 &lt;&lt; DirectPageShift bytes.
        /// </summary>
        int DirectPageShift { get; }

        /// <summary>
        /// The address bits that pick the page and the offset in it; the bits above are not
        /// decoded for plain memory.
        /// </summary>
        uint DirectAddressMask { get; }

        /// <summary>
        /// The highest address the page table covers; any higher address goes through
        /// <see cref="IMemoryDevice.ReadByte"/>.
        /// </summary>
        uint DirectLastAddress { get; }

        /// <summary>
        /// One entry per page: the array the page's bytes are read from, or null when a read
        /// there must go through <see cref="IMemoryDevice.ReadByte"/>.
        /// </summary>
        byte[]?[] DirectReadPages { get; }

        /// <summary>
        /// One entry per page: the index in the page's array of the page's first byte.
        /// </summary>
        int[] DirectReadPageBase { get; }

        /// <summary>
        /// One entry per page: the array the page's bytes are written into, or null when a write
        /// there must go through <see cref="IMemoryDevice.WriteByte"/>.
        /// </summary>
        byte[]?[] DirectWritePages { get; }

        /// <summary>
        /// One entry per page: the index in the page's write array of the page's first byte.
        /// </summary>
        int[] DirectWritePageBase { get; }
    }
}
