//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.NationalSemi;

namespace RetroCore.Devices.Isa
{
    /// <summary>
    /// The 32 I/O ports of one <see cref="NovellEthernetCard"/> (an NE2000 or an NE1000), as they sit on the machine's I/O bus.
    /// </summary>
    /// <remarks>
    /// <para><b>The ports</b> (National Semiconductor AN-887, "AT/LANTIC Software Developer's
    /// Guide", May 1993, figure 4, the NE2000 I/O map): base + 00h-0Fh are the DP8390's registers
    /// on the page its command register selects; base + 10h-17h are the data port, which carries
    /// the chip's remote DMA; base + 18h-1Fh are the reset port.</para>
    /// <para><b>The data port and the bus width.</b> While the chip's DCR selects word transfers
    /// (WTS), each data port transfer is a word. The machine's I/O bus hands a 16-bit IN or OUT to
    /// the card as two byte accesses, the even port and then the odd one (the same split the AT
    /// IDE adapter deals with), so the card puts the halves together: an even read takes a word
    /// from the chip and gives its low byte, holding the high byte for the odd read that follows;
    /// an even write holds the low byte and the odd write gives the chip the word. With byte
    /// transfers each byte access is one transfer.</para>
    /// <para><b>The reset port</b> (AN-887 section 3.1): a read starts the board reset and a write
    /// ends it; the DP8390 then shows RST in its interrupt status.</para>
    /// <para>A peek reads a chip register without its side effects (<see cref="Dp8390.PeekRegister"/>),
    /// so the chip browser can show the ports without clearing a counter or moving the remote
    /// DMA.</para>
    /// </remarks>
    [Chip(0,
        Name = "NE2000 ports",
        Description = "NE2000 network card I/O ports: the DP8390 registers, the remote DMA data port and the reset port (32 ports)",
        Manufacturer = "Novell (board); National Semiconductor (DP8390)",
        PartNumber = "NE2000",
        Year = 0)]
    [ChipRegisterMap(typeof(Ne2000Port))]
    public sealed class Ne2000CardPorts : ChipBase, IIODevice
    {
        // ── Fields ──

        private readonly NovellEthernetCard _card;
        private readonly Dp8390 _chip;
        private readonly uint _base;

        // The high byte of a word read at the even data port, waiting for the odd read; the low
        // byte of a word being written, waiting for the odd write.
        private byte _readHigh;
        private bool _readHighPending;
        private byte _writeLow;
        private bool _writeLowPending;

        // ── Constants ──

        /// <summary>
        /// The number of ports the card decodes.
        /// </summary>
        public const int PortCount = 32;

        // The first data port and the first reset port, from the base.
        private const uint DataPortOffset = 0x10;
        private const uint ResetPortOffset = 0x18;

        // ── Constructors ──

        /// <summary>
        /// Builds the ports of a card at one base port.
        /// </summary>
        /// <param name="card">
        /// The card, whose reset the reset port drives.
        /// </param>
        /// <param name="chip">
        /// The card's DP8390.
        /// </param>
        /// <param name="basePort">
        /// The first of the 32 ports (300h at the factory setting).
        /// </param>
        /// <param name="name">
        /// The name on the bus, unique among its devices.
        /// </param>
        public Ne2000CardPorts(NovellEthernetCard card, Dp8390 chip, uint basePort, string name)
        {
            _card = card;
            _chip = chip;
            _base = basePort;
            Name = name;
        }

        // ── Properties ──

        /// <inheritdoc/>
        public uint StartPort => _base;

        /// <inheritdoc/>
        public uint EndPort => _base + PortCount - 1;

        // ── Public methods ──

        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => port - _base < PortCount;

        /// <summary>
        /// Reads a port: a chip register, the data port or the reset port.
        /// </summary>
        /// <param name="port">
        /// One of the 32 ports.
        /// </param>
        /// <returns>
        /// The byte read.
        /// </returns>
        public byte ReadPort(uint port) => ReadPortImpl(port, peek: false);

        /// <summary>
        /// Reads a port without changing anything.
        /// </summary>
        /// <param name="port">
        /// One of the 32 ports.
        /// </param>
        /// <returns>
        /// What <see cref="ReadPort"/> would return.
        /// </returns>
        public override byte PeekPort(uint port) => ReadPortImpl(port, peek: true);

