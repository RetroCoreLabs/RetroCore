//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.MOS.Acia.MOS6551;
using RetroCore.Machines.Base.Console;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// The Super Serial Card of Apple: a 6551 with a cable for a printer, a modem or a terminal, and a ROM that makes
    /// <c>PR#</c> and <c>IN#</c> work.
    /// </summary>
    /// <remarks>
    /// <para>Source: Apple drawing 050-0045-A, "Schematic, Super Serial Card", September 1981. Of the sixteen
    /// addresses of the card, address line A3 chooses the 6551 (<c>$C088-$C08B</c> plus the slot). Below it A0 low
    /// puts the second set of switches on the bus and A1 low the first one, so <c>$C081</c> reads the first and
    /// <c>$C082</c> the second. A switch that is on gives a 0. Bits with no switch are pulled up to 1.</para>
    /// <para>The first set: switches 1 to 4 are bits 7 to 4, the baud rate, and 5 and 6 are bits 1 and 0, the mode.
    /// The second set: switches 1, 2, 3, 4 and 5 are bits 7, 5, 3, 2 and 1, and bit 0 is the CTS line. Switch 2-6
    /// lets the interrupt of the 6551 through.</para>
    /// <para>The ROM of 2 KB is at <c>$C800</c>, and its last page is the card's page <c>$Cn00</c>.</para>
    /// </remarks>
    [Chip(0,
        Name = "Super Serial Card switches",
        Description = "The two switch blocks of the Super Serial Card; its 6551 is a chip of its own",
        Manufacturer = "Apple Computer",
        Year = 1981)]
    [ChipIndirectRegisterMap(typeof(SuperSerialCardRegister))]
    public sealed class SuperSerialCard : IAppleIICard, IChip, IIndirectRegisterFile
    {
        /// <summary>The size of the ROM, 341-0065-A.</summary>
        public const int RomSize = 0x800;

        // Table 1-1 of the "Super Serial Card User's Manual". ImageWriter II: 9600 baud, printer mode, 1 stop bit, no
        // delay, 80 characters, line feed after a carriage return, interrupts off. Personal Modem: 1200 baud, modem
        // mode, 1 stop bit, 7 data bits, no parity, no line feed, interrupts on.
        private const byte PrinterSwitches1 = 0b1110_1110;
        private const byte PrinterSwitches2 = 0b0111_1001;
        private const byte ModemSwitches1 = 0b1000_1100;
        private const byte ModemSwitches2 = 0b0111_0011;

        private const byte ChipSelect = 0x08;
        private const byte ClearToSendOff = 0x01;
        private const int SlotPageInRom = 0x700;

        private readonly AppleIISerialPorts _ports;
        private readonly MOS6551 _chip = new MOS6551(0, 4, "Super Serial Card 6551", hasLine: true);
        private AppleIISerialLine? _line;
        private AppleIISlot? _slot;

        /// <summary>Makes the card.</summary>
        /// <param name="rom">Its ROM, 341-0065-A.</param>
        /// <param name="ports">The serial lines of the machine.</param>
        /// <exception cref="ArgumentException">The ROM is not 2,048 bytes long.</exception>
        public SuperSerialCard(byte[] rom, AppleIISerialPorts ports)
        {
            if (rom.Length != RomSize) throw new ArgumentException("The ROM of the Super Serial Card has 2,048 bytes.", nameof(rom));
            ExpansionRom = rom;
            SlotRom = rom.AsSpan(SlotPageInRom).ToArray();
            _ports = ports;
            _chip.OnInterruptChanged += asserted => _slot?.SetIrq(asserted && !IsForPrinter);
        }

        /// <inheritdoc/>
        public string Name => "Super Serial Card";

        /// <summary>What kind of chip this is.</summary>
        public string ChipType => "Super Serial Card";

        /// <summary>Gets or sets whether the card is in use.</summary>
        public bool IsEnabled { get; set; } = true;

        /// <inheritdoc/>
        public byte[]? SlotRom { get; }

        /// <inheritdoc/>
        public byte[]? ExpansionRom { get; }

        // The switches stand for what is connected.
        private bool IsForPrinter => _line != null && _line.HasPrinter;

        /// <inheritdoc/>
        public void PlugIn(AppleIISlot slot)
        {
            _slot = slot;
            _line = _ports.LineOf(slot.Number);
            slot.Schedule(_chip, MOS6551.BitClockHz, _line.Console.Name + " 6551");
            slot.Schedule(_line, MOS6551.BitClockHz, _line.Console.Name + " line");
            _line.Connect(_chip);
            _ports.CardsChanged();
        }

        /// <inheritdoc/>
        public void PullOut()
        {
            if (_slot == null || _line == null) return;
            _line.Disconnect();
            _slot.Unschedule(_line);
            _slot.Unschedule(_chip);
            _slot.SetIrq(false);
            _slot = null;
            _line = null;
            _ports.CardsChanged();
        }

        /// <inheritdoc/>
        public byte ReadIo(byte reg, byte openBus) => (reg & ChipSelect) != 0 ? _chip.ReadByte(reg) : ReadSwitches(reg);

        /// <inheritdoc/>
        public byte PeekIo(byte reg) => (reg & ChipSelect) != 0 ? _chip.PeekByte(reg) : ReadSwitches(reg);

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex) => ReadSwitches((byte)registerIndex);

        /// <inheritdoc/>
        public void WriteIo(byte reg, byte value)
        {
            if ((reg & ChipSelect) != 0) _chip.WriteByte(reg, value);
        }

        /// <summary>The RESET line goes to the 6551.</summary>
        public void Reset()
        {
            _chip.Reset();
            _line?.SyncSignals();
        }

        private byte ReadSwitches(byte reg)
        {
            byte value = 0xFF;
            if ((reg & 0x02) == 0) value &= IsForPrinter ? PrinterSwitches1 : ModemSwitches1;
            if ((reg & 0x01) == 0)
            {
                value &= IsForPrinter ? PrinterSwitches2 : ModemSwitches2;
                if (!_chip.ClearToSend) value |= ClearToSendOff;
                else value &= unchecked((byte)~ClearToSendOff);
            }
            return value;
        }
    }
}
