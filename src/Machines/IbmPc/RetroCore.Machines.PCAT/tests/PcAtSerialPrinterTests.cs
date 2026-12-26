//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Printing;
using RetroCore.Abstractions.Scheduling;
using NUnit.Framework;
using RetroCore.Devices.Isa;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// A serial printer on a PC/AT serial port (<c>--ttyN=printer</c>): what the guest sends
    /// through the port's NS16450 reaches the printer model and its outputs, with the data bits
    /// the guest programmed; the machine lists the printer as a serial port and its settings read
    /// back as an <c>.ini</c> line.
    /// </summary>
    /// <remarks>
    /// The NS16450's line control register: bits 0 and 1 select 5 to 8 data bits (PC16550D data
    /// sheet, page 20). The printer's outputs on the cable (HP LaserJet series II Technical
    /// Reference 33440-90905, Table B-2): RTS (pin 4) high when powered on, DTR (pin 20) high when
    /// ready for data.
    /// </remarks>
    [TestFixture]
    public class PcAtSerialPrinterTests
    {
        private const ushort Thr = 0x3F8;
        private const ushort Lcr = 0x3FB;
        private const ushort Msr = 0x3FE;

        /// <summary>
        /// The guest writes a page to COM1 at 9600 baud, 8N1: every byte reaches the printer
        /// model and a raw file, the form feed ends the job into one PDF, and nothing goes to the
        /// port's terminal tab.
        /// </summary>
        [Test]
        public void GuestWrites_ReachThePrinter_TheRawFile_AndOnePdf()
        {
            string folder = TempFolder();
            using PcAt286Machine machine = new PcAt286Machine();
            try
            {
                machine.ConfigureFromArgs(new[] { "--tty0=printer" });
                PcSerialLine line = machine.SerialLine(0);
                List<byte> toTerminal = new List<byte>();
                line.Console.OnByteOutput += b => toTerminal.Add(b);
                PrinterPortSettings settings = new PrinterPortSettings { Port = "tty0", Model = "text", Raw = true, Pdf = true };
                Assert.That(settings.ApplyTo(line.Printer, folder, "pcat", PrinterModelCatalogue.FromLoadedAssemblies(), out string problem), Is.True, problem);

                Program(machine, 0x03);
                Send(machine, line, "HELLO COM1\r\nLINE TWO\r\n\f");

                Assert.That(line.Printer.GetText(), Does.Contain("HELLO COM1"));
                Assert.That(line.Printer.GetText(), Does.Contain("LINE TWO"));
                Assert.That(toTerminal, Is.Empty, "the printer, not the terminal tab, is on the line");

                string raw = System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(Path.Combine(folder, "Printouts", "pcat-tty0.prn")));
                Assert.That(raw, Is.EqualTo("HELLO COM1\r\nLINE TWO\r\n\f"));
                string[] pdfs = Directory.GetFiles(Path.Combine(folder, "Printouts"), "*.pdf");
                Assert.That(pdfs.Length, Is.EqualTo(1), "the form feed ended one job: one PDF");
                Assert.That(Path.GetFileName(pdfs[0]), Does.StartWith("pcat-tty0-"));
                byte[] pdf = File.ReadAllBytes(pdfs[0]);
                Assert.That(System.Text.Encoding.ASCII.GetString(pdf, 0, 5), Is.EqualTo("%PDF-"));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// With 7 data bits (LCR bits 0-1 = 10) bit 7 of the byte written never reaches the line,
        /// so the printer gets 41h for C1h; with 8 data bits it gets C1h.
        /// </summary>
        [Test]
        public void SevenDataBits_DropBitSeven_EightKeepIt()
        {
            using PcAt286Machine machine = new PcAt286Machine();
            machine.ConfigureFromArgs(new[] { "--tty0=printer" });
            PcSerialLine line = machine.SerialLine(0);
            RawCapture capture = new RawCapture();
            line.Printer.AddOutput(capture);

            Program(machine, 0x02);
            Send(machine, line, "Á");
            Program(machine, 0x03);
            Send(machine, line, "Á");
            line.Printer.Flush();

            Assert.That(capture.Bytes, Is.EqualTo(new byte[] { 0x41, 0xC1 }));
        }

        /// <summary>
        /// The printer holds CTS, DSR and DCD active through its cable (MSR bits 4, 5 and 7) and
        /// rings nothing (bit 6), so a guest that waits for them before sending goes on.
        /// </summary>
        [Test]
        public void ThePrinter_HoldsCtsDsrAndDcd()
        {
            using PcAt286Machine machine = new PcAt286Machine();
            machine.ConfigureFromArgs(new[] { "--tty0=printer" });
            Assert.That(machine.Bus.ReadIO(Msr) & 0xF0, Is.EqualTo(0xB0));
        }

        /// <summary>
        /// A port set to printer is listed after the parallel card's printer, as a serial port
        /// with only the models a serial cable can carry; its settings read back as the same
        /// <c>.ini</c> line. Setting the port back to terminal takes it off the list and tells an
        /// open printer window.
        /// </summary>
        [Test]
        public void APrinterPort_IsListed_ItsSettingsReadBack_AndItLeavesTheList()
        {
            using PcAt286Machine machine = new PcAt286Machine();
            int changes = 0;
            machine.PrintersChanged += () => changes++;
            Assert.That(machine.PrinterPorts.Count, Is.EqualTo(1), "only the parallel card's printer");

            machine.ConfigureFromArgs(new[] { "--tty0=printer" });
            IReadOnlyList<PortPrinter> ports = machine.PrinterPorts;
            Assert.That(changes, Is.EqualTo(1));
            Assert.That(ports.Count, Is.EqualTo(2));
            Assert.That(ports[0].PortId, Is.EqualTo("parallel1"));
            Assert.That(ports[1].PortId, Is.EqualTo("tty0"));
            Assert.That(ports[1].Connection, Is.EqualTo(PrinterConnection.Serial));
            Assert.That(ports[1].Name, Is.EqualTo("Serial printer on COM1"));
            Assert.That(machine.Printers[1], Is.SameAs(ports[1]));

            PrinterModelCatalogue catalogue = PrinterModelCatalogue.FromLoadedAssemblies();
            Assert.That(PrinterPortSettings.TryParse("model=laserjet2 raw=on pdf=off", PrinterPortSettings.FromPrinter(ports[1], catalogue),
                out PrinterPortSettings settings, out string error), Is.True, error);
            settings.Port = "tty0";
            List<string> problems = new List<string>();
            PrinterPortSettings.ApplyAll(machine, new List<PrinterPortSettings> { settings }, Path.GetTempPath(), "pcat", catalogue, problems);
            Assert.That(problems, Is.Empty);
            Assert.That(PrinterPortSettings.FromPrinter(ports[1], catalogue).ToIniLine(),
                Is.EqualTo("machine.print.setup tty0 model=laserjet2 raw=on pdf=off"));

            machine.ConfigureFromArgs(new[] { "--tty0=terminal" });
            Assert.That(changes, Is.EqualTo(2));
            Assert.That(machine.PrinterPorts.Count, Is.EqualTo(1));
        }

        // COM1 at 9600 baud (divisor 12 from 1.8432 MHz) with the given LCR word length bits.
        private static void Program(PcAtMachineBase machine, byte wordLength)
        {
            machine.Bus.WriteIO(Lcr, 0x80);
            machine.Bus.WriteIO(Thr, 12);
            machine.Bus.WriteIO(Thr + 1, 0);
            machine.Bus.WriteIO(Lcr, wordLength);
        }

        // Writes each byte when the transmit holding register is empty (LSR bit 5), as a polling
        // driver does, then lets the last character finish.
        private static void Send(PcAtMachineBase machine, PcSerialLine line, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                int guard = 0;
                while ((machine.Bus.ReadIO(0x3FD) & 0x20) == 0)
                {
                    Clock(line, 1);
                    guard++;
                    Assert.That(guard, Is.LessThan(10_000), "THR never emptied");
                }
                machine.Bus.WriteIO(Thr, (byte)text[i]);
            }
            Clock(line, (int)(2 * line.Uart.CharacterBitClocks) + 24);
        }

        private static void Clock(PcSerialLine line, int times)
        {
            SchedulerTick tick = default;
            for (int i = 0; i < times; i++)
            {
                line.Clock(in tick);
            }
        }

        private static string TempFolder()
        {
            string folder = Path.Combine(Path.GetTempPath(), "RetroCore.PCAT.SerialPrinterTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            return folder;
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