        /// <summary>
        /// Writes a port: a chip register, the data port or the reset port.
        /// </summary>
        /// <param name="port">
        /// One of the 32 ports.
        /// </param>
        /// <param name="value">
        /// The byte written.
        /// </param>
        /// <exception cref="NotSupportedException">
        /// Thrown for a byte write to the odd data port in word mode that does not follow an even
        /// one: a lone byte where the chip takes a word.
        /// </exception>
        public void WritePort(uint port, byte value)
        {
            uint offset = port - _base;
            if (offset < DataPortOffset)
            {
                _chip.WriteRegister((int)offset, value);
                return;
            }
            if (offset < ResetPortOffset)
            {
                WriteData(offset, value);
                return;
            }
            // A write to the reset port ends the reset (AN-887 section 3.1).
            _card.SetBoardReset(false);
        }

        /// <summary>
        /// Clears the data port's half-words. The chip is the card's, which
        /// <see cref="NovellEthernetCard.Reset"/> resets.
        /// </summary>
        public override void Reset()
        {
            _readHighPending = false;
            _writeLowPending = false;
        }

        // ── Private methods ──

        // One port read; peek leaves every side effect out.
        private byte ReadPortImpl(uint port, bool peek)
        {
            uint offset = port - _base;
            if (offset < DataPortOffset)
            {
                return peek ? _chip.PeekRegister((int)offset) : _chip.ReadRegister((int)offset);
            }
            if (offset < ResetPortOffset)
            {
                return ReadData(offset, peek);
            }
            if (!peek)
            {
                // A read of the reset port starts the reset (AN-887 section 3.1).
                _card.SetBoardReset(true);
            }
            // What the board puts on the data lines for this read is not documented; nothing
            // drives them in this model, so the bus floats high (NOT VERIFIED; Nuget/BUGS.md).
            return 0xFF;
        }

        // A data port read.
        private byte ReadData(uint offset, bool peek)
        {
            if (!_chip.WordTransfers)
            {
                return (byte)(peek ? _chip.PeekRemoteDma() : _chip.ReadRemoteDma());
            }
            bool odd = (offset & 1) != 0;
            if (odd && _readHighPending)
            {
                if (!peek)
                {
                    _readHighPending = false;
                }
                return _readHigh;
            }
            if (peek)
            {
                ushort latch = _chip.PeekRemoteDma();
                return odd ? (byte)(latch >> 8) : (byte)latch;
            }
            ushort word = _chip.ReadRemoteDma();
            if (odd)
            {
                // A byte read at the odd port on its own: the card answers on the high data
                // lines with the upper byte of the word the chip gave.
                return (byte)(word >> 8);
            }
            _readHigh = (byte)(word >> 8);
            _readHighPending = true;
            return (byte)word;
        }

        // A data port write.
        private void WriteData(uint offset, byte value)
        {
            if (!_chip.WordTransfers)
            {
                _chip.WriteRemoteDma(value);
                return;
            }
            if ((offset & 1) == 0)
            {
                _writeLow = value;
                _writeLowPending = true;
                return;
            }
            if (!_writeLowPending)
            {
                throw new NotSupportedException("NE2000: a byte write to the odd data port in word mode with no even byte before it; "
                    + "an 8-bit write where the DP8390 takes a word is not built.");
            }
            _writeLowPending = false;
            _chip.WriteRemoteDma((ushort)(_writeLow | (value << 8)));
        }
    }

    /// <summary>
    /// The NE2000's I/O ports, by their offset from the base (AN-887 figure 4).
    /// </summary>
    public enum Ne2000Port
    {
        /// <summary>
        /// The DP8390 command register.
        /// </summary>
        [System.ComponentModel.Description("DP8390 command register: page select, remote DMA command, transmit, start, stop")]
        [ChipRegisterBits(typeof(Dp8390CommandBits), Access = RegisterAccess.ReadWrite)]
        Command = 0x00,

