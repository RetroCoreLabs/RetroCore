//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Machines.Base.Cassette;

namespace RetroCore.Machines.AppleI
{
    /// <summary>
    /// The Apple-1 Cassette Interface, a card with a 256-byte program in PROM, one output to a tape
    /// recorder and one input from it.
    /// </summary>
    /// <remarks>
    /// <para>From the schematic in Apple Computer, Apple-1 Cassette Interface (page 5 of the manual's scan):</para>
    /// <list type="bullet">
    /// <item><description>The PROMs answer at <c>$C000-$C0FF</c> and at <c>$C100-$C1FF</c> alike.</description></item>
    /// <item><description>Each access to <c>$C000-$C0FF</c>, read or write, turns the output over.</description></item>
    /// <item><description>There is no input port: at <c>$C080-$C0FF</c> a high input holds address line A0 of
    /// the PROMs low. A read of <c>$C081</c> gives the byte at 81 or the one at 80, and so tells the
    /// input.</description></item>
    /// </list>
    /// <para>
    /// The program is started with <c>C100R</c> (page 4); its bytes are not in the manual and not in this
    /// package. Without them every read gives FF, and only the output works.
    /// </para>
    /// </remarks>
    [Chip(1_022_727,
        Name = "Apple-1 Cassette Interface",
        Description = "Tape input and output with a 256-byte program in PROM at $C100",
        Manufacturer = "Apple Computer",
        Year = 1976)]
    [ChipRegisterMap(typeof(AppleICassetteRegister))]
    public sealed class AppleICassetteInterface : ChipBase, IMemoryDevice
    {
        /// <summary>Size of the program in the two PROMs, 256 words of 4 bits each.</summary>
        public const int ProgramBytes = 0x100;

        private const uint Start = 0xC000;
        private const uint End = 0xC1FF;
        private const uint ProgramPage = 0x100;
        private const uint InputHalf = 0x80;

        private readonly AppleCassette _tape;
        private byte[]? _program;

        /// <summary>
        /// Creates the card.
        /// </summary>
        /// <param name="tape">The recorder on its two jacks.</param>
        public AppleICassetteInterface(AppleCassette tape)
        {
            _tape = tape ?? throw new ArgumentNullException(nameof(tape));
            Name = "Apple-1 Cassette Interface";
        }

        /// <summary>
        /// Gets whether the program is in the PROMs.
        /// </summary>
        public bool HasProgram => _program != null;

        /// <summary>
        /// Puts the program into the PROMs.
        /// </summary>
        /// <param name="program">The <see cref="ProgramBytes"/> bytes.</param>
        /// <exception cref="ArgumentException">Thrown when the length is another.</exception>
        public void LoadProgram(byte[] program)
        {
            ArgumentNullException.ThrowIfNull(program);
            if (program.Length != ProgramBytes) throw new ArgumentException("The cassette interface's program is 256 bytes.", nameof(program));
            _program = program;
        }

        /// <inheritdoc/>
        public uint StartAddress => Start;

        /// <inheritdoc/>
        public uint EndAddress => End;

        /// <inheritdoc/>
        public uint Size => End - Start + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get; set; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= Start && address <= End;

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            bool inputHigh = false;
            if ((address & ProgramPage) == 0)
            {
                _tape.ToggleOutput();
                inputHigh = (address & InputHalf) != 0 && _tape.ReadInput() != 0;
            }
            return ProgramByte(inputHigh ? address & ~1u : address);
        }

        /// <summary>
        /// Reads for a debugger: the output does not turn over and the input is not looked at.
        /// </summary>
        /// <param name="address">The address.</param>
        /// <returns>The byte in the PROMs.</returns>
        public override byte PeekByte(uint address) => ProgramByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            if ((address & ProgramPage) == 0) _tape.ToggleOutput();
        }

        /// <summary>
        /// Does nothing: the card has no reset line (same schematic).
        /// </summary>
        public override void Reset()
        {
        }

        private byte ProgramByte(uint address) => _program == null ? (byte)0xFF : _program[address & 0xFF];
    }
}
