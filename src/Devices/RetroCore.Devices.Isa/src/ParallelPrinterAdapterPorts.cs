//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Devices.Isa
{
    /// <summary>
    /// The registers of the IBM Parallel Printer Adapter, as offsets from its base port (378h or
    /// 278h), from the IBM PC Technical Reference p.2-67 and 2-68.
    /// </summary>
    public enum ParallelPrinterAdapterRegister
    {
        /// <summary>
        /// Data (offset 0): the data latch on pins 2-9, read back from the pins.
        /// </summary>
        [System.ComponentModel.Description("Data - the data latch on pins 2-9 (read back from the pins)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data = 0,

        /// <summary>
        /// Status (offset 1, read only): the printer's lines as they are now.
        /// </summary>
        [System.ComponentModel.Description("Status - BUSY inverted, -ACK, PE, SLCT, -ERROR as the pins are now")]
        [ChipRegisterBits(typeof(ParallelPrinterStatusBits), Access = RegisterAccess.ReadOnly)]
        Status = 1,

        /// <summary>
        /// Control (offset 2): STROBE, AUTO FEED, INIT, SELECT IN and the interrupt enable.
        /// </summary>
        [System.ComponentModel.Description("Control - STROBE, AUTO FEED, INIT, SELECT IN, IRQ enable")]
        [ChipRegisterBits(typeof(ParallelPrinterControlBits), Access = RegisterAccess.ReadWrite)]
        Control = 2,
    }

    /// <summary>
    /// The bits of the status register (IBM PC Technical Reference p.2-68; logic p.D-22).
    /// </summary>
    [Flags]
    public enum ParallelPrinterStatusBits : byte
    {
        /// <summary>
        /// No bit set.
        /// </summary>
        None = 0,

        /// <summary>
        /// Bit 3: the -ERROR pin (15); 1 while the printer reports no error.
        /// </summary>
        [System.ComponentModel.Description("-ERROR pin (1 = no error)")]
        NotError = 0x08,

        /// <summary>
        /// Bit 4: SLCT (pin 13); 1 while the printer is selected.
        /// </summary>
        [System.ComponentModel.Description("SLCT: printer selected")]
        Select = 0x10,

        /// <summary>
        /// Bit 5: PE (pin 12); 1 while the printer is out of paper.
        /// </summary>
        [System.ComponentModel.Description("PE: out of paper")]
        PaperEnd = 0x20,

        /// <summary>
        /// Bit 6: the -ACK pin (10); 0 during the printer's acknowledge pulse.
        /// </summary>
        [System.ComponentModel.Description("-ACK pin (0 = acknowledging)")]
        NotAcknowledge = 0x40,

        /// <summary>
        /// Bit 7: BUSY (pin 11) inverted; 1 while the printer is not busy.
        /// </summary>
        [System.ComponentModel.Description("BUSY inverted (1 = not busy)")]
        NotBusy = 0x80,
    }

    /// <summary>
    /// The bits of the control register (IBM PC Technical Reference p.2-67 and 2-68).
    /// </summary>
    [Flags]
    public enum ParallelPrinterControlBits : byte
    {
        /// <summary>
        /// No bit set.
        /// </summary>
        None = 0,

        /// <summary>
        /// Bit 0: 1 makes -STROBE (pin 1) low.
        /// </summary>
        [System.ComponentModel.Description("STROBE (1 = pin 1 low)")]
        Strobe = 0x01,

        /// <summary>
        /// Bit 1: 1 makes -AUTO FEED XT (pin 14) low.
        /// </summary>
        [System.ComponentModel.Description("AUTO FEED (1 = pin 14 low)")]
        AutoFeed = 0x02,

        /// <summary>
        /// Bit 2: 0 makes -INIT (pin 16) low, which resets the printer.
        /// </summary>
        [System.ComponentModel.Description("-INIT pin (0 = printer reset)")]
        NotInit = 0x04,

        /// <summary>
        /// Bit 3: 1 makes -SLCT IN (pin 17) low.
        /// </summary>
        [System.ComponentModel.Description("SELECT IN (1 = pin 17 low)")]
        SelectIn = 0x08,

        /// <summary>
        /// Bit 4: 1 lets the printer's acknowledge drive IRQ 7.
        /// </summary>
        [System.ComponentModel.Description("IRQ enable")]
        IrqEnable = 0x10,
    }

    /// <summary>
    /// The eight I/O ports of a <see cref="ParallelPrinterAdapterCard"/>, as they sit on the
    /// machine's I/O bus.
    /// </summary>
    /// <remarks>
    /// The card decodes A0-A1 and not A2 (logic p.D-34), so base + 4 to base + 7 are the same
    /// registers as base + 0 to base + 3. The registers and their bits are described on
    /// <see cref="ParallelPrinterAdapterCard"/>. A status read brings the printer up to this
    /// moment first; a peek does not, and a peek of a data latch never written shows FFh where a
    /// guest read fails loudly.
    /// </remarks>
    [Chip(0,
        Name = "Parallel printer adapter",
        Description = "IBM Parallel Printer Adapter: the data latch, status buffer and control latch of a printer port",
        Manufacturer = "IBM",
        PartNumber = "Parallel Printer Adapter",
        Year = 1981)]
    [ChipRegisterMap(typeof(ParallelPrinterAdapterRegister))]
    public sealed class ParallelPrinterAdapterPorts : ChipBase, IIODevice
    {
        // ── Fields ──

        private readonly ParallelPrinterAdapterCard _card;
        private readonly uint _base;

        // ── Constructors ──

        /// <summary>
        /// Builds the ports of a card.
        /// </summary>
        /// <param name="card">
        /// The card that holds the latches and the printer.
        /// </param>
        /// <param name="basePort">
        /// The first port, 378h or 278h.
        /// </param>
        /// <param name="name">
        /// The name on the bus, unique among its devices.
        /// </param>
        public ParallelPrinterAdapterPorts(ParallelPrinterAdapterCard card, uint basePort, string name)
        {
            _card = card;
            _base = basePort;
            Name = name;
        }

        // ── Properties ──

        /// <inheritdoc/>
        public uint StartPort => _base;

        /// <inheritdoc/>
        public uint EndPort => _base + ParallelPrinterAdapterCard.PortCount - 1;

        // ── Public methods ──

        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => port - _base < ParallelPrinterAdapterCard.PortCount;

        /// <summary>
        /// Reads a port as the CPU does.
        /// </summary>
        /// <param name="port">
        /// A port of the card.
        /// </param>
        /// <returns>
        /// The byte read.
        /// </returns>
        public byte ReadPort(uint port) => _card.Read((int)((port - _base) & 3));

        /// <summary>
        /// Reads a port without changing anything.
        /// </summary>
        /// <param name="port">
        /// A port of the card.
        /// </param>
        /// <returns>
        /// What the register holds now.
        /// </returns>
        public override byte PeekPort(uint port) => _card.Peek((int)((port - _base) & 3));

        /// <summary>
        /// Writes a port as the CPU does.
        /// </summary>
        /// <param name="port">
        /// A port of the card.
        /// </param>
        /// <param name="value">
        /// The byte written.
        /// </param>
        public void WritePort(uint port, byte value) => _card.Write((int)((port - _base) & 3), value);

        /// <summary>
        /// Nothing to clear: the latches are the card's, which <see cref="ParallelPrinterAdapterCard.Reset"/>
        /// resets.
        /// </summary>
        public override void Reset()
        {
        }
    }
}
