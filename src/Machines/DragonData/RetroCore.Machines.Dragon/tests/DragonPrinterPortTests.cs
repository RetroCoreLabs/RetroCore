//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Printing;
using RetroCore.Chips.Motorola.PIA.MC6821;
using RetroCore.Machines.Dragon.Printer;
using NUnit.Framework;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// The Dragon's Centronics printer port: what BASIC prints with <c>PRINT #-2</c> reaches the
    /// printer model and its outputs; the strobe takes the byte on PIA0 port B when PA1 of PIA1
    /// goes from 1 to 0; the port is listed and its settings read back as an <c>.ini</c> line.
    /// </summary>
    /// <remarks>
    /// "Inside the Dragon" section 8.4.2, printed pages 205-206: data on PIA0 port B, strobe on
    /// PIA1 PA1 through an inverting buffer, busy on PIA1 PB0.
    /// </remarks>
    [TestFixture]
    public class DragonPrinterPortTests
    {
        /// <summary>
        /// Every test here builds a Dragon, which holds no ROM bytes of its own: fail them with the
        /// standard text when a ROM file they need is not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(Dragon32Machine));
            RetroCore.Testing.TestRoms.Require(typeof(Dragon64Machine));
        }

        private const int FrameInstructions = 17_000;

        /// <summary>
        /// BASIC on a booted Dragon 32 prints to device -2, the printer: the text reaches the
        /// printer model and a raw file, and the job ends into one PDF. Booting alone prints
        /// nothing.
        /// </summary>
        [Test]
        public void Dragon32_PrintMinusTwo_ReachesThePrinter_TheRawFile_AndOnePdf()
        {
            string folder = TempFolder();
            try
            {
                Dragon32Machine machine = new Dragon32Machine();
                machine.Cpu6809.TurboMode = true;
                PortPrinter printer = machine.PrinterPort.Printer;
                PrinterPortSettings settings = new PrinterPortSettings { Port = DragonPrinterPort.PortId, Model = "text", Raw = true, Pdf = true };
                Assert.That(settings.ApplyTo(printer, folder, "dragon32", PrinterModelCatalogue.FromLoadedAssemblies(), out string problem), Is.True, problem);
                RawCapture capture = new RawCapture();
                printer.AddOutput(capture);

                machine.ColdReset();
                RunFrames(machine, 150);
                Assert.That(capture.Bytes, Is.Empty, "power on and the BASIC sign-on send nothing to the printer");

                TypeText(machine, "PRINT #-2,\"HELLO DRAGON\"\r");
                RunFrames(machine, 20);
                printer.Flush();

                Assert.That(printer.GetText(), Does.Contain("HELLO DRAGON"));
                string raw = System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(Path.Combine(folder, "Printouts", "dragon32-parallel.prn")));
                Assert.That(raw, Does.StartWith("HELLO DRAGON"), "the raw file holds the bytes as sent");
                string[] pdfs = Directory.GetFiles(Path.Combine(folder, "Printouts"), "*.pdf");
                Assert.That(pdfs.Length, Is.EqualTo(1));
                Assert.That(Path.GetFileName(pdfs[0]), Does.StartWith("dragon32-parallel-"));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// The strobe: the byte on PIA0 port B is taken when PA1 goes from 1 to 0 (the strobe pin
        /// back to HI), not when it goes to 1, and not when port B changes on its own.
        /// </summary>
        [Test]
        public void TheByte_IsTakenWhenPa1FallsFromOneToZero()
        {
            MC6821PIA pia0 = new MC6821PIA(0xFF00, 0x04, "PIA0");
            MC6821PIA pia1 = new MC6821PIA(0xFF20, 0x04, "PIA1");
            DragonPrinterPort port = new DragonPrinterPort(pia0, pia1);
            RawCapture capture = new RawCapture();
            port.Printer.AddOutput(capture);

            // Control register bit 2 = 0 selects the direction register: all of PIA0 port B and
            // PA1 of PIA1 as outputs; bit 2 = 1 selects the data register again.
            pia0.WriteByte(0xFF03, 0x00);
            pia0.WriteByte(0xFF02, 0xFF);
            pia0.WriteByte(0xFF03, 0x04);
            pia1.WriteByte(0xFF21, 0x00);
            pia1.WriteByte(0xFF20, 0x02);
            pia1.WriteByte(0xFF21, 0x04);
            pia1.WriteByte(0xFF20, 0x00);

            pia0.WriteByte(0xFF02, 0x41);
            pia1.WriteByte(0xFF20, 0x02);
            Assert.That(capture.Bytes, Is.Empty, "PA1 to 1 starts the strobe pulse");
            pia0.WriteByte(0xFF02, 0x42);
            pia1.WriteByte(0xFF20, 0x00);
            pia0.WriteByte(0xFF02, 0x43);
            port.Printer.Flush();

            Assert.That(capture.Bytes, Is.EqualTo(new byte[] { 0x42 }));
        }

        /// <summary>
        /// Both machines list one parallel port, <c>parallel</c>; settings applied to it are kept
        /// and written back as the same <c>.ini</c> line.
        /// </summary>
        [Test]
        public void BothMachines_ListOneParallelPort_AndItsSettingsReadBack()
        {
            IPrinterPortMachine[] machines = { new Dragon32Machine(), new Dragon64Machine() };
            PrinterModelCatalogue catalogue = PrinterModelCatalogue.FromLoadedAssemblies();
            for (int i = 0; i < machines.Length; i++)
            {
                IReadOnlyList<PortPrinter> ports = machines[i].PrinterPorts;
                Assert.That(ports.Count, Is.EqualTo(1));
                Assert.That(ports[0].PortId, Is.EqualTo("parallel"));
                Assert.That(ports[0].Connection, Is.EqualTo(PrinterConnection.Parallel));
                Assert.That(((IPrinterMachine)machines[i]).Printers[0], Is.SameAs(ports[0]));

                Assert.That(PrinterPortSettings.TryParse("model=fx80 raw=on pdf=off", PrinterPortSettings.FromPrinter(ports[0], catalogue),
                    out PrinterPortSettings settings, out string error), Is.True, error);
                List<string> problems = new List<string>();
                PrinterPortSettings.ApplyAll(machines[i], new List<PrinterPortSettings> { settings }, Path.GetTempPath(), "dragon", catalogue, problems);
                Assert.That(problems, Is.Empty);
                Assert.That(ports[0].Model, Is.InstanceOf<EpsonFx80Printer>());
                Assert.That(PrinterPortSettings.FromPrinter(ports[0], catalogue).ToIniLine(),
                    Is.EqualTo("machine.print.setup parallel model=fx80 raw=on pdf=off"));
            }
        }

        private static void TypeText(Dragon32Machine machine, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\r')
                {
                    int wait = 0;
                    while (machine.Keyboard.QueuedCount > 0 && wait < 500)
                    {
                        machine.Run(FrameInstructions);
                        wait++;
                    }
                    RunFrames(machine, 2);
                    machine.Keyboard.KeyDown(HostKey.Return);
                    RunFrames(machine, 5);
                    machine.Keyboard.KeyUp(HostKey.Return);
                    RunFrames(machine, 3);
                    continue;
                }
                machine.Keyboard.QueueChar(text[i]);
                RunFrames(machine, 3);
            }
        }

        private static void RunFrames(Dragon32Machine machine, int frames)
        {
            for (int f = 0; f < frames; f++)
            {
                machine.Run(FrameInstructions);
            }
        }

        private static string TempFolder()
        {
            string folder = Path.Combine(Path.GetTempPath(), "RetroCore.Dragon.PrinterTests", Guid.NewGuid().ToString("N"));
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
