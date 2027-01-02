//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.Yamaha;

namespace RetroCore.Devices.Isa
{
    /// <summary>
    /// The two I/O ports of an <see cref="AdLibCard"/>, as they sit on the machine's I/O bus.
    /// </summary>
    /// <remarks>
    /// "The Ad Lib Music Synthesizer Card - Programming Guide" (Tero Töttö), p.3:
    ///  - 388h: "Index register (write), Status register (read)": the YM3812 with its A0 pin low.
    ///  - 389h: "Data register (write only)": the YM3812 with A0 high.
    /// A read of 389h is in neither guide; the card answers FFh, a bus nothing drives (NOT
    /// VERIFIED; Nuget/BUGS.md, row "AdLib card"). A status read has no side effect on the chip,
    /// so a peek is the same as a read.
    /// </remarks>
    [Chip(0,
        Name = "AdLib ports",
        Description = "AdLib Music Synthesizer Card I/O ports: the YM3812's address/status port and its data port",
        Manufacturer = "Ad Lib (board); Yamaha (YM3812)",
        PartNumber = "AdLib",
        Year = 0)]
    [ChipRegisterMap(typeof(AdLibCardRegister))]
    public sealed class AdLibCardPorts : ChipBase, IIODevice
    {
        // ── Fields ──

        private readonly YM3812 _chip;
        private readonly uint _base;

        // ── Constants ──

        // What a read of the data port gives: nothing drives the bus (see the class remarks).
        private const byte UndrivenBus = 0xFF;

        // ── Constructors ──

        /// <summary>
        /// Builds the ports of a card.
        /// </summary>
        /// <param name="chip">
        /// The card's YM3812.
        /// </param>
        /// <param name="basePort">
        /// The first port, 388h.
        /// </param>
        /// <param name="name">
        /// The name on the bus, unique among its devices.
        /// </param>
        public AdLibCardPorts(YM3812 chip, uint basePort, string name)
        {
            _chip = chip;
            _base = basePort;
            Name = name;
        }

        // ── Properties ──

        /// <inheritdoc/>
        public uint StartPort => _base;

        /// <inheritdoc/>
        public uint EndPort => _base + AdLibCard.PortCount - 1;

        // ── Public methods ──

        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => port - _base < AdLibCard.PortCount;

        /// <summary>
        /// Reads a port: the status byte at 388h, FFh at 389h.
        /// </summary>
        /// <param name="port">
        /// 388h or 389h.
        /// </param>
        /// <returns>
        /// The byte read.
        /// </returns>
        public byte ReadPort(uint port) => port == _base ? _chip.ReadStatus() : UndrivenBus;

        /// <summary>
        /// Reads a port without changing anything (a status read changes nothing anyway).
        /// </summary>
        /// <param name="port">
        /// 388h or 389h.
        /// </param>
        /// <returns>
        /// What <see cref="ReadPort"/> would return.
        /// </returns>
        public override byte PeekPort(uint port) => ReadPort(port);

        /// <summary>
        /// Writes a port: the register address at 388h, the register data at 389h.
        /// </summary>
        /// <param name="port">
        /// 388h or 389h.
        /// </param>
        /// <param name="value">
        /// The byte written.
        /// </param>
        public void WritePort(uint port, byte value) => _chip.Write(port != _base, value);

        /// <summary>
        /// Nothing to clear: the ports hold no state. The chip is the card's, which
        /// <see cref="AdLibCard.Reset"/> resets.
        /// </summary>
        public override void Reset()
        {
        }
    }
}
