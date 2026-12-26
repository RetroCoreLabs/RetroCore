//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Printing;
using RetroCore.Chips.Motorola.PIA.MC6821;

namespace RetroCore.Machines.Dragon.Printer
{
    /// <summary>
    /// The Dragon's Centronics printer port, and the printer on its cable.
    /// </summary>
    /// <remarks>
    /// <para>All of it is from "Inside the Dragon" (Duncan Smeed and Ian Sommerville,
    /// Addison-Wesley 1983), section 8.4.2 "Printer control", printed pages 205-206:</para>
    /// <list type="bullet">
    ///   <item><description><b>Data.</b> "Character data is output to the printer over eight
    ///   interface data lines D0-D7 which are connected to P0PDRB's peripheral data lines", PIA0
    ///   port B, the same lines that drive the keyboard columns. The keyboard scan changes them
    ///   all the time; the printer only takes them on a strobe.</description></item>
    ///   <item><description><b>Strobe.</b> "The 'printer strobe' line is connected to bit 1 of
    ///   PIA1's A-side peripheral data register (P1PDRA/PA1)", through "an inverting buffer so
    ///   that a 0 set up in PA1 results in a 1 on the actual strobe pin". To print, "that
    ///   character must be set up on the data lines and the 'printer strobe' line must be taken
    ///   from HI to LO and then back to HI". The printer takes the byte when the strobe pin goes
    ///   back to HI, which is PA1 going from 1 to 0.</description></item>
    ///   <item><description><b>Busy.</b> "The 'printer busy' line is connected to bit 0 of PIA1's
    ///   B-side peripheral data register (P1PDRB/PB0)"; it "is HI when the printer cannot accept a
    ///   character". Our printer is always ready (<see cref="PortPrinter.IsReady"/>), so the line
    ///   is LO, which is what PB0 reads: the PIA model's port B input pins read low and nothing
    ///   drives them.</description></item>
    ///   <item><description><b>Acknowledge.</b> On PIA1's CA1, "not actually used by the Dragon's
    ///   I/O system"; the printer does not pulse it.</description></item>
    /// </list>
    /// <para>The pins are the PIA's: a port B bit set as an input in its data direction register
    /// floats high, as the PIA model's pin level does (data AND direction, OR NOT
    /// direction).</para>
    /// <para><b>From reset.</b> PA1 floats high while it is an input, which puts the strobe pin
    /// LO from reset until the ROM makes PA1 an output written 0. What a printer does with a
    /// strobe held LO from power on is not in the book, so only a strobe pulse this port saw
    /// start (PA1 written from 0 to 1) prints a byte; the one held from reset does not
    /// (BUGS.md).</para>
    /// <para>Single-threaded: the machine's thread calls every member.</para>
    /// </remarks>
    public sealed class DragonPrinterPort
    {
        // ── Fields ──

        private readonly MC6821PIA _pia0;
        private readonly MC6821PIA _pia1;

        // The data lines, the strobe and the printer behind them (the shared Centronics code). The
        // strobe is active while PA1 is 1 (the inverting buffer puts the pin LO); from reset PA1
        // floats high, so the strobe is active and D0-D7 read 0xFF. The printer takes the byte
        // when the strobe ends, and only for a pulse this port saw start.
        private readonly CentronicsPort _port;

        // ── Constants ──

        /// <summary>
        /// The port's id for settings, the <c>machine.print.setup</c> command and file names.
        /// </summary>
        public const string PortId = "parallel";

        // ── Constructors ──

        /// <summary>
        /// Puts a printer on the Dragon's printer port, with the plain text printer model until
        /// the machine's printer settings choose another.
        /// </summary>
        /// <param name="pia0">
        /// PIA0, whose port B drives the data lines.
        /// </param>
        /// <param name="pia1">
        /// PIA1, whose PA1 drives the strobe.
        /// </param>
        public DragonPrinterPort(MC6821PIA pia0, MC6821PIA pia1)
        {
            _pia0 = pia0;
            _pia1 = pia1;
            _port = new CentronicsPort(PortId, "Printer port (Centronics)", CentronicsStrobeEdge.End,
                strobeActiveFromReset: true, dataFromReset: 0xFF);
            _pia0.OnPortWrite += OnPia0Write;
            _pia1.OnPortWrite += OnPia1Write;
        }

        // ── Properties ──

        /// <summary>
        /// Gets the printer on the cable: its model, its outputs and its pages.
        /// </summary>
        public PortPrinter Printer => _port.Printer;

        // ── Public methods ──

        /// <summary>
        /// Power-on reset: the PIAs come up with every pin an input, so D0-D7 and PA1 float high;
        /// the print job in progress ends, so its outputs get all of it.
        /// </summary>
        public void Reset()
        {
            _port.Reset();
        }

        // ── Private methods ──

        // A write to PIA0's port B or its data direction register: the value is the output bits
        // (data AND direction); the input bits float high. Machine-specific: the Dragon shares
        // these lines with the keyboard columns.
        private void OnPia0Write(PortType port, byte value)
        {
            if (port == PortType.PORT_B)
            {
                _port.Data = (byte)(value | ~_pia0.GetDataDirection(PortType.PORT_B));
            }
        }

        // A write to PIA1's port A: PA1 from 0 to 1 starts a strobe pulse (the pin to LO); PA1
        // from 1 to 0 ends it (the pin back to HI), and the printer takes the byte on D0-D7.
        // Machine-specific: PA1 through an inverting buffer is the Dragon's strobe wiring.
        private void OnPia1Write(PortType port, byte value)
        {
            if (port != PortType.PORT_A)
            {
                return;
            }
            // An input pin floats high (port A has pull-ups), like an output written 1.
            bool pa1 = ((value | ~_pia1.GetDataDirection(PortType.PORT_A)) & 0x02) != 0;
            _port.SetStrobe(pa1);
        }
    }
}
