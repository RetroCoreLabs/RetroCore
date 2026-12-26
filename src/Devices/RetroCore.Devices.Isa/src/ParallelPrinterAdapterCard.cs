//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Source for this card: IBM Personal Computer Technical Reference, 6025008, August 1981
// (bitsavers: pdf/ibm/pc/pc/6025008_PC_Technical_Reference_Aug81.pdf):
//  - p.2-65, "Parallel Printer Adapter": 12 latched outputs that read back, 5 inputs, one input
//    that can interrupt, the power-on reset "ORed" with a program output.
//  - p.2-66, figure 16: the block diagram (data latch, control latch with CLR, status buffer).
//  - p.2-67: output to 378h (data, pins 2-9) and to 37Ah (bits 0-3 to pins 1, 14, 16, 17,
//    "outputs, or inverted versions of their outputs"; bit 4 IRQ enable: "the card will
//    interrupt the CPU on the condition that Pin 10 transitions high to low").
//  - p.2-68: input from 378h (the data pins, "'or' ed with the latch contents" when something
//    else drives them), from 379h (bit 7 pin 11*, bit 6 pin 10, bit 5 pin 12, bit 4 pin 13,
//    bit 3 pin 15, bits 2-0 "-"), from 37Ah (pins 1, 14, 16, 17 and the IRQ enable; the
//    states after a reset: IRQ enable 0, pin 17 1, pin 16 0, pin 14 1, pin 1 1).
//  - p.2-69: the 25-pin connector.
//  - p.D-34, "Parallel Printer Adapter" logic: A0-A1 into a 74LS155 (writes decoded at offsets
//    0 and 2, reads at 0, 1 and 2; offset 3 decodes nothing), A2 not connected, A3-A6 and A9
//    high, A7 low, A8 through jumper J1 (drawn to ground: 378h; open: 278h); a 74LS374 data
//    latch (no clear), a 74LS174 control latch cleared by RESET; IRQ 7.
//  - p.D-22, Monochrome Display and Parallel Printer Adapter logic 11 of 12 (the same printer
//    logic): status bit 3 is -ERROR through a 74LS125; bits 4-7 come through an inverting
//    74LS240 from +SLCT (inverted first), +PE (inverted first), -ACK (inverted first) and +BUSY;
//    bits 0-2 are driven by nothing; +IRQ 7 is NOT -ACK through a 74LS125 enabled by IRQ EN.
//  - IBM Personal Computer AT Technical Reference, 1502494, March 1984, p.5-123 and 5-124: the
//    BIOS INT 17h code (writes the byte, waits for status bit 7 = 1 "not busy", sets the control
//    port to 0Dh then 0Ch to pulse STROBE; initialise holds 08h, INIT low, then writes 0Ch).
//

using System;
using System.Collections.Generic;
using RetroCore.Buses.Isa;

