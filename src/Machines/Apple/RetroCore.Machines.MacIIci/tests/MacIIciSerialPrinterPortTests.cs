//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Printing;
using RetroCore.Adapters.Console.Zilog;
using RetroCore.Chips.Zilog.SCC.Z8530;
using NUnit.Framework;

namespace RetroCore.Machines.MacIIci.Tests
{
    /// <summary>
    /// The serial printer on the Macintosh IIci's SCC ports: the modem port (channel A) and the
    /// printer port (channel B). The printer holds CTS (HSKi) and leaves DCD (GPi) alone (Guide
    /// to the Macintosh Family Hardware, 2nd ed., chapter 10, pages 360-362).
    /// </summary>
    /// <remarks>
    /// The IIci's SCC: address bit 1 picks the channel (1 = A), bit 2 the data port, so channel
    /// B control is 0 and channel B data 4 in the chip's own address bits.
    /// </remarks>
    [TestFixture]
    public class MacIIciSerialPrinterPortTests
    {
        private const uint ChBControl = 0;
        private const uint ChBData = 4;

        /// <summary>
        /// With the printer port set to <c>printer</c>, the bytes channel B sends reach the
        /// printer; CTS B is held active and DCD B is not touched.
        /// </summary>
        [Test]
        public void PrinterPort_ChannelBBytes_ReachThePrinter_AndOnlyCtsIsDriven()
        {
            MacIIciMachine machine = new MacIIciMachine();
            Z8530SCC scc = machine.Scc;
            bool dcdBefore = scc.DCD_B;
            PortPrinter printer = machine.SerialPorts.PrinterPort.Printer;

            Send(scc, "OFF");
            Assert.That(printer.GetText(), Is.Empty, "set to terminal: nothing reaches the printer");

            machine.ConfigureFromArgs(new[] { "--printer-port=printer" });
            Assert.That(scc.CTS_B, Is.True, "the printer's DTR reaches CTS through HSKi");
            Assert.That(scc.DCD_B, Is.EqualTo(dcdBefore), "GPi (DCD) is not driven by the printer");
            Send(scc, "IICI\r\n");
            printer.Flush();
            Assert.That(printer.GetText(), Does.Contain("IICI"));
            Assert.That(printer.GetText(), Does.Not.Contain("OFF"));
        }

        /// <summary>
        /// The IIci lists a printer for each port set to <c>printer</c>, port ids
        /// <c>modem-port</c> and <c>printer-port</c>, on a serial cable.
        /// </summary>
        [Test]
        public void ListsThePortsSetToPrinter()
        {
            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.PrinterPorts, Is.Empty, "both ports are terminals until set");

            machine.ConfigureFromArgs(new[] { "--printer-port=printer" });
            IReadOnlyList<PortPrinter> ports = machine.PrinterPorts;
            Assert.That(ports.Count, Is.EqualTo(1));
            Assert.That(ports[0].PortId, Is.EqualTo(MacSccSerialPorts.PrinterPortName));
            Assert.That(ports[0].Connection, Is.EqualTo(PrinterConnection.Serial));
            Assert.That(machine.Printers[0], Is.SameAs(ports[0]));

            machine.ConfigureFromArgs(new[] { "--modem-port=printer" });
            Assert.That(machine.PrinterPorts.Count, Is.EqualTo(2));
            Assert.That(machine.PrinterPorts[0].PortId, Is.EqualTo(MacSccSerialPorts.ModemPortName));
        }

        // Eight data bits, transmitter on (WR5), then each byte to channel B's data port.
        private static void Send(Z8530SCC scc, string text)
        {
            scc.WriteByte(ChBControl, 5);
            scc.WriteByte(ChBControl, 0x68);
            for (int i = 0; i < text.Length; i++)
            {
                scc.WriteByte(ChBData, (byte)text[i]);
            }
        }
    }
}
