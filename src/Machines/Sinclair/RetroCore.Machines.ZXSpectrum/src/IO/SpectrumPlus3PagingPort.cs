//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.ZXSpectrum.IO
{
    /// <summary>
    /// The second paging port of the ZX Spectrum +2A and +3, <c>$1FFD</c>: memory map, disk motor and the strobe of
    /// the printer port.
    /// </summary>
    /// <remarks>
    /// <para><b>The bits</b></para>
    ///  - 0: 0 for the usual memory map with a ROM at <c>$0000</c>, 1 for a map of RAM only.
    ///  - 1 and 2: with bit 0 set, which of the four maps of RAM only. With bit 0 clear, bit 1 does nothing and
    ///    bit 2 is the high bit of the ROM number; its low bit is bit 4 of port <c>$7FFD</c>.
    ///  - 3: disk motor, 1 for on.
    ///  - 4: strobe of the printer port, active low.
    /// Source: "ZX Spectrum +3" manual (Amstrad), chapter 8, part 24 ("The memory") and part 23 ("IN and OUT").
    /// <para><b>The address</b></para>
    /// "The hardware will respond to all port addresses with bit 1 reset, bit 12 set and bits 13, 14 and 15 reset",
    /// and the port "is also write-only" (comp.sys.sinclair FAQ, "128K ZX Spectrum Reference", section
    /// "ZX Spectrum +2A / +3").
    /// <para><b>What the port does itself</b></para>
    /// Nothing: it keeps the value and hands it to the machine through a named delegate. The lock of port
    /// <c>$7FFD</c> is the machine's to apply.
    /// </remarks>
    // Part of the gate array IC1 (Amstrad 40077) in the circuit diagram of the "Spectrum +3 Service Manual"; the year
    // of the chip is not stated there.
    [Chip(0,
        Name = "Spectrum +3 paging",
        Description = "Memory paging port $1FFD of the ZX Spectrum +2A and +3: ROM and RAM maps, disk motor, printer strobe",
        Manufacturer = "Amstrad",
        PartNumber = "40077")]
    [ChipIndirectRegisterMap(typeof(SpectrumPlus3PagingRegister))]
    public sealed class SpectrumPlus3PagingPort : ChipBase, IIODevice, IIndirectRegisterFile
    {
        private byte _last;

        /// <summary>
        /// Makes the port.
        /// </summary>
        /// <param name="name">
        /// Name of the device on the bus.
        /// </param>
        public SpectrumPlus3PagingPort(string name = "ZXPlus3-Paging")
        {
            Name = name;
        }

        /// <summary>
        /// Called on each write to the port.
        /// </summary>
        /// <param name="value">
        /// The byte written.
        /// </param>
        public delegate void WriteHandler(byte value);

        /// <summary>
        /// Raised on each write, after the value was kept.
        /// </summary>
        public event WriteHandler? OnWrite;

        /// <summary>
        /// Gets the value last written; 0 after a reset.
        /// </summary>
        public byte LastValue => _last;

        /// <inheritdoc/>
        public uint StartPort => 0x0000;

        /// <inheritdoc/>
        public uint EndPort => 0xFFFF;

        /// <inheritdoc/>
        public override void Reset()
        {
            _last = 0;
        }

        /// <summary>
        /// Says whether a port address is this port: bit 1 clear, bit 12 set, bits 13 to 15 clear.
        /// </summary>
        /// <param name="port">
        /// The port address.
        /// </param>
        /// <returns>
        /// True for <c>$1FFD</c> and the other addresses of that pattern.
        /// </returns>
        public bool IsMappedPort(uint port) => (port & 0xF002) == 0x1000;

        /// <summary>
        /// Reads the port. It is write only, so the processor gets $FF: on these machines a port with nothing to read
        /// gives 255.
        /// </summary>
        /// <param name="port">
        /// The port address.
        /// </param>
        /// <returns>
        /// $FF.
        /// </returns>
        public byte ReadPort(uint port) => 0xFF;

        /// <inheritdoc/>
        public override byte PeekPort(uint port) => 0xFF;

        /// <inheritdoc/>
        public void WritePort(uint port, byte value)
        {
            _last = value;
            OnWrite?.Invoke(value);
        }

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            return channel == 0 && registerIndex == (int)SpectrumPlus3PagingRegister.Paging ? _last : (byte)0;
        }
    }
}