namespace RetroCore.Devices.Isa
{
    /// <summary>
    /// The IBM Parallel Printer Adapter: an 8-bit card with a data latch, a control latch and a
    /// status buffer at 378h-37Ah (or 278h-27Ah by jumper J1), interrupting on IRQ 7, with a
    /// printer on its cable.
    /// </summary>
    /// <remarks>
    /// <para><b>The registers</b> (Technical Reference p.2-67 and 2-68, logic p.D-34 and D-22):</para>
    /// The ports, base + offset:
    ///  - 0, write: the data latch, on pins 2-9. Read: the data pins, which is the latch as
    ///    long as nothing else drives them (the printer does not).
    ///  - 1, read: the status. Bit 7 is BUSY inverted (1 = not busy), bit 6 the -ACK pin, bit 5
    ///    PE, bit 4 SLCT, bit 3 the -ERROR pin. Bits 2-0 are driven by nothing.
    ///  - 2, write: the control latch, bits 0-4. Bit 0 drives -STROBE (pin 1), bit 1 -AUTO FEED
    ///    (pin 14) and bit 3 -SLCT IN (pin 17) through inverters, so a 1 makes the line low;
    ///    bit 2 drives -INIT (pin 16) as written, so a 0 makes it low; bit 4 enables the
    ///    interrupt. Read: bits 0-4 as written. Bits 7-5 are driven by nothing.
    ///  - 1 and 3, write: nothing (the decoder outputs are not connected). 3, read: nothing.
    ///  - 4 to 7: the same as 0 to 3 (A2 is not decoded).
    /// <para><b>Undriven bits.</b> A bit no chip drives reads 1 here, as a port no card answers
    /// reads FFh on this machine's bus. The book does not give a value (BUGS row "Parallel
    /// printer").</para>
    /// <para><b>The interrupt.</b> With bit 4 set, +IRQ 7 is the -ACK pin inverted, so the line
    /// rises when the printer's ACKNLG starts ("Pin 10 transitions high to low", p.2-67) and falls
    /// when it ends; the 8259 takes the rising edge. With bit 4 clear the card does not drive the
    /// line.</para>
    /// <para><b>Reset.</b> The bus RESET line clears the control latch (D-34): STROBE, AUTO FEED
    /// and SLCT IN go high and INIT low, so the printer is reset with the computer (p.2-65). The
    /// data latch has no clear and keeps its value.</para>
    /// <para><b>Fails loudly.</b> A read of the data port before anything was written to it: a
    /// 74LS374 comes up holding nothing known, and the book does not say (BUGS row).</para>
    /// <para><b>Not this card.</b> 3BCh-3BEh is the same printer logic on the IBM Monochrome
    /// Display and Printer Adapter, a video card; the PC/AT's video is on its board, so that card
    /// is not offered.</para>
    /// </remarks>
    [IsaCard(Id = CardId, Name = "IBM Parallel Printer Adapter", Maker = "IBM",
        Model = "Personal Computer Parallel Printer Adapter", Year = 1981, Width = IsaSlotWidth.Bits8,
        Description = "8-bit printer port at 378h or 278h, IRQ 7, with a printer whose output shows in the printer window.")]
    [IsaJumper(IoJumper, "I/O address", Choices = "378|278", Default = "378", Hex = true,
        Labels = "378=378h-37Fh (jumper J1 fitted, as the logic diagram draws it)|278=278h-27Fh (jumper J1 open)")]
    public sealed class ParallelPrinterAdapterCard : IIsaCard
    {
        // ── Fields ──

        private readonly ParallelPrinter _printer;

        // The slot while the card is fitted.
        private IIsaSlot? _slot;

        // The 74LS374 data latch, and whether anything was ever written to it.
        private byte _data;
        private bool _dataWritten;

        // The 74LS174 control latch, bits 0-4.
        private byte _control;

        // ── Constants ──

        /// <summary>
        /// The card's id in card lists.
        /// </summary>
        public const string CardId = "parallel";

        /// <summary>
        /// The name of the card's address jumper (J1).
        /// </summary>
        public const string IoJumper = "io";

        /// <summary>
        /// The interrupt line the card drives, at either address (logic p.D-34).
        /// </summary>
        public const int IrqLine = 7;

        /// <summary>
        /// The ports the card answers: eight, since A2 is not decoded (logic p.D-34).
        /// </summary>
        public const int PortCount = 8;

        /// <summary>
        /// Control latch bit 0: 1 makes -STROBE (pin 1) low.
        /// </summary>
        public const byte ControlStrobe = 0x01;

        /// <summary>
        /// Control latch bit 1: 1 makes -AUTO FEED XT (pin 14) low.
        /// </summary>
        public const byte ControlAutoFeed = 0x02;

        /// <summary>
        /// Control latch bit 2: 0 makes -INIT (pin 16) low.
        /// </summary>
        public const byte ControlInit = 0x04;

        /// <summary>
        /// Control latch bit 3: 1 makes -SLCT IN (pin 17) low.
        /// </summary>
        public const byte ControlSelectIn = 0x08;

        /// <summary>
        /// Control latch bit 4: 1 lets -ACK drive IRQ 7.
        /// </summary>
        public const byte ControlIrqEnable = 0x10;

