//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Printing;
using RetroCore.Chips.GeneralInstruments.YM2149;
using NUnit.Framework;

namespace RetroCore.Machines.AtariST.Tests
{
    /// <summary>
    /// The ST's Centronics printer port: YM2149 port B carries the byte, port A bit 5 is the
    /// strobe, MFP GPIP0 reads the printer's busy line. What TOS's BIOS sends to the printer
    /// reaches the printer model; the port is listed and its settings read back as an
    /// <c>.ini</c> line.
    /// </summary>
    /// <remarks>
    /// Atari ST Internals (Abacus Software, 1985): section 2.3 "The Centronics Interface", the
    /// YM2149 and MFP register lists (pages 59-60) and the BIOS listing of the printer routines.
    /// </remarks>
    [TestFixture]
    public class AtariStPrinterPortTests
    {
        // The PSG's address latch and data port.
        private const uint PsgSelect = 0xFF8800;
        private const uint PsgData = 0xFF8802;

        // Where the test's 68000 program goes: plain RAM, below the screen of a 1 MB ST.
        private const uint ProgramAddress = 0x00078000;

        /// <summary>
        /// The real TOS 2.06: once it has booted, a small program calls the BIOS Bconout
        /// (trap #13, function 3) for device 0, the printer, once per character. TOS's own printer
        /// routine sets port B as an output, writes the byte, pulses the strobe and polls busy on
        /// GPIP0; every character reaches the printer. Booting alone prints nothing.
        /// </summary>
        [Test]
        [Timeout(300_000)]
        public void Tos_BiosBconoutToThePrinter_ReachesThePrinterModel()
        {
            AtariSTMachine machine = new AtariSTMachine();
            machine.SelectRom(AtariSTRom.Tos);
            if (machine.RomFamily != AtariSTRom.Tos || machine.Cpu68000.State.PC != 0xE00030u)
            {
                Assert.Ignore("No original Atari TOS 2.06 ROM (tos.img) available.");
                return;
            }
            machine.Reset();
            for (int chunk = 0; chunk < 4; chunk++)
            {
                machine.Run(20_000_000);
            }
            PortPrinter printer = machine.PrinterPort.Printer;
            Assert.That(printer.GetText(), Is.Empty, "booting sends nothing to the printer");

            const string Text = "HELLO ST\r\n";
            WriteProgram(machine, Text);
            machine.Cpu68000.State.PC = ProgramAddress;
            machine.Run(2_000_000);
            printer.Flush();

            Assert.That(printer.GetText(), Does.Contain("HELLO ST"));
            Assert.That(machine.Cpu68000.State.PC, Is.EqualTo(ProgramAddress + DoneOffset),
                "the program ran to its end: every Bconout returned");
        }

        /// <summary>
        /// Port B as an output holding the byte, then port A bit 5 low: the printer takes the
        /// byte as the strobe goes low, once per pulse. With port B set as an input the lines are
        /// not driven and the printer reads 0xFF. GPIP0 reads 0: the printer is never busy.
        /// </summary>
        [Test]
        public void StrobeLow_TakesPortB_OncePerPulse_AndBusyReadsLow()
        {
            AtariSTMachine machine = new AtariSTMachine();
            machine.Reset();
            YM2149 psg = machine.PSG;
            List<byte> bytes = new List<byte>();
            PortPrinter printer = machine.PrinterPort.Printer;
            printer.AddOutput(new ByteList(bytes));

            // A reset clears all registers (Yamaha YM2149 catalog, page 3), so the strobe is put high in the latch
            // of port A before the port becomes an output; the other way round is a strobe pulse.
            WritePsg(psg, 14, 0x20);  // strobe high (inactive)
            WritePsg(psg, 7, 0xC0);   // ports A and B outputs
            WritePsg(psg, 15, 0x41);
            WritePsg(psg, 14, 0x00);  // strobe low: takes 'A'
            WritePsg(psg, 14, 0x00);  // still low: nothing new
            WritePsg(psg, 14, 0x20);
            WritePsg(psg, 15, 0x42);
            WritePsg(psg, 14, 0x00);  // takes 'B'
            WritePsg(psg, 14, 0x20);
            WritePsg(psg, 7, 0x40);   // port B an input
            WritePsg(psg, 14, 0x00);  // takes the undriven lines
            WritePsg(psg, 14, 0x20);
            printer.Flush();

            Assert.That(bytes, Is.EqualTo(new byte[] { 0x41, 0x42, 0xFF }));
            Assert.That(machine.MFP.ReadByte(0xFFFA01) & 0x01, Is.EqualTo(0), "GPIP0, busy, reads low");
        }

