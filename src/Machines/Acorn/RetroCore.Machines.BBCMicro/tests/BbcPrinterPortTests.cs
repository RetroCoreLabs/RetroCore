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
using RetroCore.Chips.MOS.VIA.MOS6522;
using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// The Model B's Centronics printer port on the user VIA: what BASIC prints with the printer
    /// on (VDU 2) reaches the printer model and its outputs; CA2 strobes the byte on port A and
    /// the printer's ACK on CA1 asks for the next one; the port is listed and its settings read
    /// back as an <c>.ini</c> line.
    /// </summary>
    /// <remarks>
    /// BBC Microcomputer Advanced User Guide sections 13.10, 22.2.2 and 24.1; A Hardware Guide for
    /// the BBC Microcomputer sections 3.13 and 6.6 and link 1 in table 4.1.
    /// </remarks>
    [TestFixture]
    public class BbcPrinterPortTests
    {
        /// <summary>
        /// The real OS and BASIC: VDU 2 sends what PRINT writes to the printer as well as the
        /// screen, through the parallel port (the OS's default printer, *FX 5,1). Every
        /// character reaches the printer, which takes several bytes only if each ACK asks for the
        /// next; a raw file and one PDF get the job. Booting alone prints nothing.
        /// </summary>
        [Test]
        public void ModelB_Vdu2_PrintsThroughTheParallelPort_ToTheRawFile_AndOnePdf()
        {
            BBCMicroMachine? machine = BbcTestHarness.BootToBasic();
            if (machine == null)
            {
                return;
            }
            string folder = TempFolder();
            try
            {
                PortPrinter printer = machine.PrinterPort!.Printer;
                Assert.That(printer.GetText(), Is.Empty, "power on and the BASIC sign-on send nothing to the printer");
                PrinterPortSettings settings = new PrinterPortSettings { Port = BbcPrinterPort.PortId, Model = "text", Raw = true, Pdf = true };
                Assert.That(settings.ApplyTo(printer, folder, "bbc", PrinterModelCatalogue.FromLoadedAssemblies(), out string problem), Is.True, problem);

                BbcTestHarness.TypeLine(machine, "VDU2:PRINT \"HELLO BBC\":VDU3");
                printer.Flush();

                Assert.That(printer.GetText(), Does.Contain("HELLO BBC"));
                string raw = System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(Path.Combine(folder, "Printouts", "bbc-parallel.prn")));
                Assert.That(raw, Does.Contain("HELLO BBC"), "the raw file holds the bytes as sent: " + raw);
                string[] pdfs = Directory.GetFiles(Path.Combine(folder, "Printouts"), "*.pdf");
                Assert.That(pdfs.Length, Is.EqualTo(1));
                Assert.That(Path.GetFileName(pdfs[0]), Does.StartWith("bbc-parallel-"));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// The real B+ MOS and BASIC II: VDU 2 prints through the same user VIA port as the Model B
        /// (Service Manual October 1985, section 2, 5.7). The printer gets every character, so
        /// each ACK on CA1 asked for the next one.
        /// </summary>
        [Test]
        [Timeout(90_000)]
        public void BPlus64_Vdu2_PrintsThroughTheParallelPort()
        {
            AssertBasicPrintReachesPrinter(new BbcModelBPlus64Machine(), 60, "HELLO B PLUS");
        }

        /// <summary>
        /// The real Master MOS 3.20 and BASIC IV: *FX 5,1 picks the parallel printer (Reference
        /// Manual Part 1, OSBYTE 5) and VDU 2 prints through port A of the user VIA (F.4 and the
        /// circuit diagram, sheet 2). The printer gets every character.
        /// </summary>
        [Test]
        [Timeout(120_000)]
        public void Master128_Vdu2_PrintsThroughTheParallelPort()
        {
            AssertBasicPrintReachesPrinter(new BbcMaster128Machine(), 500, "HELLO MASTER");
        }

        /// <summary>
        /// In handshake mode (PCR CA2 bits = 100) a write to port A takes CA2 low: the printer
        /// gets the byte just written, not the one before, and its ACK sets the CA1 interrupt
        /// flag and takes CA2 high again (Advanced User Guide 22.2.2: the "data taken" signal
        /// "sets the interrupt flag and clears the 'data ready' output").
        /// </summary>
        [Test]
        public void APortAWrite_StrobesTheNewByte_AndTheAckSetsCa1()
        {
            MOS6522VIA via = new MOS6522VIA("UserVIA");
            via.SetAddressRange(0xFE60, 0xFE7F);
            // Listen to CA2 before the printer does, so the list is in the order the pin moved:
            // the printer's ACK takes CA2 high from inside the event that took it low.
            List<bool> ca2 = new List<bool>();
            via.OnCa2Output += high => ca2.Add(high);
            BbcPrinterPort port = new BbcPrinterPort(via);
            RawCapture capture = new RawCapture();
            port.Printer.AddOutput(capture);

            via.WriteByte(0xFE63, 0xFF);   // DDRA: all outputs
            via.WriteByte(0xFE6C, 0x08);   // PCR: CA2 handshake output, CA1 falling edge
            via.WriteByte(0xFE61, 0x41);
            via.WriteByte(0xFE61, 0x41);
            via.WriteByte(0xFE61, 0x42);
            port.Printer.Flush();

            Assert.That(capture.Bytes, Is.EqualTo(new byte[] { 0x41, 0x41, 0x42 }), "each write is one byte, the same letter twice too");
            Assert.That(via.ReadByte(0xFE6D) & 0x02, Is.EqualTo(0x02), "the ACK set the CA1 interrupt flag");
            Assert.That(ca2[ca2.Count - 1], Is.True, "the ACK took CA2 high again");
        }

        /// <summary>
        /// The Model B, both B+ and the Master list one parallel port; settings applied to it are kept and written back
        /// as the same <c>.ini</c> line. The Model A, with no user VIA, lists none.
        /// </summary>
        [Test]
        public void ModelB_BPlus_Master_ListOneParallelPort_ModelA_None()
        {
            BBCMicroMachine modelA = new BBCMicroMachine("a");
            Assert.That(modelA.PrinterPorts, Is.Empty);
            Assert.That(modelA.PrinterPort, Is.Null);

            BBCMicroMachine machine = new BBCMicroMachine("b");
            IReadOnlyList<PortPrinter> ports = machine.PrinterPorts;
            Assert.That(ports.Count, Is.EqualTo(1));
            Assert.That(ports[0].PortId, Is.EqualTo("parallel"));
            Assert.That(ports[0].Connection, Is.EqualTo(PrinterConnection.Parallel));
            Assert.That(machine.Printers[0], Is.SameAs(ports[0]));
            Assert.That(new BbcModelBPlus64Machine().PrinterPorts.Count, Is.EqualTo(1), "the B+ 64K has the port");
            Assert.That(new BbcModelBPlus128Machine().PrinterPorts.Count, Is.EqualTo(1), "the B+ 128K has the port");
            BbcMaster128Machine master = new BbcMaster128Machine();
            Assert.That(master.PrinterPorts.Count, Is.EqualTo(1), "the Master has the port");
            Assert.That(master.PrinterPorts[0].PortId, Is.EqualTo("parallel"));

            PrinterModelCatalogue catalogue = PrinterModelCatalogue.FromLoadedAssemblies();
            Assert.That(PrinterPortSettings.TryParse("model=fx80 raw=on pdf=off", PrinterPortSettings.FromPrinter(ports[0], catalogue),
                out PrinterPortSettings settings, out string error), Is.True, error);
            List<string> problems = new List<string>();
            PrinterPortSettings.ApplyAll(machine, new List<PrinterPortSettings> { settings }, Path.GetTempPath(), "bbc", catalogue, problems);
            Assert.That(problems, Is.Empty);
            Assert.That(ports[0].Model, Is.InstanceOf<EpsonFx80Printer>());
            Assert.That(PrinterPortSettings.FromPrinter(ports[0], catalogue).ToIniLine(),
                Is.EqualTo("machine.print.setup parallel model=fx80 raw=on pdf=off"));
        }

        // Boots the machine to the BASIC prompt with its real ROMs (the test is ignored without
        // them), sets caps lock, picks the parallel printer with *FX 5,1 and prints a line with the printer on.
        private static void AssertBasicPrintReachesPrinter(BBCMicroMachine machine, int bootFrames, string text)
        {
            if (machine.HasMissingRequiredRoms)
            {
                Assert.Ignore(machine.Config.Variant + " ROMs not present in the ROMs/ folder.");
                return;
            }
            machine.Reset();
            for (int frame = 0; frame < bootFrames; frame++)
            {
                machine.Run(40_000);
            }
            PortPrinter printer = machine.PrinterPort!.Printer;
            RawCapture capture = new RawCapture();
            printer.AddOutput(capture);
            Assert.That(printer.GetText(), Is.Empty, "power on and the sign-on send nothing to the printer");

            // OSBYTE 202 = 32 engages caps lock (bit 4 clear) and frees shift lock (bit 5 set),
            // Master Reference Manual Part 1, OSBYTE 202: the Master's factory CMOS here starts
            // with no lock, and BASIC takes its keywords in capitals only. OS commands take any
            // case, so this line works in either state.
            BbcTestHarness.TypeLine(machine, "*FX202,32");
            BbcTestHarness.TypeLine(machine, "*FX5,1");
            BbcTestHarness.TypeLine(machine, "VDU2:PRINT \"" + text + "\":VDU3");
            printer.Flush();

            Assert.That(printer.GetText(), Does.Contain(text), DescribeUserVia(machine));
            string raw = System.Text.Encoding.ASCII.GetString(capture.Bytes.ToArray());
            Assert.That(raw, Does.Contain(text), "the bytes as sent: " + raw);
        }

        // The user VIA's printer registers and the screen, for a failure message.
        private static string DescribeUserVia(BBCMicroMachine machine)
        {
            MOS6522VIA via = machine.UserVia;
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append("DDRA=").Append(via.PortADirection.ToString("X2"));
            sb.Append(" ORA=").Append(via.PortAOutputRegister.ToString("X2"));
            sb.Append(" PCR=").Append(via.ReadByte(0xFE6C).ToString("X2"));
            sb.Append(" IFR=").Append(via.ReadByte(0xFE6D).ToString("X2"));
            sb.Append(" IER=").Append(via.ReadByte(0xFE6E).ToString("X2"));
            sb.AppendLine();
            BbcMasterMemory? master = machine.MasterMemory;
            for (uint addr = 0x7C00; addr < 0x7FE8; addr++)
            {
                byte code = (byte)((master != null ? master.ReadDisplayByte(addr) : machine.Bus.ReadMemory(addr)) & 0x7F);
                sb.Append(code >= 0x20 ? (char)code : ' ');
                if (((addr - 0x7C00) % 40) == 39)
                {
                    sb.AppendLine();
                }
            }
            return sb.ToString();
        }

        private static string TempFolder()
        {
            string folder = Path.Combine(Path.GetTempPath(), "RetroCore.BBC.PrinterTests", Guid.NewGuid().ToString("N"));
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