        /// <summary>
        /// DP8390 register 01h.
        /// </summary>
        [System.ComponentModel.Description("DP8390 register 01h on the selected page (page 0: CLDA0 read, PSTART write; page 1: PAR0; page 2: PSTART read, CLDA0 write)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Register01 = 0x01,

        /// <summary>
        /// DP8390 register 02h.
        /// </summary>
        [System.ComponentModel.Description("DP8390 register 02h on the selected page (page 0: CLDA1 read, PSTOP write; page 1: PAR1; page 2: PSTOP read, CLDA1 write)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Register02 = 0x02,

        /// <summary>
        /// DP8390 register 03h.
        /// </summary>
        [System.ComponentModel.Description("DP8390 register 03h on the selected page (page 0: BNRY; page 1: PAR2; page 2: remote next packet pointer)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Register03 = 0x03,

        /// <summary>
        /// DP8390 register 04h.
        /// </summary>
        [System.ComponentModel.Description("DP8390 register 04h on the selected page (page 0: TSR read, TPSR write; page 1: PAR3; page 2: TPSR read)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Register04 = 0x04,

        /// <summary>
        /// DP8390 register 05h.
        /// </summary>
        [System.ComponentModel.Description("DP8390 register 05h on the selected page (page 0: NCR read, TBCR0 write; page 1: PAR4; page 2: local next packet pointer)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Register05 = 0x05,

        /// <summary>
        /// DP8390 register 06h.
        /// </summary>
        [System.ComponentModel.Description("DP8390 register 06h on the selected page (page 0: FIFO read, TBCR1 write; page 1: PAR5)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Register06 = 0x06,

        /// <summary>
        /// DP8390 register 07h.
        /// </summary>
        [System.ComponentModel.Description("DP8390 register 07h on the selected page (page 0: ISR; page 1: CURR)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Register07 = 0x07,

        /// <summary>
        /// DP8390 register 08h.
        /// </summary>
        [System.ComponentModel.Description("DP8390 register 08h on the selected page (page 0: CRDA0 read, RSAR0 write; page 1: MAR0)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Register08 = 0x08,

        /// <summary>
        /// DP8390 register 09h.
        /// </summary>
        [System.ComponentModel.Description("DP8390 register 09h on the selected page (page 0: CRDA1 read, RSAR1 write; page 1: MAR1)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Register09 = 0x09,

        /// <summary>
        /// DP8390 register 0Ah.
        /// </summary>
        [System.ComponentModel.Description("DP8390 register 0Ah on the selected page (page 0: RBCR0 write; page 1: MAR2)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Register0A = 0x0A,

        /// <summary>
        /// DP8390 register 0Bh.
        /// </summary>
        [System.ComponentModel.Description("DP8390 register 0Bh on the selected page (page 0: RBCR1 write; page 1: MAR3)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Register0B = 0x0B,

        /// <summary>
        /// DP8390 register 0Ch.
        /// </summary>
        [System.ComponentModel.Description("DP8390 register 0Ch on the selected page (page 0: RSR read, RCR write; page 1: MAR4; page 2: RCR read)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Register0C = 0x0C,

        /// <summary>
        /// DP8390 register 0Dh.
        /// </summary>
        [System.ComponentModel.Description("DP8390 register 0Dh on the selected page (page 0: CNTR0 read, TCR write; page 1: MAR5; page 2: TCR read)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Register0D = 0x0D,

        /// <summary>
        /// DP8390 register 0Eh.
        /// </summary>
        [System.ComponentModel.Description("DP8390 register 0Eh on the selected page (page 0: CNTR1 read, DCR write; page 1: MAR6; page 2: DCR read)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Register0E = 0x0E,

        /// <summary>
        /// DP8390 register 0Fh.
        /// </summary>
        [System.ComponentModel.Description("DP8390 register 0Fh on the selected page (page 0: CNTR2 read, IMR write; page 1: MAR7; page 2: IMR read)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Register0F = 0x0F,

        /// <summary>
        /// The data port.
        /// </summary>
        [System.ComponentModel.Description("Data port (10h-17h), the remote DMA of the DP8390; the read takes the next byte or word, shown is the low byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        DataPort = 0x10,

        /// <summary>
        /// The reset port.
        /// </summary>
        [System.ComponentModel.Description("Reset port (18h-1Fh); a read starts the board reset, a write ends it")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        ResetPort = 0x18,
    }
}
