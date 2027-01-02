//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.TDV2200
{
    /// <summary>
    /// The graphics board's 64 KB address space: firmware ROM, the picture memory window and the
    /// work RAM.
    /// </summary>
    /// <remarks>
    /// <para><b>Map, read in the firmware</b></para>
    /// Ranges:
    ///  - <c>0000</c>..<c>1FFF</c> — U61 067141 (sum 92AF, the number on its label).
    ///  - <c>2000</c>..<c>3FFF</c> — U53 (sum 229C); U61's restart vectors jump into it (0010 to 22E7).
    ///  - <c>C000</c>..<c>DFFF</c> — picture memory window, one of four 8 KB banks chosen by port 00
    ///    bits 0-1 (routine 0E7A). The plot routine at 09DC puts dot line Y in bank Y AND 3, at
    ///    C000 + 96 times (Y shifted right 2) + X / 8, leftmost dot in bit 7.
    ///  - <c>E000</c>..<c>FFFF</c> — work RAM; the reset code clears it itself (0E98) and puts the
    ///    stack at the top (LD SP,0).
    /// The firmware never addresses 4000-BFFF. Nothing is fitted there in this model; every access
    /// is counted in <see cref="UnmappedAccesses"/> so a test can prove it stays zero.
    /// </remarks>
    // A part of the memory map, not one chip: no maker, part number or year is stated.
    // No document of the graphics board was found: the map was read in its firmware, as the remarks tell.
    [Chip(0,
        Name = "TD720 graphics board memory",
        Description = "The 64 KB address space of the processor on the TD720 graphics board: the two program ROMs, the window to the picture memory at C000-DFFF and the work RAM.")]
    public sealed class Td720Memory : ChipBase, IMemoryDevice
    {
        /// <summary>
        /// Size of one picture memory bank.
        /// </summary>
        public const int BankSize = 0x2000;

        /// <summary>
        /// Number of picture memory banks.
        /// </summary>
        public const int BankCount = 4;

        private readonly byte[] _rom;
        private readonly byte[] _picture = new byte[BankSize * BankCount];
        private readonly byte[] _ram = new byte[0x2000];
        private int _bank;
        private long _unmappedAccesses;

        /// <summary>
        /// Creates the address space from the two firmware chips.
        /// </summary>
        /// <param name="u61">
        /// U61, 8 KB, at 0000.
        /// </param>
        /// <param name="u53">
        /// U53, 8 KB, at 2000.
        /// </param>
        public Td720Memory(byte[] u61, byte[] u53)
        {
            ArgumentNullException.ThrowIfNull(u61);
            ArgumentNullException.ThrowIfNull(u53);
            if (u61.Length != 0x2000 || u53.Length != 0x2000)
            {
                throw new ArgumentException("U61 and U53 are 8 KB each.");
            }
            Name = "TD720 memory";
            _rom = new byte[0x4000];
            Array.Copy(u61, 0, _rom, 0, 0x2000);
            Array.Copy(u53, 0, _rom, 0x2000, 0x2000);
        }

        /// <summary>
        /// First address.
        /// </summary>
        public uint StartAddress => 0x0000;

        /// <summary>
        /// Last address.
        /// </summary>
        public uint EndAddress => 0xFFFF;

        /// <summary>
        /// The whole 64 KB.
        /// </summary>
        public uint Size => 0x10000;

        /// <summary>
        /// Memory type tag the bus keeps for the device.
        /// </summary>
        public ushort MemoryType { get; set; }

        /// <summary>
        /// The picture bank the window at C000 shows, 0 to 3.
        /// </summary>
        public int Bank
        {
            get => _bank;
            set => _bank = value & 3;
        }

        /// <summary>
        /// Reads and writes the firmware made outside ROM, picture window and RAM.
        /// </summary>
        public long UnmappedAccesses => _unmappedAccesses;

        /// <summary>
        /// All four picture banks, bank 0 first, for the display and for tests.
        /// </summary>
        public ReadOnlySpan<byte> Picture => _picture;

        /// <summary>
        /// The work RAM at E000, for tests.
        /// </summary>
        public ReadOnlySpan<byte> WorkRam => _ram;

        /// <summary>
        /// Every address is decoded here.
        /// </summary>
        /// <param name="address">
        /// The address.
        /// </param>
        /// <returns>
        /// True for 0000-FFFF.
        /// </returns>
        public bool IsMappedAddress(uint address) => address <= 0xFFFF;

        /// <summary>
        /// A processor read.
        /// </summary>
        /// <param name="address">
        /// The address.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        public byte ReadByte(uint address) => Read(address, true);

        /// <summary>
        /// A debugger read: same byte, nothing counted.
        /// </summary>
        /// <param name="address">
        /// The address.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        public override byte PeekByte(uint address) => Read(address, false);

        /// <summary>
        /// A processor write. ROM ignores it.
        /// </summary>
        /// <param name="address">
        /// The address.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void WriteByte(uint address, byte value)
        {
            address &= 0xFFFF;
            if (address >= 0xE000)
            {
                _ram[address - 0xE000] = value;
            }
            else if (address >= 0xC000)
            {
                _picture[(_bank * BankSize) + (int)(address - 0xC000)] = value;
            }
            else if (address >= 0x4000)
            {
                _unmappedAccesses++;
            }
        }

        /// <summary>
        /// One dot of the picture as the plot routine at 09DC addresses it.
        /// </summary>
        /// <param name="bank">
        /// The bank, dot line AND 3.
        /// </param>
        /// <param name="offset">
        /// Byte offset in the bank.
        /// </param>
        /// <param name="mask">
        /// The bit, 80h for the leftmost dot of the byte.
        /// </param>
        /// <returns>
        /// True when the dot is set.
        /// </returns>
        public bool IsDotSet(int bank, int offset, byte mask) => (_picture[(bank * BankSize) + offset] & mask) != 0;

        /// <summary>
        /// Power-on: picture and RAM keep what they had (the firmware clears the RAM itself), the
        /// window shows bank 0 because port 00 is written 0 at reset (0E8F).
        /// </summary>
        public override void Reset()
        {
            _bank = 0;
            _unmappedAccesses = 0;
        }

        private byte Read(uint address, bool count)
        {
            address &= 0xFFFF;
            if (address < 0x4000)
            {
                return _rom[address];
            }
            if (address >= 0xE000)
            {
                return _ram[address - 0xE000];
            }
            if (address >= 0xC000)
            {
                return _picture[(_bank * BankSize) + (int)(address - 0xC000)];
            }
            if (count)
            {
                _unmappedAccesses++;
            }
            return 0xFF;
        }
    }
}
