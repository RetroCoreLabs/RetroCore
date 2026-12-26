//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Printing;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The whole printer path on a PC/AT: guest code prints through BIOS INT 17h, the parallel
    /// printer card takes each byte with the real handshake, and the printer port writes one
    /// numbered PDF file per print job and every byte to a raw file.
    /// </summary>
    [TestFixture]
    public class PcAtPrintJobOutputTests
    {
        /// <summary>
        /// Two print jobs, each ended by a form feed, give two numbered PDF files with the text of
        /// their own job, and a raw file with exactly the bytes sent.
        /// </summary>
        [Test]
        public void BiosInt17_TwoJobs_GiveTwoNumberedPdfFiles_AndARawFile()
        {
            string folder = Path.Combine(Path.GetTempPath(), "retrocore-pcat-print-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            PcAtMachineBase machine = PcAtTestBios.New286(PcAtTestBios.Award286);
            try
            {
                machine.ConfigureFromArgs(new[] { "--isa3=parallel" });
                RunUntilBiosFoundThePrinter(machine);

                IPrinterPortMachine ports = machine;
                Assert.That(ports.PrinterPorts.Count, Is.EqualTo(1));
                Assert.That(ports.PrinterPorts[0].PortId, Is.EqualTo("parallel1"));
                List<PrinterPortSettings> settings = new List<PrinterPortSettings>
                {
                    new PrinterPortSettings { Port = "parallel1", Model = "text", Raw = true, Pdf = true },
                };
                List<string> problems = new List<string>();
                PrinterModelCatalogue catalogue = new PrinterModelCatalogue();
                catalogue.Scan(typeof(TextPrinterCapture).Assembly);
                PrinterPortSettings.ApplyAll(ports, settings, folder, "pcat286", catalogue, problems);
                Assert.That(problems, Is.Empty);

                string sent = "JOB1\r\n\fJOB2\r\n\f";
                PrintThroughInt17(machine, sent);

                string printouts = Path.Combine(folder, PdfFolderPrintOutput.DefaultFolderName);
                string first = Path.Combine(printouts, "pcat286-parallel1-0001.pdf");
                string second = Path.Combine(printouts, "pcat286-parallel1-0002.pdf");
                Assert.That(File.Exists(first), Is.True, first);
                Assert.That(File.Exists(second), Is.True, second);
                string one = Encoding.Latin1.GetString(File.ReadAllBytes(first));
                string two = Encoding.Latin1.GetString(File.ReadAllBytes(second));
                Assert.That(one, Does.StartWith("%PDF-"));
                Assert.That(one, Does.Contain("(JOB1)"));
                Assert.That(one, Does.Not.Contain("(JOB2)"));
                Assert.That(two, Does.Contain("(JOB2)"));
                Assert.That(two, Does.Not.Contain("(JOB1)"));
                Assert.That(Directory.GetFiles(printouts, "*.pdf").Length, Is.EqualTo(2));

                byte[] raw = File.ReadAllBytes(Path.Combine(printouts, "pcat286-parallel1.prn"));
                Assert.That(raw, Is.EqualTo(Encoding.ASCII.GetBytes(sent)));
                Assert.That(ports.PrinterPorts[0].JobCount, Is.EqualTo(2));
            }
            finally
            {
                machine.Dispose();
                Directory.Delete(folder, true);
            }
        }

        // Runs the BIOS power-on test until it has put the card in its printer table (40:08 holds
        // 0378h), then a little longer so it has finished with the port.
        private static void RunUntilBiosFoundThePrinter(PcAtMachineBase machine)
        {
            int table = 0;
            long run = 0;
            const long Budget = 60_000_000;
            while (run < Budget && table != 0x378)
            {
                run += machine.Run(1_000_000);
                table = machine.Bus.ReadMemory(0x408) | (machine.Bus.ReadMemory(0x409) << 8);
            }
            Assert.That(table, Is.EqualTo(0x378), "BIOS data area 40:08 after " + run + " instructions");
            machine.Run(5_000_000);
        }

        // Puts the text at 0000:0700 and runs a loop at 0000:0600 that hands each byte to BIOS
        // INT 17h AH=0 (print a character) on printer 0, until the zero at the end.
        private static void PrintThroughInt17(PcAtMachineBase machine, string text)
        {
            byte[] code =
            {
                0xBE, 0x00, 0x07,   // 0600 MOV SI,0700h
                0xFC,               // 0603 CLD
                0x2E, 0xAC,         // 0604 CS: LODSB
                0x3C, 0x00,         // 0606 CMP AL,0
                0x74, 0x08,         // 0608 JE 0612
                0xB4, 0x00,         // 060A MOV AH,0
                0x31, 0xD2,         // 060C XOR DX,DX
                0xCD, 0x17,         // 060E INT 17h
                0xEB, 0xF2,         // 0610 JMP 0604
                0xEB, 0xFE,         // 0612 JMP $
            };
            for (int i = 0; i < code.Length; i++)
            {
                machine.Bus.WriteMemory(0x600u + (uint)i, code[i]);
            }
            for (int i = 0; i < text.Length; i++)
            {
                machine.Bus.WriteMemory(0x700u + (uint)i, (byte)text[i]);
            }
            machine.Bus.WriteMemory(0x700u + (uint)text.Length, 0);

            machine.Cpu80x86.Registers.State.CS = 0x0000;
            machine.Cpu80x86.Registers.State.CsBase = 0;
            machine.Cpu80x86.Registers.State.CsShadowSelector = 0;
            machine.Cpu80x86.Registers.State.EIP = 0x600;
            int guard = 0;
            while (machine.Cpu80x86.Registers.State.EIP != 0x612 || machine.Cpu80x86.Registers.State.CS != 0)
            {
                machine.Run(1000);
                Assert.That(++guard, Is.LessThan(200_000), "the INT 17h loop did not reach 0000:0612");
            }
            // The last acknowledge.
            machine.Run(200_000);
        }
    }
}
