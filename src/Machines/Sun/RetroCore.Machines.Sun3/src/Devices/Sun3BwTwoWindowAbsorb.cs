//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.Sun3.Devices
{
    /// <summary>
    /// Silent-accept stub covering the full 2 MiB P4 framebuffer board window
    /// at PA <c>0xFF000000..0xFF1FFFFF</c>. Reads return <c>0xFF</c>; writes are
    /// silently dropped. Installed AFTER the real <see cref="RetroCore.Chips.Sun.SunBwTwo"/>
    /// sub-devices (VRAM, P4 register, monitor sense) so the first-wins
    /// dispatch in <c>MemoryMapper</c> hands the real devices their offsets
    /// first and this stub catches the holes.
    /// </summary>
    /// <remarks>
    /// <para>Sun-3 P4 framebuffer boards (bwtwo + CG4 + CG6 + CG8) claim a
    /// 2 MiB window even though the actual VRAM is 128 KiB / 256 KiB / 1 MiB.
    /// The legacy emulator (<c>Emulated.HW/Sun/Display/RetroCore.Chips.Sun.SunBwTwo.cs</c>) constructs
    /// the chip with a 2 MiB region and absorbs out-of-VRAM accesses inside
    /// its <c>Read</c> / <c>Write</c> handlers, returning <c>0xFF</c> for any
    /// offset that doesn't hit the VRAM / CSR / monitor-sense sub-windows.
    /// </para>
    ///
    /// <para>The new <see cref="RetroCore.Chips.Sun.SunBwTwo"/> chip surface in
    /// <c>RetroCore.Chips.Sun</c> splits these sub-windows into
    /// separate <see cref="IMemoryDevice"/> instances (<c>RetroCore.Chips.Sun.SunBwTwo.Vram</c>,
    /// the chip itself for the P4 register, and <c>RetroCore.Chips.Sun.SunBwTwo.MonitorSense</c>).
    /// Each claims only its own offset. The OBMEM holes between them go
    /// through the bus's unmapped-access policy -- on Sun-3 that policy
    /// throws bus errors, which kills the PROM's <c>fb_load_font</c> /
    /// init-screen sequence that clears the full 256 KiB at VA
    /// <c>0x0FE20000</c> (mapped to PA <c>0xFF000000</c>).</para>
    ///
    /// <para>This stub closes the holes. Lives in <c>Machines.Sun3</c> rather
    /// than in <c>Chips.Sun</c> because the 2 MiB window is a Sun-3 board-level
    /// decode (the P4 backplane), not a chip-level property of bwtwo itself --
    /// a Sun-3x port that maps bwtwo elsewhere (e.g. <c>0x50300000</c>) would
    /// install its own absorb stub at the relevant base.</para>
    /// </remarks>
    // A part of the memory map, not one chip: no maker, part number or year is stated.
    // No document was found for what the unused part of the window gives: the text rests on the code.
    [Chip(0,
        Name = "Screen card window, unused part",
        Description = "The parts of the 2 MB address window of the P4 screen card where no register and no video memory lies: a read gives $FF and a write is lost.")]
    public sealed class Sun3BwTwoWindowAbsorb : ChipBase, IMemoryDevice
    {
        private readonly uint _baseAddress;
        private readonly uint _size;
        private readonly byte _readValue;
        private ushort _memoryType;

        /// <summary>
        /// Construct an absorb stub covering <paramref name="size"/> bytes
        /// starting at <paramref name="baseAddress"/>. Sun-3/60 P4 bwtwo uses
        /// base <c>0xFF000000</c>, size <c>0x200000</c>.
        /// </summary>
        public Sun3BwTwoWindowAbsorb(uint baseAddress, uint size)
            : this(baseAddress, size, 0xFF, "Sun-3 BWTWO 2MB Window Absorb")
        {
        }

        /// <summary>
        /// Construct an absorb stub for another P4 colour card's board window.
        /// The legacy colour cards were single contiguous regions whose
        /// <c>Read</c> fell through to a fixed value for any offset outside
        /// their real sub-windows: the CG4
        /// returns <c>0x00</c> over <c>0xFF200000..0xFF8FFFFF</c>, the CG6
        /// returns <c>0xFF</c>
        /// over <c>0xFF000000..0xFF8FFFFF</c>. Writes into the holes are dropped
        /// by both.
        /// </summary>
        /// <param name="baseAddress">First physical address of the board window.</param>
        /// <param name="size">Window size in bytes.</param>
        /// <param name="readValue">Byte every read of a hole returns.</param>
        /// <param name="name">Device name shown by the bus and the debugger.</param>
        public Sun3BwTwoWindowAbsorb(uint baseAddress, uint size, byte readValue, string name)
        {
            _baseAddress = baseAddress;
            _size = size;
            _readValue = readValue;
            Name = name;
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            // No state.
        }

        /// <inheritdoc/>
        public uint StartAddress => _baseAddress;

        /// <inheritdoc/>
        public uint EndAddress => _baseAddress + _size - 1;

        /// <inheritdoc/>
        public uint Size => _size;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address)
            => address >= _baseAddress && address < _baseAddress + _size;

        /// <inheritdoc/>
        public byte ReadByte(uint address) => _readValue;

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            // Silently drop.
        }
    }
}
