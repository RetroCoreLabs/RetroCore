//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;

namespace RetroCore.Devices.IEC.Lle
{
    /// <summary>
    /// Puts a <see cref="WD17XXFDC"/> into the memory map of a drive board: the chip's four
    /// registers, repeated every four bytes over an address range the drive model names.
    /// </summary>
    /// <remarks>
    /// <see cref="WD17XXFDC"/> is addressed by I/O port; a drive's 6502 reaches its chips
    /// through memory, and the bus builder installs a chip in memory only when it is an
    /// <see cref="IMemoryDevice"/>. The range is passed in, so one class serves every drive
    /// model (the 1571: WD1770 at $2000-$2FFF; the 1581: WD1772). The chip itself still does all the work and
    /// is put on the drive's scheduler by the drive model, not here.
    /// </remarks>
    internal sealed class LleFdcMemoryWindow : ChipBase, IMemoryDevice
    {
        // ── Fields ──

        private readonly WD17XXFDC _fdc;
        private readonly uint _windowBase;
        private readonly uint _windowEnd;

        // ── Constants ──

        // The chip has two register select pins (A0, A1).
        private const uint RegisterMask = 0x0003;

        // ── Constructors ──

        /// <summary>Wraps a floppy controller as a memory window.</summary>
        /// <param name="fdc">The controller, built with its port base at <paramref name="windowBase"/>.</param>
        /// <param name="windowBase">First address of the window.</param>
        /// <param name="windowEnd">Last address of the window.</param>
        /// <param name="name">Name for diagnostics.</param>
        public LleFdcMemoryWindow(WD17XXFDC fdc, uint windowBase, uint windowEnd, string name)
        {
            _fdc = fdc;
            _windowBase = windowBase;
            _windowEnd = windowEnd;
            Name = name;
        }

        // ── Properties ──

        /// <inheritdoc/>
        public uint StartAddress => _windowBase;

        /// <inheritdoc/>
        public uint EndAddress => _windowEnd;

        /// <inheritdoc/>
        public uint Size => _windowEnd - _windowBase + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get; set; }

        // ── Public methods ──

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _windowBase && address <= _windowEnd;

        /// <summary>Reset goes to the wrapped controller.</summary>
        public override void Reset() => _fdc.Reset();

        /// <inheritdoc/>
        public byte ReadByte(uint address) => _fdc.ReadPort(_windowBase | (address & RegisterMask));

        /// <inheritdoc/>
        public override byte PeekByte(uint address) => _fdc.PeekPort(_windowBase | (address & RegisterMask));

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value) => _fdc.WritePort(_windowBase | (address & RegisterMask), value);
    }
}
