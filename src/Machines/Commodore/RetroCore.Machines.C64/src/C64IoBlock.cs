//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Machines.Base.Expansion;

namespace RetroCore.Machines.C64
{
    /// <summary>What the <c>$D000-$DFFF</c> window currently shows.</summary>
    public enum C64IoMode
    {
        /// <summary>The I/O chips — VIC-II, SID, colour RAM, CIA1, CIA2, expansion I/O.</summary>
        Io,

        /// <summary>The character generator ROM.</summary>
        CharGen,

        /// <summary>Plain RAM.</summary>
        Ram
    }

    /// <summary>
    /// The C64's <c>$D000-$DFFF</c> banking window. Depending on the current
    /// <see cref="Mode"/> (driven by the PLA from the 6510 port) the same addresses
    /// resolve to the I/O chips, the character ROM, or the RAM underneath.
    /// </summary>
    /// <remarks>
    /// On the SystemBus a fast-RAM range would always shadow a memory-mapped
    /// device, so this single device resolves the three-way overlap itself rather
    /// than relying on overlay precedence. It owns the 4 KB of RAM that lives under
    /// the window and the 1 KB of colour RAM, and routes I/O accesses to the chips
    /// by sub-region:
    ///  - <c>$D000-$D3FF</c> VIC-II (mirrors every 64 bytes),
    ///  - <c>$D400-$D7FF</c> SID (mirrors every 32 bytes),
    ///  - <c>$D800-$DBFF</c> colour RAM (4-bit; high nibble reads open),
    ///  - <c>$DC00-$DCFF</c> CIA1, <c>$DD00-$DDFF</c> CIA2 (mirror every 16 bytes),
    ///  - <c>$DE00-$DFFF</c> expansion I/O (open bus when no cartridge).
    ///
    /// A write in I/O mode reaches the chip only, never the RAM underneath: the PLA does not
    /// select the DRAM while it selects another device ("The C64 PLA Dissected", T. Giesel,
    /// "Additional Product Terms for #CASRAM"). A write in character ROM mode does reach the RAM,
    /// because the PLA selects that ROM for reads only.
    /// </remarks>
    // A part of the memory map, not one chip: no maker, part number or year is stated.
    // CHAREN, which shows the I/O devices or the character ROM at $D000-$DFFF, and the list of what lies where in the I/O
    // area: Commodore 64 Programmer's Reference Guide, pages 261 and 262. That book does not name the PLA: its part stands in
    // the remarks above with its source.
    [Chip(0,
        Name = "I/O area $D000-$DFFF",
        Description = "The addresses $D000-$DFFF of the C64, which show the I/O chips with the colour RAM, the character ROM or the RAM under them, as the PLA sets it from the port of the 6510.")]
    public sealed class C64IoBlock : IMemoryDevice, IChipHost
    {
        private const uint Base = 0xD000;

        private readonly IMemoryDevice _vic;
        private readonly IMemoryDevice _sid;
        private readonly IMemoryDevice _cia1;
        private readonly IMemoryDevice _cia2;

        private readonly byte[] _underRam = new byte[0x1000]; // RAM beneath $D000-$DFFF
        private readonly byte[] _colorRam = new byte[0x0400]; // $D800-$DBFF (low nibble)
        private readonly byte[] _charGen;                     // 4 KB character ROM

        private ushort _memoryType;

        /// <summary>
        /// The expansion port's I/O area <c>$DE00-$DFFF</c> and the device plugged in. The same
        /// class serves the C128 (shared code in <see cref="CommodoreExpansionIo"/>).
        /// </summary>
        public CommodoreExpansionIo Expansion { get; } = new CommodoreExpansionIo();

        /// <inheritdoc/>
        /// <remarks>
        /// The device in the expansion port, if there is one.
        /// </remarks>
        public IReadOnlyList<object> ChipsOnBoard
            => Expansion.Device != null ? new object[] { Expansion.Device } : Array.Empty<object>();

        /// <summary>Cartridge handler for writes to $DE00-$DFFF, or <c>null</c> when no cartridge is fitted.</summary>
        public CommodoreExpansionWrite? OnExpansionWrite
        {
            get => Expansion.OnExpansionWrite;
            set => Expansion.OnExpansionWrite = value;
        }

        /// <summary>Cartridge handler for reads from $DE00-$DFFF, or <c>null</c> (open bus) when none.</summary>
        public CommodoreExpansionRead? OnExpansionRead
        {
            get => Expansion.OnExpansionRead;
            set => Expansion.OnExpansionRead = value;
        }

        /// <summary>
        /// Gives the byte that is on the data bus when nothing answers a read: the one the VIC-II
        /// read in the first half of the cycle.
        /// </summary>
        /// <returns>The byte.</returns>
        public delegate byte OpenBusRead();

        /// <summary>Source of the open bus byte, or <c>null</c> to read $FF.</summary>
        public OpenBusRead? OpenBus { get; set; }