        // The control latch's five bits (a 74LS174 with its sixth flip-flop unused).
        private const byte ControlBits = 0x1F;

        // What a bit reads when nothing drives it (see the class remarks).
        private const byte Undriven = 0xFF;

        // ── Constructors ──

        /// <summary>
        /// Builds the card with a printer on its cable, port id <c>parallel</c>.
        /// </summary>
        /// <param name="printerName">
        /// The name the host's printer window shows for the printer.
        /// </param>
        public ParallelPrinterAdapterCard(string printerName)
            : this("parallel", printerName)
        {
        }

        /// <summary>
        /// Builds the card with a printer on its cable.
        /// </summary>
        /// <param name="portId">
        /// The printer port's short id for settings and file names (for example <c>parallel1</c>).
        /// </param>
        /// <param name="printerName">
        /// The name the host's printer window shows for the printer.
        /// </param>
        public ParallelPrinterAdapterCard(string portId, string printerName)
        {
            _printer = new ParallelPrinter(portId, printerName);
            _printer.LinesChanged += OnPrinterLinesChanged;
        }

        // ── Properties ──

        /// <summary>
        /// Gets the printer on the card's cable.
        /// </summary>
        public ParallelPrinter Printer => _printer;

        /// <summary>
        /// Gets whether the card is in a slot.
        /// </summary>
        public bool Fitted => _slot != null;

        // ── Public methods ──

        /// <summary>
        /// Gets the first port a setting of the address jumper selects.
        /// </summary>
        /// <param name="settings">
        /// The card's jumper values.
        /// </param>
        /// <returns>
        /// 378h or 278h.
        /// </returns>
        public static uint BasePort(IsaJumperSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            return (uint)settings.GetNumber(IoJumper);
        }

