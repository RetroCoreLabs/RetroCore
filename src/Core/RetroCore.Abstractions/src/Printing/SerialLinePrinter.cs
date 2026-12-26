//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// A serial printer at the far end of a serial line: whether it is on the line now, and the
    /// characters the line's chip finished sending, cut to the data bits the guest programmed.
    /// </summary>
    /// <remarks>
    /// <para>The machine's own wiring (which chip, which register says how many data bits, which
    /// modem inputs the printer's cable holds) stays with the line; it calls
    /// <see cref="Send"/> with each finished character and the number of data bits, and this class
    /// does the part every serial printer line shares: only the data bits reach the line (the
    /// higher bits of the byte written never leave the chip; parity and stop bits are framing, not
    /// data), and taking the printer off the line ends its print job so its outputs get all of
    /// it.</para>
    /// <para>The printer is never busy (<see cref="PortPrinter.IsReady"/>) and sends nothing back
    /// (no XON/XOFF), so a line with the printer on it receives nothing.</para>
    /// <para>Single-threaded: the machine's thread calls every member.</para>
    /// </remarks>
    public sealed class SerialLinePrinter
    {
        // ── Constructors ──

        /// <summary>
        /// Builds the printer for a serial line, with the plain text printer model until the
        /// machine's printer settings choose another.
        /// </summary>
        /// <param name="portId">
        /// The port's id for settings, the <c>machine.print.setup</c> command and file names (on
        /// a port that takes a terminal or a printer, the port's name: <c>tty0</c>, <c>ttyb</c>).
        /// </param>
        /// <param name="name">
        /// The printer's name, as the printer window shows it.
        /// </param>
        /// <param name="attached">
        /// True when the printer is on the line from the start (a line that only ever has a
        /// printer on it); false when a setting puts it there.
        /// </param>
        public SerialLinePrinter(string portId, string name, bool attached)
        {
            Printer = PortPrinter.WithTextPrinter(portId, name, PrinterConnection.Serial);
            Attached = attached;
        }

        // ── Properties ──

        /// <summary>
        /// Gets the printer: its model, its outputs and its pages. It keeps them while it is off
        /// the line.
        /// </summary>
        public PortPrinter Printer { get; }

        /// <summary>
        /// Gets a value indicating whether the printer is on the line now.
        /// </summary>
        public bool Attached { get; private set; }

        // ── Public methods ──

        /// <summary>
        /// Puts the printer on the line, or takes it off. Taking it off ends its print job in
        /// progress, so its outputs get all of it.
        /// </summary>
        /// <param name="attached">
        /// True for the printer on the line.
        /// </param>
        /// <returns>
        /// True when the printer came onto the line or left it; false when it was already so.
        /// </returns>
        public bool Attach(bool attached)
        {
            if (attached == Attached)
            {
                return false;
            }
            if (!attached)
            {
                Printer.Flush();
            }
            Attached = attached;
            return true;
        }

        /// <summary>
        /// Hands the printer a character the line's chip finished sending.
        /// </summary>
        /// <param name="value">
        /// The byte the guest wrote.
        /// </param>
        /// <param name="dataBits">
        /// The data bits the guest programmed, 5 to 8; only these reach the line.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="dataBits"/> is not 5 to 8.
        /// </exception>
        public void Send(byte value, int dataBits)
        {
            if (dataBits < 5 || dataBits > 8)
            {
                throw new ArgumentOutOfRangeException(nameof(dataBits), dataBits, "A serial character has 5 to 8 data bits.");
            }
            Printer.Receive((byte)(value & ((1 << dataBits) - 1)));
        }
    }
}
