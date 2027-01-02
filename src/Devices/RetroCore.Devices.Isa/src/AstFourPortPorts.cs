//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.ComponentModel;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.NationalSemi;

namespace RetroCore.Devices.Isa
{
    /// <summary>
    /// The eight I/O ports of one channel of an <see cref="AstFourPortCard"/>: the board's address
    /// decoder in front of that channel's NS16450, as it sits on the machine's I/O bus.
    /// </summary>
    /// <remarks>
    /// <para>The board decodes its ports with a PROM that selects the chip of each channel and,
    /// at channel 4's scratch register address, reads the interrupt vector instead (AST "Async
    /// Cluster Adapter User's Manual", 000344-001A, June 1986, page 4-1 and page 4-3 NOTE:
    /// "The internal register address (A7) of channel 4's ACE is used to implement the interrupt
    /// vector, making the scratch register of the ACE for channel 4 inaccessible"). The card does
    /// the decoding (<see cref="AstFourPortCard"/>); this class only puts the channel's ports on
    /// the bus, one device per channel, because in compatible mode channels 1 and 2 sit at 3F8h
    /// and 2F8h, far from channels 3 and 4.</para>
    /// <para>A peek reads without side effects and never fails, so the chip browser can show a
    /// port without clearing an interrupt or taking a received byte.</para>
    /// </remarks>
    [Chip(0,
        Name = "AST FourPort channel",
        Description = "One channel of the AST FourPort (Async Cluster Adapter): an NS16450 UART behind eight I/O ports; on channel 4 the last port is the card's interrupt vector",
        Manufacturer = "National Semiconductor (UART); AST Research (Async Cluster Adapter, board CC-832)",
        PartNumber = "NS16450")]
    [ChipRegisterMap(typeof(AstFourPortRegister))]
    public sealed class AstFourPortPorts : ChipBase, IIODevice
    {
        private readonly AstFourPortCard _card;
        private readonly int _channel;
        private readonly uint _base;

        /// <summary>
        /// Builds the decoder of one channel at one base port.
        /// </summary>
        /// <param name="card">
        /// The card, which decodes the access.
        /// </param>
        /// <param name="channel">
        /// The channel, 0 for channel 1 to 3 for channel 4.
        /// </param>
        /// <param name="basePort">
        /// The first of the channel's eight ports.
        /// </param>
        /// <param name="name">
        /// The name on the bus, unique among its devices.
        /// </param>
        public AstFourPortPorts(AstFourPortCard card, int channel, uint basePort, string name)
        {
            _card = card;
            _channel = channel;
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
        /// Reads a port: a chip register, or on channel 4's last port the interrupt vector.
        /// </summary>
        /// <param name="port">
        /// One of the eight ports.
        /// </param>
        /// <returns>
        /// The value on the bus.
        /// </returns>
        public byte ReadPort(uint port) => _card.ReadPort(_channel, port - _base);

        /// <summary>
        /// Reads a port without changing anything.
        /// </summary>
        /// <param name="port">
        /// One of the eight ports.
        /// </param>
        /// <returns>
        /// The register's value.
        /// </returns>
        public override byte PeekPort(uint port) => _card.PeekPort(_channel, port - _base);

        /// <summary>
        /// Writes a port, and the card drives its interrupt lines again.
        /// </summary>
        /// <param name="port">
        /// One of the eight ports.
        /// </param>
        /// <param name="value">
        /// The value.
        /// </param>
        public void WritePort(uint port, byte value) => _card.WritePort(_channel, port - _base, value);

        /// <summary>
        /// Nothing of its own to reset: the chips are the card's, which
        /// <see cref="AstFourPortCard.Reset"/> resets.
        /// </summary>
        public override void Reset()
        {
        }
    }

    /// <summary>
    /// The eight ports of an AST FourPort channel, by their offset from the channel's base: the
    /// NS16450's registers, and on channel 4 the card's interrupt vector in place of the scratch
    /// register.
    /// </summary>
    public enum AstFourPortRegister
    {
        /// <summary>
        /// Receive buffer, transmit holding, or divisor latch low.
        /// </summary>
        [Description("Receive buffer (read, takes the byte) / Transmit holding (write); divisor low when LCR bit 7 is 1")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Data = 0,

        /// <summary>
        /// Interrupt enable, or divisor latch high.
        /// </summary>
        [Description("Interrupt enable; divisor high when LCR bit 7 is 1")]
        [ChipRegisterBits(typeof(Ns16550IerBits), Access = RegisterAccess.ReadWrite)]
        InterruptEnable = 1,

        /// <summary>
        /// Interrupt identification.
        /// </summary>
        [Description("Interrupt identification, the highest interrupt waiting; the read clears a transmitter-empty interrupt")]
        [ChipRegisterBits(typeof(AstFourPortInterruptIdBits), Access = RegisterAccess.ReadHasSideEffects)]
        InterruptId = 2,

        /// <summary>
        /// Line control.
        /// </summary>
        [Description("Line control: word length, stop bits, parity, break, divisor access")]
        [ChipRegisterBits(typeof(Ns16550LcrBits), Access = RegisterAccess.ReadWrite)]
        LineControl = 3,

        /// <summary>
        /// Modem control.
        /// </summary>
        [Description("Modem control: DTR, RTS, OUT1 (interrupt of a shared channel off), OUT2 (interrupt gate in compatible mode), loop")]
        [ChipRegisterBits(typeof(Ns16550McrBits), Access = RegisterAccess.ReadWrite)]
        ModemControl = 4,

        /// <summary>
        /// Line status.
        /// </summary>
        [Description("Line status; the read clears the error bits")]
        [ChipRegisterBits(typeof(Ns16550LsrBits), Access = RegisterAccess.ReadHasSideEffects)]
        LineStatus = 5,

        /// <summary>
        /// Modem status.
        /// </summary>
        [Description("Modem status; the read clears the change bits")]
        [ChipRegisterBits(typeof(Ns16550MsrBits), Access = RegisterAccess.ReadHasSideEffects)]
        ModemStatus = 6,

        /// <summary>
        /// Scratch register on channels 1 to 3; the card's interrupt vector on channel 4.
        /// </summary>
        [Description("Channels 1-3 a scratch byte. Channel 4: the interrupt vector of the whole card")]
        [ChipRegisterBits(typeof(AstFourPortVectorBits), Access = RegisterAccess.ReadWrite)]
        ScratchOrVector = 7,
    }
}