        /// <summary>
        /// Gets the jumper settings for one address.
        /// </summary>
        /// <param name="basePort">
        /// 378h or 278h.
        /// </param>
        /// <returns>
        /// The settings.
        /// </returns>
        public static IsaJumperSettings SettingsFor(uint basePort)
        {
            IsaJumperSettings settings = IsaJumperSettings.Defaults(typeof(ParallelPrinterAdapterCard));
            settings.Set(IoJumper, basePort.ToString("X3"));
            return settings;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Eight ports from the jumper's address (A2 is not decoded) and IRQ 7.
        /// </remarks>
        public IsaResources GetResources(IsaJumperSettings settings)
        {
            uint basePort = BasePort(settings);
            return new IsaResources().AddPorts(basePort, basePort + PortCount - 1).AddIrq(IrqLine);
        }

        /// <inheritdoc/>
        public IReadOnlyList<IsaSerialPort> GetSerialPorts(IsaJumperSettings settings)
        {
            return Array.Empty<IsaSerialPort>();
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Puts the ports on the bus and the printer on its 5 us clock
        /// (<see cref="ParallelPrinter.ClockHz"/>). The card goes in with the power off, so the
        /// control latch starts cleared, which holds the printer's INIT low until the guest
        /// writes bit 2.
        /// </remarks>
        public void Install(IIsaSlot slot, IsaJumperSettings settings, IsaCardRoms roms)
        {
            if (slot == null) throw new ArgumentNullException(nameof(slot));
            uint basePort = BasePort(settings);
            _slot = slot;
            slot.MapIo(new ParallelPrinterAdapterPorts(this, basePort, "Parallel printer adapter at " + basePort.ToString("X3") + "h"));
            slot.Clock(_printer, ParallelPrinter.ClockHz, "Printer on the adapter at " + basePort.ToString("X3") + "h");
            WriteControl(0);
        }

        /// <inheritdoc/>
        public void Uninstall()
        {
            _slot = null;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The bus RESET line clears the control latch (logic p.D-34); the data latch keeps its
        /// value.
        /// </remarks>
        public void Reset()
        {
            WriteControl(0);
        }

        // ── Internal methods ──

        /// <summary>
        /// Reads a register as the CPU does.
        /// </summary>
        /// <param name="offset">
        /// The port's offset from the base, 0 to 3 (A2 is not decoded).
        /// </param>
        /// <returns>
        /// The byte read.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// Thrown when the data port is read before anything was written to it.
        /// </exception>
        internal byte Read(int offset)
        {
            switch (offset)
            {
                case 0:
                    if (!_dataWritten)
                    {
                        throw new NotSupportedException("Parallel printer adapter: not modeled yet: a read of the data port before anything was written to it."
                            + " The 74LS374 data latch has no clear (IBM PC Technical Reference p.D-34), and what it holds at power on is not in the book.");
                    }
                    return _data;
                case 1:
                    return Status(_printer.ReadLines());
                case 2:
                    return (byte)(_control | (Undriven & ~ControlBits));
                default:
                    return Undriven;
            }
        }

        /// <summary>
        /// Reads a register without changing anything and without waking the printer.
        /// </summary>
        /// <param name="offset">
        /// The port's offset from the base, 0 to 3.
        /// </param>
        /// <returns>
        /// What <see cref="Read"/> would return; FFh for a data latch never written, which a
        /// guest read refuses.
        /// </returns>
        internal byte Peek(int offset)
        {
            switch (offset)
            {
                case 0:
                    return _dataWritten ? _data : Undriven;
                case 1:
                    return Status(_printer.PeekLines());
                case 2:
                    return (byte)(_control | (Undriven & ~ControlBits));
                default:
                    return Undriven;
            }
        }

        /// <summary>
        /// Writes a register as the CPU does.
        /// </summary>
        /// <param name="offset">
        /// The port's offset from the base, 0 to 3.
        /// </param>
        /// <param name="value">
        /// The byte written.
        /// </param>
        internal void Write(int offset, byte value)
        {
            if (offset == 0)
            {
                _data = value;
                _dataWritten = true;
                _printer.SetData(value);
            }
            else if (offset == 2)
            {
                WriteControl(value);
            }
            // Offsets 1 and 3: the decoder's write outputs there are not connected (p.D-34).
        }

        // ── Private methods ──

        // The status register from the printer's lines (logic p.D-22): bit 7 BUSY inverted, bit
        // 6 the -ACK pin, bit 5 PE, bit 4 SLCT, bit 3 the -ERROR pin, bits 2-0 undriven.
        private static byte Status(ParallelPrinterLines lines)
        {
            int status = 0x07;
            if ((lines & ParallelPrinterLines.Busy) == 0) status |= 0x80;
            if ((lines & ParallelPrinterLines.Acknowledge) != 0) status |= 0x40;
            if ((lines & ParallelPrinterLines.PaperEnd) != 0) status |= 0x20;
            if ((lines & ParallelPrinterLines.Select) != 0) status |= 0x10;
            if ((lines & ParallelPrinterLines.Error) != 0) status |= 0x08;
            return (byte)status;
        }

        // Loads the control latch, drives the printer's four control lines from it and the
        // interrupt line from the IRQ enable bit and -ACK.
        private void WriteControl(byte value)
        {
            _control = (byte)(value & ControlBits);
            _printer.SetControl(
                strobe: (_control & ControlStrobe) != 0,
                autoFeed: (_control & ControlAutoFeed) != 0,
                init: (_control & ControlInit) == 0,
                selectIn: (_control & ControlSelectIn) != 0);
            UpdateInterrupt();
        }

        // +IRQ 7 = NOT -ACK while IRQ EN is set; the 74LS125 lets go of the line while it is clear.
        private void UpdateInterrupt()
        {
            IIsaSlot? slot = _slot;
            if (slot == null)
            {
                return;
            }
            bool acknowledging = (_printer.PeekLines() & ParallelPrinterLines.Acknowledge) == 0;
            slot.SetIrq(IrqLine, (_control & ControlIrqEnable) != 0 && acknowledging);
        }

        // BUSY or ACKNLG changed (inside the printer's clock or a control write).
        private void OnPrinterLinesChanged()
        {
            UpdateInterrupt();
        }
    }
}
