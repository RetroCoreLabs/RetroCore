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
    /// The printer port of the ZX Spectrum +2A and +3 at <c>$0FFD</c>, with no printer plugged in.
    /// </summary>
    /// <remarks>
    /// <para><b>What the real port is</b></para>
    /// A write goes to the data latch of the printer plug (a 74273); the strobe is bit 4 of port <c>$1FFD</c>. A read
    /// gives the BUSY line of the printer in bit 0: "If the printer is off line or non-existent, then this bit will
    /// be 1". Source: "ZX Spectrum +3" manual (Amstrad), chapter 8, parts 23 and 30.
    /// <para><b>What is built</b></para>
    /// Only the answer of the port with nothing plugged in: a write is kept and goes nowhere, a read gives 1 in
    /// bit 0. No printer can be connected.
    /// <para><b>Not in the documents</b></para>
    /// The other seven bits of a read: they are given as 1, as a port with nothing on it reads on these machines.
    /// Which address lines pick the port: taken as the rule the FAQ gives for <c>$1FFD</c> (bit 1 clear and bits 12 to
    /// 15 as in the address), here bit 1 clear and bits 12 to 15 clear.
    /// </remarks>
    // The latch is a 74273 on the board; the port decoding is in the gate array. No year is stated in the manuals.
    [Chip(0,
        Name = "Spectrum +3 printer port",
        Description = "Printer port $0FFD of the ZX Spectrum +2A and +3 with no printer plugged in: data latch, and BUSY in bit 0 of a read",
        Manufacturer = "Amstrad")]
    public sealed class SpectrumPlus3PrinterPort : ChipBase, IIODevice
    {
        // BUSY high in bit 0, and the bits the manual does not describe as 1.
        private const byte NoPrinter = 0xFF;

        private byte _data;

        /// <summary>
        /// Makes the port.
        /// </summary>
        /// <param name="name">
        /// Name of the device on the bus.
        /// </param>
        public SpectrumPlus3PrinterPort(string name = "ZXPlus3-Printer")
        {
            Name = name;
        }

        /// <summary>
        /// Gets the byte last written to the data latch; 0 after a reset.
        /// </summary>
        public byte Data => _data;

        /// <inheritdoc/>
        public uint StartPort => 0x0000;

        /// <inheritdoc/>
        public uint EndPort => 0xFFFF;

        /// <inheritdoc/>
        public override void Reset()
        {
            _data = 0;
        }

        /// <summary>
        /// Says whether a port address is this port: bit 1 clear and bits 12 to 15 clear.
        /// </summary>
        /// <param name="port">
        /// The port address.
        /// </param>
        /// <returns>
        /// True for <c>$0FFD</c> and the other addresses of that pattern.
        /// </returns>
        public bool IsMappedPort(uint port) => (port & 0xF002) == 0x0000;

        /// <summary>
        /// Reads the port: BUSY in bit 0 is 1, because no printer is there.
        /// </summary>
        /// <param name="port">
        /// The port address.
        /// </param>
        /// <returns>
        /// $FF.
        /// </returns>
        public byte ReadPort(uint port) => NoPrinter;

        /// <inheritdoc/>
        public override byte PeekPort(uint port) => NoPrinter;

        /// <inheritdoc/>
        public void WritePort(uint port, byte value)
        {
            _data = value;
        }
    }
}
