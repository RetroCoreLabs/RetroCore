//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.SystemBus.Memory;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.ZXSpectrum.Memory
{
    /// <summary>
    /// A fixed-size memory window whose backing store is one of several
    /// interchangeable RAM banks, selected at runtime. Used for the ZX Spectrum
    /// 128K's pageable $C000-$FFFF region (one of 8 banks selected by $7FFD), but
    /// is otherwise a generic banked-window primitive.
    /// </summary>
    /// <remarks>
    /// The bank arrays are owned externally and shared: on the 128K, bank 5 is the
    /// ULA's screen RAM and bank 2 is also mapped at $8000, so a write through this
    /// window when that bank is selected is visible at the other address too —
    /// exactly as the real hardware behaves.
    /// </remarks>
    // A part of the memory map, not one chip: no maker, part number or year is stated.
    // 128 KB of RAM "organised as eight 16K byte pages", and bits B2 to B0 of the bank register IC31 at 7FFD, which pick "the
    // page occupying the top 16K": ZX Spectrum 128 Service Manual, section 1, "Memory Organisation". "Port address 7FFDh
    // (32765) drives the extra memory": ZX Spectrum +3 manual, chapter 8, part 23.
    [Chip(0,
        Name = "Paged RAM window",
        Description = "A memory window that shows one of several RAM banks; on the ZX Spectrum 128 it is $C000-$FFFF with one of eight banks, picked by port $7FFD.")]
    public sealed class PagedRamWindow : MemoryBase
    {
        private readonly byte[][] _banks;
        private int _activeBank;

        /// <summary>Construct a 16 KB window over <paramref name="banks"/>, initially showing bank <paramref name="initialBank"/>.</summary>
        /// <param name="startAddress">Bus base address of the window.</param>
        /// <param name="banks">The interchangeable bank arrays (each the window's size).</param>
        /// <param name="initialBank">Index of the bank shown at construction.</param>
        /// <param name="name">Diagnostic name.</param>
        public PagedRamWindow(uint startAddress, byte[][] banks, int initialBank, string name)
            : base(startAddress, (uint)banks[0].Length, name)
        {
            _banks = banks;
            _activeBank = initialBank;
        }

        /// <summary>The bank index currently mapped into the window.</summary>
        public int ActiveBank => _activeBank;

        /// <summary>Select which bank is visible in the window.</summary>
        public void SelectBank(int bank)
        {
            if (bank >= 0 && bank < _banks.Length) _activeBank = bank;
        }

        /// <inheritdoc/>
        public override byte Read(uint address)
        {
            uint offset = address - _startAddress;
            byte[] bank = _banks[_activeBank];
            return offset < bank.Length ? bank[offset] : (byte)0xFF;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => Read(address);

        /// <inheritdoc/>
        public override void Write(uint address, byte value)
        {
            uint offset = address - _startAddress;
            byte[] bank = _banks[_activeBank];
            if (offset < bank.Length) bank[offset] = value;
        }

        /// <inheritdoc/>
        public override void Reset() { /* RAM contents preserved across reset; bank selection reset by the machine */ }
    }
}
