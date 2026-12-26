//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Printing;
using RetroCore.Chips.Motorola.ACIA.MC6850;

namespace RetroCore.Machines.TdvFamily
{
    /// <summary>
    /// The terminal's printer line: the printer ACIA (an MC6850 at I/O 0x18-0x19) and the serial
    /// printer on the printer connector, E2.
    /// </summary>
    /// <remarks>
    /// <para><b>The connector.</b> TDV 2200 Hardware Manual (Tandberg Data, scanned copy), section
    /// 4.2 "Printer connector (E2)": a 9-pin Delta connector with protective ground, signal ground,
    /// "Transmit to printer TXPR" (pins 7 and 2, the second inverted) and "Receive from printer
    /// RXPR" (pins 9 and 4). There is no handshake wire: no busy, no ready, no DTR. The printer
    /// interface takes a V.24 or a current loop adapter (TDV 2215 Functional Specifications,
    /// Tandberg Data publ. 5176, part 385604, revision 4, February 1983, ordering list: "Current
    /// loop adapter on the printer interface 961145", "V.24 adapter on the printer interface
    /// 961120"); either way the line carries the same characters.</para>
    /// <para><b>The handshake.</b> Functional Specifications section 4.3.13, Printer Handshake
    /// Switch: with OFF "data is transmitted to the printer at the rate given by the speed setting
    /// of the terminal"; with XON/XOFF "data transmission to the printer will stop when an XOFF
    /// has been received from the printer and resume after an XON". So the only wire back from
    /// the printer is RXPR. With OFF the firmware also reads the level of that wire as a busy
    /// line, RXPR1 in status port bit 0 (see <see cref="TdvControlPorts.Rxpr1"/>): it sends only
    /// while the printer is not busy, and a printer busy for too long is the error "Time-out when
    /// using busy printer" (section 6.5.3). The line gives RXPR1 the printer's state
    /// (<see cref="PortPrinter.IsReady"/>). Our printer is never busy (IsReady is always true), so
    /// it never sends XOFF, RXPR1 reads ready and the receive side of the ACIA stays quiet; with
    /// either setting every byte the firmware sends is printed.</para>
    /// <para><b>The characters.</b> Section 4.3.14, Printer Code Format Switch: 7EVEN, 7ODD,
    /// 8NONE, 8EVEN or 8ODD (default 7EVEN). The firmware programs the ACIA's word select bits to
    /// match; in a 7-bit format only the low seven bits reach the line (MC6850 data sheet, Table 1:
    /// transmit data bit 7 is "don't care" in the 7-bit plus parity modes), so the printer gets the
    /// byte with bit 7 cleared. The parity bit and the stop bits are framing, not data.</para>
    /// <para><b>Speed.</b> Section 4.3.15, Printer Speed Switch: 50 to 19200 baud, made by
    /// counter 2 of the 8253 clocking the ACIA. The ACIA's transmitter runs on that clock
    /// (<see cref="MC6850ACIA.ClockedTransmit"/>), so each byte reaches the printer one character
    /// time after the firmware hands it over, at the printer speed the setup chose.</para>
    /// <para>Single-threaded: the machine's thread calls every member.</para>
    /// </remarks>
    public sealed class TdvPrinterLine
    {
        // ── Fields ──

        private readonly MC6850ACIA _acia;
        private readonly TdvControlPorts _ports;

        // The printer at the far end of the line (the shared serial printer code), always on it:
        // the connector has no other use.
        private readonly SerialLinePrinter _line;

        // ── Constants ──

        /// <summary>
        /// The port's id for settings, the <c>machine.print.setup</c> command and file names.
        /// </summary>
        public const string PortId = "printer";

        // ── Constructors ──

        /// <summary>
        /// Puts a printer on the printer ACIA's line, with the plain text printer model until the
        /// machine's printer settings choose another.
        /// </summary>
        /// <param name="acia">
        /// The printer ACIA.
        /// </param>
        /// <param name="ports">
        /// The status port, whose RXPR1 input is the printer's receive line.
        /// </param>
        public TdvPrinterLine(MC6850ACIA acia, TdvControlPorts ports)
        {
            _acia = acia;
            _ports = ports;
            _line = new SerialLinePrinter(PortId, "Printer line (connector E2)", attached: true);
            _acia.OnTransmitData += OnTransmitData;
            _ports.SetPrinterBusy(!Printer.IsReady);
        }

        // ── Properties ──

        /// <summary>
        /// Gets the printer on the line: its model, its outputs and its pages.
        /// </summary>
        public PortPrinter Printer => _line.Printer;

        // ── Public methods ──

        /// <summary>
        /// Power-on reset of the terminal: the print job in progress ends, so its outputs get all of
        /// it. The pages already printed stay in the printer window.
        /// </summary>
        public void Reset()
        {
            Printer.Flush();
            _ports.SetPrinterBusy(!Printer.IsReady);
        }

        // ── Private methods ──

        // A character the firmware wrote to the ACIA's transmit data register: on the line it
        // carries as many data bits as the word select bits say. Machine-specific: the MC6850's
        // word select bits give 7 or 8.
        private void OnTransmitData(byte value)
        {
            _line.Send(value, _acia.DataBits);
            _ports.SetPrinterBusy(!Printer.IsReady);
        }
    }
}
