//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Memory that sits on a card and answers on the bus at a fixed window, such as the display
// buffer of the IBM Monochrome Display and Printer Adapter (4 KB at B0000h) and of the IBM
// Color/Graphics Monitor Adapter (16 KB at B8000h). IBM Personal Computer XT Technical
// Reference, April 1983 (1502237), "Monochrome Adapter" and "Color/Graphics Monitor
// Adapter", Display Buffer.
//

using System;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Devices.Isa
{
    /// <summary>
    /// Read/write memory on a card, answering on the bus from a fixed address for its size.
    /// </summary>
    /// <remarks>
    /// The bytes stay over a machine reset, as the memory chips on a card do (nothing clears
    /// them but the software).
    /// </remarks>
    // A part of the memory map, not one chip: no maker, part number or year is stated.
    // It stands for the memory chips of any card, so no document belongs to it: the text rests on the code.
    [Chip(0,
        Name = "Card memory",
        Description = "Read and write memory on an expansion card, at a fixed address on the bus; it keeps its bytes over a reset of the machine.")]
    public sealed class IsaCardMemory : IMemoryDevice
    {
        // ── Fields ──

        private readonly byte[] _bytes;
        private readonly uint _start;
        private readonly uint _end;

        // ── Constructors ──

        /// <summary>
        /// Builds the memory.
        /// </summary>
        /// <param name="start">The first bus address it answers at.</param>
        /// <param name="size">Its size in bytes.</param>
        /// <param name="name">Its name on the bus.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="size"/> is not positive.</exception>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="name"/> is null.</exception>
        public IsaCardMemory(uint start, int size, string name)
        {
            if (size <= 0) throw new ArgumentOutOfRangeException(nameof(size));
            Name = name ?? throw new ArgumentNullException(nameof(name));
            _bytes = new byte[size];
            _start = start;
            _end = start + (uint)size - 1;
        }

        // ── Properties ──

        /// <inheritdoc/>
        public string Name { get; }

        /// <inheritdoc/>
        public string ChipType => "Card memory";

        /// <inheritdoc/>
        public bool IsEnabled { get; set; } = true;

        /// <inheritdoc/>
        public uint StartAddress => _start;

        /// <inheritdoc/>
        public uint EndAddress => _end;

        /// <inheritdoc/>
        public uint Size => (uint)_bytes.Length;

        /// <inheritdoc/>
        public ushort MemoryType { get; set; }

        /// <summary>Gets the first bus address.</summary>
        public uint Start => _start;

        /// <summary>Gets the last bus address.</summary>
        public uint End => _end;

        /// <summary>Gets the bytes, for a card's own reads (a display chip fetching characters).</summary>
        public byte[] Bytes => _bytes;

        // ── Public methods ──

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _start && address <= _end;

        /// <inheritdoc/>
        public byte ReadByte(uint address) => _bytes[address - _start];

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value) => _bytes[address - _start] = value;

        /// <summary>
        /// Reads a byte for the card itself (a display controller fetching characters): the
        /// offset from the window's start goes round inside the memory, as the controller's own
        /// address lines only reach that far (on the MDA and CGA the 6845 drives the buffer's
        /// address lines, so a start address near the end of the buffer goes round to its start).
        /// </summary>
        /// <param name="address">The bus address.</param>
        /// <returns>The byte.</returns>
        public byte Fetch(uint address) => _bytes[(address - _start) % (uint)_bytes.Length];

        /// <inheritdoc/>
        /// <remarks>Nothing: the memory keeps its bytes over a reset.</remarks>
        public void Reset()
        {
        }
    }
}