        /// <summary>Construct the I/O block with its chips and the character ROM.</summary>
        /// <param name="vic">VIC-II chip (mapped at $D000).</param>
        /// <param name="sid">SID chip (mapped at $D400).</param>
        /// <param name="cia1">CIA1 (mapped at $DC00).</param>
        /// <param name="cia2">CIA2 (mapped at $DD00).</param>
        /// <param name="charGen">4 KB character generator ROM.</param>
        public C64IoBlock(IMemoryDevice vic, IMemoryDevice sid, IMemoryDevice cia1, IMemoryDevice cia2, byte[] charGen)
        {
            _vic = vic;
            _sid = sid;
            _cia1 = cia1;
            _cia2 = cia2;
            _charGen = charGen;
        }

        /// <summary>The current window mode (set by the machine's banking logic).</summary>
        public C64IoMode Mode { get; set; } = C64IoMode.Io;

        /// <summary>The colour RAM (low nibble per cell), for the VIC to read directly.</summary>
        public byte[] ColorRam => _colorRam;

        /// <summary>The RAM beneath the I/O window, for the VIC video fetch.</summary>
        public byte[] UnderRam => _underRam;

        /// <inheritdoc/>
        public string Name => "C64-IO";

        /// <inheritdoc/>
        public string ChipType => "C64IoBlock";

        /// <inheritdoc/>
        public bool IsEnabled { get; set; } = true;

        /// <inheritdoc/>
        public void Reset()
        {
            for (int i = 0; i < _underRam.Length; i++)
            {
                _underRam[i] = 0;
            }
            for (int i = 0; i < _colorRam.Length; i++)
            {
                _colorRam[i] = 0;
            }
            Mode = C64IoMode.Io;
        }

        /// <inheritdoc/>
        public uint StartAddress => Base;

        /// <inheritdoc/>
        public uint EndAddress => 0xDFFF;

        /// <inheritdoc/>
        public uint Size => 0x1000;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= Base && address <= 0xDFFF;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            int off = (int)(address - Base) & 0x0FFF;
            switch (Mode)
            {
                case C64IoMode.Ram:
                    return _underRam[off];
                case C64IoMode.CharGen:
                    return _charGen[off];
                default:
                    return ReadIo(address, off);
            }
        }

        /// <summary>
        /// What a read would give, without what a read does: looking at $DC0D here must not clear the
        /// interrupt flags of the CIA. The debugger uses it, and so does the CPU core when the VIC-II
        /// needs to know what is on the data bus.
        /// </summary>
        /// <param name="address">Address to look at.</param>
        /// <returns>The byte.</returns>
        public byte PeekByte(uint address)
        {
            int off = (int)(address - Base) & 0x0FFF;
            if (Mode != C64IoMode.Io || (off >= 0x0800 && off < 0x0C00))
            {
                // Memory and colour RAM do not change when read.
                return ReadByte(address);
            }
            if (off >= 0x0E00)
            {
                return Expansion.OnExpansionRead != null ? Expansion.Peek(address) : ReadOpenBus();
            }
            IMemoryDevice chip = off < 0x0400 ? _vic : off < 0x0800 ? _sid : off < 0x0D00 ? _cia1 : _cia2;
            return chip.PeekByte(address);
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            int off = (int)(address - Base) & 0x0FFF;
            switch (Mode)
            {
                case C64IoMode.Ram:
                case C64IoMode.CharGen:
                    // Character ROM is not writable; the write lands in the RAM beneath.
                    _underRam[off] = value;
                    break;
                default:
                    WriteIo(address, off, value);
                    break;
            }
        }

        private byte ReadIo(uint address, int off)
        {
            if (off < 0x0400)
            {
                return _vic.ReadByte(address);
            }
            if (off < 0x0800)
            {
                return _sid.ReadByte(address);
            }
            if (off < 0x0C00)
            {
                // The colour RAM is 4 bits wide. Nothing drives the other four.
                return (byte)((_colorRam[off & 0x03FF] & 0x0F) | (ReadOpenBus() & 0xF0));
            }
            if (off < 0x0D00)
            {
                return _cia1.ReadByte(address);
            }
            if (off < 0x0E00)
            {
                return _cia2.ReadByte(address);
            }
            // $DE00-$DFFF expansion I/O — a fitted cartridge answers, else open bus.
            // With no hook set nothing drives the bus: the byte the VIC-II read stays on it.
            return Expansion.OnExpansionRead != null ? Expansion.Read(address) : ReadOpenBus();
        }

        /// <summary>Gives the byte left on the data bus where nothing answers a read.</summary>
        /// <returns>The byte.</returns>
        internal byte ReadOpenBus()
        {
            return OpenBus != null ? OpenBus() : (byte)0xFF;
        }

        private void WriteIo(uint address, int off, byte value)
        {
            if (off < 0x0400)
            {
                _vic.WriteByte(address, value);
            }
            else if (off < 0x0800)
            {
                _sid.WriteByte(address, value);
            }
            else if (off < 0x0C00)
            {
                _colorRam[off & 0x03FF] = (byte)(value & 0x0F);
            }
            else if (off < 0x0D00)
            {
                _cia1.WriteByte(address, value);
            }
            else if (off < 0x0E00)
            {
                _cia2.WriteByte(address, value);
            }
            else
            {
                // $DE00-$DFFF expansion I/O — a fitted cartridge (e.g. its bank register) handles it.
                Expansion.Write(address, value);
            }
        }
    }
}
