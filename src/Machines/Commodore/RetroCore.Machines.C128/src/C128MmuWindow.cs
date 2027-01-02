//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.C128
{
    /// <summary>
    /// The five bytes <c>$FF00-$FF04</c>: the MMU's registers in native mode, plain RAM in C64
    /// mode.
    /// </summary>
    /// <remarks>
    /// Commodore 128 Programmer's Reference Guide, p. 460: "The MMU memory is always present
    /// between $FF00 and $FF04", and "The MMU is not present at all in the C64 memory map". A C64
    /// program that fills its RAM writes these bytes, and must not change the memory map with
    /// them. A read in C64 mode with the KERNAL in the map does not come here: the KERNAL ROM
    /// lies over the window.
    /// </remarks>
    // A part of the memory map, not one chip: no maker, part number or year is stated.
    // "The MMU memory is always present between $FF00 and $FF04" and "The MMU is not present at all in the C64 memory map":
    // Commodore 128 Programmer's Reference Guide, page 460.
    [Chip(0,
        Name = "MMU registers $FF00-$FF04",
        Description = "Five bytes that are the registers of the MMU in C128 mode and plain RAM in C64 mode.")]
    internal sealed class C128MmuWindow : IMemoryDevice
    {
        private const uint FirstAddress = 0xFF00;
        private const uint LastAddress = 0xFF04;

        private readonly IMemoryDevice _mmu;
        private readonly C128IoBlock _ioBlock;

        /// <summary>Creates the window.</summary>
        /// <param name="mmu">The MMU, which answers while it is present.</param>
        /// <param name="ioBlock">The I/O block, which knows whether the MMU is present and reaches the RAM.</param>
        public C128MmuWindow(IMemoryDevice mmu, C128IoBlock ioBlock)
        {
            _mmu = mmu ?? throw new ArgumentNullException(nameof(mmu));
            _ioBlock = ioBlock ?? throw new ArgumentNullException(nameof(ioBlock));
        }

        /// <inheritdoc/>
        public string Name => "C128-MMU-Window";

        /// <inheritdoc/>
        public string ChipType => "C128MmuWindow";

        /// <inheritdoc/>
        public bool IsEnabled { get; set; } = true;

        /// <inheritdoc/>
        public uint StartAddress => FirstAddress;

        /// <inheritdoc/>
        public uint EndAddress => LastAddress;

        /// <inheritdoc/>
        public uint Size => LastAddress - FirstAddress + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get; set; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= FirstAddress && address <= LastAddress;

        /// <inheritdoc/>
        public byte ReadByte(uint address)
            => _ioBlock.MmuPresent ? _mmu.ReadByte(address) : _ioBlock.ReadRamUnder(address);

        /// <summary>
        /// Reads a byte for a debugger: the MMU is asked for its peek, and RAM does not change when it is read.
        /// </summary>
        /// <param name="address">
        /// The bus address.
        /// </param>
        /// <returns>
        /// The byte <see cref="ReadByte"/> would return.
        /// </returns>
        public byte PeekByte(uint address)
            => _ioBlock.MmuPresent ? _mmu.PeekByte(address) : _ioBlock.ReadRamUnder(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            if (_ioBlock.MmuPresent)
            {
                _mmu.WriteByte(address, value);
                return;
            }
            _ioBlock.WriteRamUnder(address, value);
        }

        /// <inheritdoc/>
        public void Reset()
        {
            // The window holds nothing of its own; the machine resets the MMU.
        }
    }
}
