//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.NationalSemi;

namespace RetroCore.Devices.Isa
{
    /// <summary>
    /// The eight I/O ports of one <see cref="PcSerialCard"/>: the card's address decoder in front
    /// of its NS16450, as it sits on the machine's I/O bus.
    /// </summary>
    /// <remarks>
    /// <para>The decoder answers the eight ports from the base its port jumper selects and hands
    /// the chip register 0 to 7 of its window, so the chip is the same whatever the jumper says.
    /// After every write it has the card look at OUT 2 again: an MCR write moves OUT 2 without
    /// changing the chip's own interrupt request, and OUT 2 gates the card's interrupt line (IBM
    /// PC AT Technical Reference, "Serial/Parallel Adapter", page 5: "Pin 31 controls interrupts
    /// to the system").</para>
    /// <para>The register map is the chip's (<see cref="Ns16550Register"/>), and a peek reads the
    /// chip without its side effects (<see cref="Ns16550.PeekByte"/>), so the chip browser can
    /// show the port without clearing an interrupt or taking a received byte.</para>
    /// </remarks>
    [Chip(0,
        Name = "Serial port",
        Description = "Serial port card: an NS16450 UART at COM1 to COM4 (eight I/O ports), its interrupt gated by MCR OUT 2",
        Manufacturer = "National Semiconductor (UART); IBM PC AT Serial/Parallel Adapter serial side",
        PartNumber = "NS16450",
        Year = 1984)]
    [ChipRegisterMap(typeof(Ns16550Register))]
    public sealed class PcSerialCardPorts : ChipBase, IIODevice
    {
        private readonly PcSerialCard _card;
        private readonly Ns16550 _uart;
        private readonly uint _base;

        /// <summary>
        /// Builds the decoder of a card at one base port.
        /// </summary>
        /// <param name="card">
        /// The card, told after every write so it can drive its interrupt line.
        /// </param>
        /// <param name="uart">
        /// The card's UART.
        /// </param>
        /// <param name="basePort">
        /// The first of the eight ports (0x3F8 for COM1).
        /// </param>
        /// <param name="name">
        /// The name on the bus, unique among its devices.
        /// </param>
        public PcSerialCardPorts(PcSerialCard card, Ns16550 uart, uint basePort, string name)
        {
            _card = card;
            _uart = uart;
            _base = basePort;
            Name = name;
        }

        /// <inheritdoc/>
        public uint StartPort => _base;

        /// <inheritdoc/>
        public uint EndPort => _base + 7;

        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => port - _base < 8;

        /// <summary>
        /// Reads a chip register. A read can clear an interrupt (IIR, LSR, RBR, MSR); the chip
        /// reports that itself.
        /// </summary>
        /// <param name="port">
        /// One of the eight ports.
        /// </param>
        /// <returns>
        /// The register's value.
        /// </returns>
        public byte ReadPort(uint port) => _uart.ReadByte(ChipAddress(port));

        /// <summary>
        /// Reads a chip register without changing anything.
        /// </summary>
        /// <param name="port">
        /// One of the eight ports.
        /// </param>
        /// <returns>
        /// What <see cref="ReadPort"/> would return.
        /// </returns>
        public override byte PeekPort(uint port) => _uart.PeekByte(ChipAddress(port));

        /// <summary>
        /// Writes a chip register, then has the card look at its interrupt line again.
        /// </summary>
        /// <param name="port">
        /// One of the eight ports.
        /// </param>
        /// <param name="value">
        /// The value.
        /// </param>
        public void WritePort(uint port, byte value)
        {
            _uart.WriteByte(ChipAddress(port), value);
            _card.UpdateInterrupt();
        }

        /// <summary>
        /// Nothing of its own to reset: the chip is the card's, which
        /// <see cref="PcSerialCard.Reset"/> resets.
        /// </summary>
        public override void Reset()
        {
        }

        // The chip address of a port: the same register number in the chip's own window.
        private uint ChipAddress(uint port) => _uart.StartAddress + (port - _base);
    }
}
