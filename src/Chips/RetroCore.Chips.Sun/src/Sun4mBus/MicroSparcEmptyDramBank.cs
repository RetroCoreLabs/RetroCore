//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Sun.Sun4mBus
{
    /// <summary>
    /// One 32 MB DRAM bank of the microSPARC memory controller with no SIMMs fitted.
    /// </summary>
    /// <remarks>
    /// <para><b>Source</b></para>
    /// TI TMS390S10 microSPARC Reference Guide, section 7.0.2.2: "an access from a fully unused
    /// (empty) bank will complete, but its result will be unknown and may cause a parity error."
    /// <para><b>What is modelled</b></para>
    /// Behaviour:
    ///  - a write completes and stores nothing; its bytes stay on the data lines
    ///    (<see cref="MicroSparcMemoryDataBus"/>).
    ///  - a read returns what the lines still hold when that is known, and throws when it is not.
    /// The CPU, the table walk and DMA reach DRAM through <see cref="MicroSparcMemorySystem"/>; this
    /// device is what the flat bus and physical space 0 show, for the debugger.
    /// <para><b>Who reads an empty bank</b></para>
    /// The boot PROM sizes memory by writing a pattern to every bank and reading the first word
    /// back, and an LX or Classic has three banks of the four the processor decodes, so the fourth
    /// is always read.
    /// </remarks>
    // A part of the memory map, not one chip: no maker, part number or year is stated.
    // Four banks of up to 32 MB, and an empty one ("will complete, but it's result will be unknown and may cause a parity
    // error"): SPARCclassic Engine OEM Technical Manual, Part Two, microSPARC Reference (801-3137-10, April 1993), sections
    // 7.0.2.1 and 7.0.2.2. That a read gives what the data lines last carried is the rule of this program, not the manual's.
    [Chip(0,
        Name = "Empty DRAM bank (microSPARC)",
        Description = "One 32 MB bank of main memory with no SIMMs fitted: a write stores nothing; the manual calls what a read gives unknown, and here it is what the data lines last carried.")]
    public sealed class MicroSparcEmptyDramBank : ChipBase, IMemoryDevice
    {
        private readonly uint _baseAddress;
        private readonly uint _size;
        private readonly MicroSparcMemoryDataBus _dataBus;

        /// <summary>
        /// Creates an empty bank window.
        /// </summary>
        /// <param name="name">
        /// The name shown on the bus map.
        /// </param>
        /// <param name="baseAddress">
        /// The first physical address of the bank.
        /// </param>
        /// <param name="size">
        /// The bank window in bytes; 32 MB on the microSPARC (Table 13: PA bits 26:25 pick the bank).
        /// </param>
        /// <param name="dataBus">
        /// The memory data bus shared by every empty bank.
        /// </param>
        public MicroSparcEmptyDramBank(string name, uint baseAddress, uint size, MicroSparcMemoryDataBus dataBus)
        {
            _dataBus = dataBus;
            Name = name;
            _baseAddress = baseAddress;
            _size = size;
        }

        /// <inheritdoc/>
        public uint StartAddress => _baseAddress;

        /// <inheritdoc/>
        public uint EndAddress => _baseAddress + _size - 1;

        /// <inheritdoc/>
        public uint Size => _size;

        /// <summary>
        /// Memory-type tag.
        /// </summary>
        public ushort MemoryType { get; set; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address - _baseAddress < _size;

        /// <summary>
        /// No state: an empty bank holds nothing.
        /// </summary>
        public override void Reset() { }

        /// <summary>
        /// Returns the byte the data lines still hold; no DRAM drives them.
        /// </summary>
        /// <param name="address">
        /// The physical address read.
        /// </param>
        /// <returns>
        /// The byte last written on this lane of the memory data bus.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// The lines may have been driven by traffic this model does not see; see
        /// <see cref="MicroSparcMemoryDataBus.ReadHeld"/>.
        /// </exception>
        public byte ReadByte(uint address) => _dataBus.ReadHeld(address, Name);

        /// <inheritdoc/>
        /// <remarks>
        /// A real read stops the program when the byte last carried by the data lines is not known. A debug window shows 0xFF then.
        /// </remarks>
        public override byte PeekByte(uint address) => _dataBus.TryReadHeld(address, out byte held) ? held : (byte)0xFF;

        /// <summary>
        /// Completes the write and stores nothing, as section 7.0.2.2 says; the byte stays on the data lines.
        /// </summary>
        /// <param name="address">
        /// The physical address written.
        /// </param>
        /// <param name="value">
        /// The byte written; no memory keeps it.
        /// </param>
        public void WriteByte(uint address, byte value)
        {
            // A byte write is a read-modify-write of its word (Table 7.1, d.rmw.b).
            _dataBus.Drive(address, value);
            _dataBus.ForgetOtherWord(address);
        }
    }
}
