//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Printing;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// The printer line (connector E2): what the real firmware sends to the printer ACIA reaches the
    /// printer model and its outputs, the 7-bit code formats drop bit 7 on the line, and the port's
    /// settings are kept and read back as an <c>.ini</c> line.
    /// </summary>
    /// <remarks>
    /// Relay printing is TDV 2215 Functional Specifications (Tandberg Data publ. 5176, rev. 4,
    /// February 1983) section 7.4.2: after MC(5), <c>CSI 5 i</c>, "all data received from the line
    /// will be transferred directly to the printer without affecting the screen contents", until
    /// MC(4), <c>CSI 4 i</c>. Section 7.4 allows it with the Printer Mode switch at REMOTE or
    /// LOCAL/REMOTE; the factory setting is LOC/REM (section 5 default list). The factory setup
    /// has Extended Control off, so the host first sends ESC Q (Functional Specifications section
    /// 8 note: "the ESC Q command is available to turn the EC switch on").
    /// </remarks>
    [TestFixture]
    public class Tdv2215PrinterLineTests
    {
        private const string Esc = "\u001B";
        private const string Csi = "\u001B[";

        private static void Send(TDV2215Machine machine, string text)
        {
            IMachineConsole line = ((IConsoleHost)machine).PrimaryConsole;
            for (int i = 0; i < text.Length; i++)
            {
                line.TryWriteByte((byte)text[i]);
                machine.Run(20_000);
            }
            machine.Run(500_000);
        }

        private static TDV2215Machine Booted()
        {
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory();
            machine.Reset();
            machine.Run(3_000_000);
            return machine;
        }

        private static string TempFolder()
        {
            string folder = Path.Combine(Path.GetTempPath(), "RetroCore.TDV2215.PrinterTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            return folder;
        }

        /// <summary>
        /// Relay printing from the host: the text between MC(5) and MC(4) goes out of the printer
        /// ACIA, reaches the plain text printer, a raw file gets the exact bytes, and the form feed
        /// ends the job into one PDF file. The screen does not show the relayed text.
        /// </summary>
        [Test]
        public void RelayPrinting_FromTheHost_ReachesThePrinter_TheRawFile_AndOnePdf()
        {
            string folder = TempFolder();
            try
            {
                TDV2215Machine machine = Booted();
                PortPrinter printer = machine.PrinterLine.Printer;
                PrinterPortSettings settings = new PrinterPortSettings { Port = TdvPrinterLine.PortId, Model = "text", Raw = true, Pdf = true };
                Assert.That(settings.ApplyTo(printer, folder, "tdv2215", PrinterModelCatalogue.FromLoadedAssemblies(), out string problem), Is.True, problem);

                Send(machine, Esc + "Q" + Csi + "5i" + "HELLO PRINTER\r\nLINE TWO\r\n\f" + Csi + "4i");
                // The printer line runs at the factory printer speed, 1200 baud (section 4.3.15): about
                // 9 ms a character, slower than the host line feeds the terminal, so the terminal keeps
                // the rest in its buffer and sends it on. Five million instructions is over a second.
                machine.Run(5_000_000);
                machine.PollPrinters();

                Assert.That(printer.GetText(), Does.Contain("HELLO PRINTER"), "the relayed text reached the printer model");
                Assert.That(printer.GetText(), Does.Contain("LINE TWO"));
                for (int row = 0; row < 25; row++)
                {
                    Assert.That(machine.Display.GetRowText(row), Does.Not.Contain("HELLO PRINTER"), "relay printing does not touch the screen (section 7.4.2)");
                }

                byte[] raw = File.ReadAllBytes(Path.Combine(folder, "Printouts", "tdv2215-printer.prn"));
                string rawText = System.Text.Encoding.ASCII.GetString(raw);
                Assert.That(rawText, Does.Contain("HELLO PRINTER\r\nLINE TWO\r\n\f"), "the raw file holds the bytes as sent: " + rawText);

                string[] pdfs = Directory.GetFiles(Path.Combine(folder, "Printouts"), "*.pdf");
                Assert.That(pdfs.Length, Is.EqualTo(1), "the form feed ended one job: one PDF");
                Assert.That(Path.GetFileName(pdfs[0]), Does.StartWith("tdv2215-printer-"));
                byte[] pdf = File.ReadAllBytes(pdfs[0]);
                Assert.That(System.Text.Encoding.ASCII.GetString(pdf, 0, 5), Is.EqualTo("%PDF-"));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// With the Printer Handshake switch OFF (factory setting) the firmware sends to the printer
        /// only while RXPR1 (status port bit 0) says the printer is not busy (ROM 0x04C7): held
        /// busy, nothing reaches the printer; released, the waiting text goes out (ROM 0x05CB).
        /// </summary>
        [Test]
        public void ABusyPrinter_HoldsTheText_UntilItIsReadyAgain()
        {
            TDV2215Machine machine = Booted();
            PortPrinter printer = machine.PrinterLine.Printer;
            machine.Ports.SetPrinterBusy(true);
            Send(machine, Esc + "Q" + Csi + "5i" + "WAITING\r\n" + Csi + "4i");
            Assert.That(printer.GetText(), Is.Empty, "nothing goes to a busy printer");

            machine.Ports.SetPrinterBusy(false);
            machine.Run(500_000);
            Assert.That(printer.GetText(), Does.Contain("WAITING"), "the text goes out once the printer is ready");
        }
        /// <summary>
        /// MC6850 word select: in a 7-bit format (CR4 = 0) bit 7 of the transmit data is "don't care"
        /// and never reaches the line (data sheet Table 1), so the printer gets 0x41 for a written
        /// 0xC1; in an 8-bit format (CR4 = 1) it gets the byte whole.
        /// </summary>
        [Test]
        public void SevenBitFormats_DropBitSeven_EightBitFormats_KeepIt()
        {
            TDV2215Machine machine = TestMachine.New();
            PortPrinter printer = machine.PrinterLine.Printer;
            RawCapture capture = new RawCapture();
            printer.AddOutput(capture);

            // Master reset, then 7 bits + even parity + 2 stop bits (CR4-CR2 = 000), divide by 1:
            // one bit time per TxCLK edge, 11 bit times a character, one more to load it.
            machine.PrinterAcia.WriteByte(0x18, 0x03);
            machine.PrinterAcia.WriteByte(0x18, 0x00);
            machine.PrinterAcia.WriteByte(0x19, 0xC1);
            Clock(machine, 12);
            // 8 bits + 1 stop bit (CR4-CR2 = 101): 10 bit times.
            machine.PrinterAcia.WriteByte(0x18, 0x14);
            machine.PrinterAcia.WriteByte(0x19, 0xC1);
            Clock(machine, 11);
            printer.Flush();

            Assert.That(capture.Bytes, Is.EqualTo(new byte[] { 0x41, 0xC1 }));
        }

        /// <summary>
        /// The machine lists the printer line as its one printer port, a serial cable, so only
        /// models that can be on a serial cable are offered; settings applied to it are kept and
        /// written back as the same <c>.ini</c> line.
        /// </summary>
        [Test]
        public void ThePrinterLine_IsOneSerialPort_AndItsSettingsReadBack()
        {
            TDV2215Machine machine = TestMachine.New();
            IReadOnlyList<PortPrinter> ports = ((IPrinterPortMachine)machine).PrinterPorts;
            Assert.That(ports.Count, Is.EqualTo(1));
            Assert.That(ports[0].PortId, Is.EqualTo("printer"));
            Assert.That(ports[0].Connection, Is.EqualTo(PrinterConnection.Serial));
            Assert.That(((IPrinterMachine)machine).Printers[0], Is.SameAs(ports[0]));

            PrinterModelCatalogue catalogue = PrinterModelCatalogue.FromLoadedAssemblies();
            Assert.That(PrinterPortSettings.TryParse("model=fx80 raw=off pdf=\"My printouts\"", PrinterPortSettings.FromPrinter(ports[0], catalogue),
                out PrinterPortSettings settings, out string error), Is.True, error);
            List<string> problems = new List<string>();
            PrinterPortSettings.ApplyAll(machine, new List<PrinterPortSettings> { settings }, Path.GetTempPath(), "tdv2215", catalogue, problems);
            Assert.That(problems, Is.Empty);
            Assert.That(ports[0].Model, Is.InstanceOf<EpsonFx80Printer>());
            Assert.That(PrinterPortSettings.FromPrinter(ports[0], catalogue).ToIniLine(),
                Is.EqualTo("machine.print.setup printer model=fx80 raw=off pdf=\"My printouts\""));
        }

        // Rising edges on the printer ACIA's TxCLK, as counter 2 of the 8253 gives them.
        private static void Clock(TDV2215Machine machine, int edges)
        {
            for (int i = 0; i < edges; i++)
            {
                machine.PrinterAcia.SetExternalClock(false);
                machine.PrinterAcia.SetExternalClock(true);
            }
        }

        // An output that keeps every byte the port received.
        private sealed class RawCapture : IPrintOutput
        {
            public List<byte> Bytes { get; } = new List<byte>();

            public string Description => "capture";

            public void JobStarted(PrintJob job)
            {
            }

            public void ByteReceived(byte value)
            {
                Bytes.Add(value);
            }

            public void PageDone(PrinterPage page)
            {
            }

            public void JobDone(PrintJob job)
            {
            }
        }
    }
}
