//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;
using RetroCore.Abstractions.Printing;
using RetroCore.Adapters.Console.Zilog;
using RetroCore.Chips.Zilog.SCC.Z8530;
using NUnit.Framework;

namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// The serial printer on the compact Macintosh's SCC ports: the modem port (channel A) and the
    /// printer port (channel B), each set to <c>terminal</c> or <c>printer</c>.
    /// </summary>
    /// <remarks>
    /// <para>Guide to the Macintosh Family Hardware, 2nd ed. (1990), chapter 10, pages 360-362:
    /// the printer's DTR reaches the SCC's CTS through HSKi; on the Macintosh Plus and earlier the
    /// SCC's DCD inputs are the mouse and are not on the connector. So the printer holds CTS and
    /// must leave DCD to the mouse.</para>
    /// <para>The SCC as the compact Mac wires it: address bit 1 picks the channel (1 = A), bit 2
    /// the data port. Channel B control is 0, channel B data 4.</para>
    /// </remarks>
    [TestFixture]
    public class MacSerialPrinterPortTests
    {
        // Channel B control and data in the chip's own address bits (channel pin 1, data pin 2).
        private const uint ChBControl = 0;
        private const uint ChBData = 4;

        // Where the test's 68000 program goes: plain RAM, well above the low-memory globals and
        // the system heap of a ROM waiting for a disk.
        private const uint ProgramAddress = 0x00030000;

        // Offsets in the program's block: the I/O parameter block, the driver name, the text,
        // and the two words the program stores the trap results in.
        private const uint ParamBlock = 0x100;
        private const uint DriverName = 0x140;
        private const uint TextOffset = 0x150;
        private const uint OpenResult = ParamBlock + 0x40;
        private const uint WriteResult = ParamBlock + 0x42;

        // The program's last instruction, a branch to itself.
        private const uint DoneOffset = 0x20;

        /// <summary>
        /// The real Macintosh Plus ROM, waiting for a disk: a small program opens the ROM's own
        /// serial output driver for the printer port (<c>.BOut</c>, with <c>_Open</c>) and writes
        /// a line to it (<c>_Write</c>). The driver programs the SCC and sends each byte; every
        /// one reaches the printer model. Booting alone prints nothing.
        /// </summary>
        [Test]
        [Timeout(600_000)]
        public void PlusRom_SerialDriverWrite_ToThePrinterPort_ReachesThePrinterModel()
        {
            byte[]? rom = MacClassicBootTests.FindStockRom();
            if (rom == null)
            {
                Assert.Ignore("Stock 128 KB Mac Plus ROM not found — cannot run its serial driver.");
                return;
            }
            MacClassicMachine machine = BootPlusWithPrinter(rom!);
            PortPrinter printer = machine.SerialPorts.PrinterPort.Printer;
            Assert.That(printer.GetText(), Is.Empty, "booting sends nothing to the printer");

            RunDriverWrite(machine, Encoding.ASCII.GetBytes("HELLO MAC\r\n"));
            printer.Flush();
            TestContext.Out.WriteLine($"printed = '{printer.GetText()}'");
            Assert.That(printer.GetText(), Does.Contain("HELLO MAC"));
        }

        /// <summary>
        /// The real Macintosh Plus ROM writes ImageWriter II codes through its own printer port
        /// driver (<c>.BOut</c>) to the ImageWriter II model, chosen the way the settings choose it
        /// (<c>machine.print.setup printer-port model=imagewriter2</c>): a line of text in 9 cpi,
        /// then a graphics line (<c>ESC G 0016</c>) of eight full columns and eight columns with
        /// only the top dot. The page has the text and the dots where the ImageWriter II
        /// Technical Reference Manual puts them, and the PDF has both.
        /// </summary>
        /// <remarks>
        /// Positions from the manual: 9 cpi is ESC n, 72 dots per inch (Table 4-5 p.47, Table 8-2
        /// p.106), so a dot column is one point; a graphics byte is one column of the top eight
        /// wires, bit 0 at the top, wires 1/72 inch apart (p.104, p.107-108); a line feed at 6
        /// lines per inch moves 12 points (Table A-1 p.134). Column 0 is 18 points from the left
        /// edge of the paper and the text baseline is wire 7, the model's stated values.
        /// </remarks>
        [Test]
        [Timeout(600_000)]
        public void PlusRom_SerialDriverWrite_ImageWriterCodes_PrintTextAndGraphics()
        {
            byte[]? rom = MacClassicBootTests.FindStockRom();
            if (rom == null)
            {
                Assert.Ignore("Stock 128 KB Mac Plus ROM not found — cannot run its serial driver.");
                return;
            }
            MacClassicMachine machine = BootPlusWithPrinter(rom!);
            PortPrinter printer = machine.SerialPorts.PrinterPort.Printer;
            PrinterModelCatalogue catalogue = PrinterModelCatalogue.FromLoadedAssemblies();
            Assert.That(PrinterPortSettings.TryParse("model=imagewriter2 raw=off pdf=off", PrinterPortSettings.FromPrinter(printer, catalogue),
                out PrinterPortSettings settings, out string error), Is.True, error);
            Assert.That(settings.ApplyTo(printer, TestContext.CurrentContext.WorkDirectory, "mac-plus", catalogue, out string problem), Is.True, problem);
            Assert.That(printer.Model, Is.InstanceOf<ImageWriter2Printer>());

            List<byte> data = new List<byte>();
            data.AddRange(Encoding.ASCII.GetBytes("\u001BnIMAGEWRITER\r\n\u001BG0016"));
            for (int i = 0; i < 8; i++) data.Add(0xFF);
            for (int i = 0; i < 8; i++) data.Add(0x01);
            data.AddRange(Encoding.ASCII.GetBytes("\r\n"));
            RunDriverWrite(machine, data.ToArray());
            printer.Flush();

            List<PrinterPage> pages = new List<PrinterPage>();
            printer.CopyPages(pages);
            Assert.That(pages.Count, Is.EqualTo(1), "one page for the job");
            PrinterPage page = pages[0];
            PrinterPageItem? text = null;
            PrinterPageItem? image = null;
            for (int i = 0; i < page.Items.Count; i++)
            {
                if (page.Items[i].Kind == PrinterPageItemKind.Text) text = page.Items[i];
                if (page.Items[i].Kind == PrinterPageItemKind.BitImage) image = page.Items[i];
            }
            Assert.That(text, Is.Not.Null);
            Assert.That(text!.Text, Is.EqualTo("IMAGEWRITER"));
            Assert.That(text.X, Is.EqualTo(18.0).Within(1e-6));
            Assert.That(text.Y, Is.EqualTo(7.0).Within(1e-6));
            Assert.That(text.FontName, Is.EqualTo("ImageWriter II Draft Extended"));

            Assert.That(image, Is.Not.Null);
            Assert.That(image!.X, Is.EqualTo(18.0).Within(1e-6));
            Assert.That(image.Y, Is.EqualTo(12.0).Within(1e-6), "one line feed at 6 lines per inch");
            Assert.That(image.Width, Is.EqualTo(16.0).Within(1e-6), "16 dot columns at 72 dots per inch");
            Assert.That(image.DotColumns, Is.EqualTo(16));
            Assert.That(image.DotRows, Is.EqualTo(8));

            // The pixels the printer window draws: eight full columns, then the top row only.
            uint[] pixels = new uint[16 * 8];
            PrinterPageDrawing.FillBitImagePixels(image, pixels, 1, 0);
            int lit = 0;
            for (int row = 0; row < 8; row++)
            {
                for (int column = 0; column < 16; column++)
                {
                    bool expected = column < 8 || row == 0;
                    Assert.That(pixels[row * 16 + column] == 1, Is.EqualTo(expected), "dot at column " + column + ", row " + row);
                    if (pixels[row * 16 + column] == 1) lit++;
                }
            }
            Assert.That(lit, Is.EqualTo(8 * 8 + 8));
            Assert.That(PrinterPageDrawing.StandInNote(page), Does.Contain("ImageWriter II Draft Extended"));

            string pdf = Encoding.ASCII.GetString(printer.ToPdf());
            Assert.That(pdf, Does.StartWith("%PDF"));
            Assert.That(pdf, Does.Contain("(IMAGEWRITER) Tj"));
            Assert.That(pdf, Does.Contain("/Subtype /Image /Width 16 /Height 8"));
        }

        /// <summary>
        /// Bytes the printer port's channel sends reach the printer, cut to the data bits WR5
        /// selects; with the printer off they do not.
        /// </summary>
        [Test]
        public void PrinterPort_ChannelBBytes_ReachThePrinter_OnlyWhileItIsOn()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.EmulatedChip);
            PortPrinter printer = machine.SerialPorts.PrinterPort.Printer;

            Send(machine.SCC, "OFF");
            Assert.That(printer.GetText(), Is.Empty, "set to terminal: nothing reaches the printer");

            machine.ConfigureFromArgs(new[] { "--printer-port=printer" });
            Send(machine.SCC, "ON\r\n");
            printer.Flush();
            Assert.That(printer.GetText(), Does.Contain("ON"));
            Assert.That(printer.GetText(), Does.Not.Contain("OFF"));
        }

        /// <summary>
        /// The Macintosh Plus mouse keeps DCD: putting the printer on the printer port holds CTS
        /// active but leaves DCD B (the mouse's vertical line) where the mouse put it, the mouse
        /// goes on moving it while the printer is on, and taking the printer off does not put an
        /// old level back.
        /// </summary>
        [Test]
        public void PlusMouse_KeepsDcd_WhileThePrinterIsOnThePrinterPort()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.PatchedRom);
            machine.Reset();
            machine.Run(1000);
            Z8530SCC scc = machine.SCC;
            bool dcdBefore = scc.DCD_B;
            bool ctsBefore = scc.CTS_B;

            machine.ConfigureFromArgs(new[] { "--printer-port=printer" });
            Assert.That(scc.CTS_B, Is.True, "the printer's DTR reaches CTS through HSKi");
            Assert.That(scc.DCD_B, Is.EqualTo(dcdBefore), "the printer must not touch the mouse's DCD line");

            // Vertical movement steps DCD B, the line that interrupts the CPU for the mouse.
            machine.MovePointer(0, 21, false, false);
            int changes = 0;
            bool previous = scc.DCD_B;
            for (int i = 0; i < 40; i++)
            {
                machine.Run(2500);
                if (scc.DCD_B != previous) changes++;
                previous = scc.DCD_B;
                if (changes > 3 && scc.DCD_B != dcdBefore) break;
            }
            Assert.That(changes, Is.GreaterThan(3), "the mouse goes on stepping DCD B with the printer on the line");
            Assert.That(scc.DCD_B, Is.Not.EqualTo(dcdBefore), "the test needs DCD B away from its level before the printer");

            bool dcdNow = scc.DCD_B;
            machine.ConfigureFromArgs(new[] { "--printer-port=terminal" });
            Assert.That(scc.DCD_B, Is.EqualTo(dcdNow), "taking the printer off must leave DCD B where the mouse has it");
            Assert.That(scc.CTS_B, Is.EqualTo(ctsBefore), "CTS goes back to its level from before");
        }

        /// <summary>
        /// Every compact Macintosh lists a printer for each port set to <c>printer</c>, port ids
        /// <c>modem-port</c> and <c>printer-port</c>, on a serial cable; the option help gives
        /// the <c>.ini</c> line.
        /// </summary>
        /// <param name="configId">The model.</param>
        [TestCase("128")]
        [TestCase("512")]
        [TestCase("Plus")]
        [TestCase("SE")]
        public void EveryCompactMac_ListsThePortsSetToPrinter(string configId)
        {
            MacClassicMachine machine = new MacClassicMachine(configId, MacFloppyMode.EmulatedChip);
            Assert.That(machine.PrinterPorts, Is.Empty, "both ports are terminals until set");

            machine.ConfigureFromArgs(new[] { "--modem-port=printer", "--printer-port=printer" });
            IReadOnlyList<PortPrinter> ports = machine.PrinterPorts;
            Assert.That(ports.Count, Is.EqualTo(2));
            Assert.That(ports[0].PortId, Is.EqualTo("modem-port"));
            Assert.That(ports[1].PortId, Is.EqualTo("printer-port"));
            Assert.That(ports[1].Connection, Is.EqualTo(PrinterConnection.Serial));
            Assert.That(machine.Printers[1], Is.SameAs(ports[1]));
            Assert.That(machine.SerialPorts.PrinterPort.PrinterHandshake, Is.EqualTo(Z8530PrinterHandshake.Cts));
            Assert.That(Z8530PrinterPorts.MacPrinterPortOptionDescription, Does.Contain("--printer-port=printer"));
        }

        // The Macintosh Plus with its printer port set to printer, booted on the real ROM with no
        // disk: the ROM sets up its drivers and waits for one (the blinking question mark).
        private static MacClassicMachine BootPlusWithPrinter(byte[] rom)
        {
            MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.EmulatedChip);
            machine.ConfigureFromArgs(new[] { "--printer-port=printer" });
            Assert.That(machine.LoadRom(rom), Is.True, "stock ROM must install");
            machine.Reset();
            for (int chunk = 0; chunk < 30; chunk++)
            {
                machine.Run(1_000_000);
            }
            return machine;
        }

        // Runs the program that opens .BOut and writes the data to it, and checks that both calls
        // returned noErr and the program reached its end.
        private static void RunDriverWrite(MacClassicMachine machine, byte[] data)
        {
            WriteProgram(machine, data);
            machine.Cpu68000.State.PC = ProgramAddress;
            for (int chunk = 0; chunk < 20 && machine.Cpu68000.State.PC != ProgramAddress + DoneOffset; chunk++)
            {
                machine.Run(500_000);
            }
            int openResult = ReadWord(machine, ProgramAddress + OpenResult);
            int writeResult = ReadWord(machine, ProgramAddress + WriteResult);
            TestContext.Out.WriteLine($"_Open = {(short)openResult}, _Write = {(short)writeResult}, PC = 0x{machine.Cpu68000.State.PC:X6}");
            Assert.That((short)openResult, Is.EqualTo(0), "_Open of .BOut returns noErr");
            Assert.That((short)writeResult, Is.EqualTo(0), "_Write to .BOut returns noErr");
            Assert.That(machine.Cpu68000.State.PC, Is.EqualTo(ProgramAddress + DoneOffset),
                "the program ran to its end: the write finished");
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

        private static int ReadWord(MacClassicMachine machine, uint address)
        {
            return (machine.Bus.ReadMemory(address) << 8) | machine.Bus.ReadMemory(address + 1);
        }

        private static void WriteWord(MacClassicMachine machine, uint address, uint value)
        {
            machine.Bus.WriteMemory(address, (byte)(value >> 8));
            machine.Bus.WriteMemory(address + 1, (byte)value);
        }

        private static void WriteLong(MacClassicMachine machine, uint address, uint value)
        {
            WriteWord(machine, address, value >> 16);
            WriteWord(machine, address + 2, value & 0xFFFF);
        }

        // Writes a 68000 program that opens .BOut and writes the text to it with the Device
        // Manager's synchronous calls, keeping each call's result (D0), then loops on itself.
        // Hand-assembled:
        //   00 46FC 2000   move    #$2000,sr        ; supervisor, interrupts on
        //   04 41FA 00FA   lea     pb(pc),a0        ; pb at +$100
        //   08 A000        _Open
        //   0A 41FA 00F4   lea     pb(pc),a0
        //   0E 3140 0040   move.w  d0,$40(a0)       ; _Open's result
        //   12 41FA 00EC   lea     pb(pc),a0
        //   16 A003        _Write
        //   18 41FA 00E6   lea     pb(pc),a0
        //   1C 3140 0042   move.w  d0,$42(a0)       ; _Write's result
        //   20 60FE        bra.s   *                ; done
        // The parameter block (Inside Macintosh, Device Manager): ioCompletion $0C (none),
        // ioNamePtr $12, ioRefNum $18 (set by _Open), ioPermssn $1B, ioBuffer $20, ioReqCount
        // $24, ioPosMode $2C. _Open uses only the name and permission, so the write fields are
        // filled in from the start.
        private static void WriteProgram(MacClassicMachine machine, byte[] text)
        {
            ushort[] code =
            {
                0x46FC, 0x2000,
                0x41FA, 0x00FA,
                0xA000,
                0x41FA, 0x00F4,
                0x3140, 0x0040,
                0x41FA, 0x00EC,
                0xA003,
                0x41FA, 0x00E6,
                0x3140, 0x0042,
                0x60FE,
            };
            for (uint i = 0; i < TextOffset + (uint)text.Length; i++)
            {
                machine.Bus.WriteMemory(ProgramAddress + i, 0);
            }
            for (int i = 0; i < code.Length; i++)
            {
                WriteWord(machine, ProgramAddress + (uint)(i * 2), code[i]);
            }
            uint pb = ProgramAddress + ParamBlock;
            WriteLong(machine, pb + 0x12, ProgramAddress + DriverName);
            WriteLong(machine, pb + 0x20, ProgramAddress + TextOffset);
            WriteLong(machine, pb + 0x24, (uint)text.Length);
            WriteWord(machine, ProgramAddress + OpenResult, 0x7777);
            WriteWord(machine, ProgramAddress + WriteResult, 0x7777);

            const string Name = ".BOut";
            machine.Bus.WriteMemory(ProgramAddress + DriverName, (byte)Name.Length);
            for (int i = 0; i < Name.Length; i++)
            {
                machine.Bus.WriteMemory(ProgramAddress + DriverName + 1 + (uint)i, (byte)Name[i]);
            }
            for (int i = 0; i < text.Length; i++)
            {
                machine.Bus.WriteMemory(ProgramAddress + TextOffset + (uint)i, text[i]);
            }
        }
    }
}