        /// <summary>
        /// The ST and the Mega ST list one parallel port; settings applied to it are kept and
        /// written back as the same <c>.ini</c> line.
        /// </summary>
        [Test]
        public void ListsOneParallelPort_AndItsSettingsReadBack()
        {
            AtariSTMachine machine = new AtariSTMachine();
            IReadOnlyList<PortPrinter> ports = machine.PrinterPorts;
            Assert.That(ports.Count, Is.EqualTo(1));
            Assert.That(ports[0].PortId, Is.EqualTo("parallel"));
            Assert.That(ports[0].Connection, Is.EqualTo(PrinterConnection.Parallel));
            Assert.That(machine.Printers[0], Is.SameAs(ports[0]));
            Assert.That(new AtariMegaSTMachine().PrinterPorts.Count, Is.EqualTo(1), "the Mega ST has the port");

            PrinterModelCatalogue catalogue = PrinterModelCatalogue.FromLoadedAssemblies();
            Assert.That(PrinterPortSettings.TryParse("model=fx80 raw=on pdf=off", PrinterPortSettings.FromPrinter(ports[0], catalogue),
                out PrinterPortSettings settings, out string error), Is.True, error);
            List<string> problems = new List<string>();
            PrinterPortSettings.ApplyAll(machine, new List<PrinterPortSettings> { settings }, Path.GetTempPath(), "atarist", catalogue, problems);
            Assert.That(problems, Is.Empty);
            Assert.That(ports[0].Model, Is.InstanceOf<EpsonFx80Printer>());
            Assert.That(PrinterPortSettings.FromPrinter(ports[0], catalogue).ToIniLine(),
                Is.EqualTo("machine.print.setup parallel model=fx80 raw=on pdf=off"));
        }

        // The program's last instruction, a branch to itself, from the program's start.
        private const uint DoneOffset = 0x1A;

        // Writes a 68000 program that sends each character of the text to the printer through
        // the BIOS, then loops on itself. Hand-assembled:
        //   00 47FA 001A      lea     text(pc),a3      ; text at +$1C
        //   04 7000           moveq   #0,d0
        //   06 101B           move.b  (a3)+,d0
        //   08 6710           beq.s   done             ; +$1A
        //   0A 3F00           move.w  d0,-(sp)         ; the character
        //   0C 4267           clr.w   -(sp)            ; device 0: the printer
        //   0E 3F3C 0003      move.w  #3,-(sp)         ; Bconout
        //   12 4E4D           trap    #13
        //   14 5C8F           addq.l  #6,sp
        //   16 60EC           bra.s   +$04
        //   18 4E71           nop
        //   1A 60FE   done:   bra.s   done
        //   1C text, 0
        private static void WriteProgram(AtariSTMachine machine, string text)
        {
            byte[] code =
            {
                0x47, 0xFA, 0x00, 0x1A, 0x70, 0x00, 0x10, 0x1B, 0x67, 0x10, 0x3F, 0x00, 0x42, 0x67,
                0x3F, 0x3C, 0x00, 0x03, 0x4E, 0x4D, 0x5C, 0x8F, 0x60, 0xEC, 0x4E, 0x71, 0x60, 0xFE,
            };
            for (int i = 0; i < code.Length; i++)
            {
                machine.Cpu68000.WriteByteForDebugger(ProgramAddress + (uint)i, code[i]);
            }
            uint at = ProgramAddress + (uint)code.Length;
            for (int i = 0; i < text.Length; i++)
            {
                machine.Cpu68000.WriteByteForDebugger(at + (uint)i, (byte)text[i]);
            }
            machine.Cpu68000.WriteByteForDebugger(at + (uint)text.Length, 0);
        }

        private static void WritePsg(YM2149 psg, byte register, byte value)
        {
            psg.WriteByte(PsgSelect, register);
            psg.WriteByte(PsgData, value);
        }

        // An output that keeps every byte the port received.
        private sealed class ByteList : IPrintOutput
        {
            private readonly List<byte> _bytes;

            public ByteList(List<byte> bytes)
            {
                _bytes = bytes;
            }

            public string Description => "capture";

            public void JobStarted(PrintJob job)
            {
            }

            public void ByteReceived(byte value)
            {
                _bytes.Add(value);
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
