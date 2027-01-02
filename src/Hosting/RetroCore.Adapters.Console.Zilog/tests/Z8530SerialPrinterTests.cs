//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Printing;
using RetroCore.Chips.Zilog.SCC.Z8530;
using NUnit.Framework;

namespace RetroCore.Adapters.Console.Zilog.Tests
{
    /// <summary>
    /// A serial printer on an SCC channel (<see cref="Z8530ChannelConsole.AttachPrinter"/>) and the
    /// port setting that puts it there (<see cref="Z8530PrinterPorts"/>): what the channel sends
    /// reaches the printer with the data bits WR5 selects, not the terminal; the printer holds CTS
    /// and DCD active and sends nothing back.
    /// </summary>
    /// <remarks>
    /// WR5 bits 6 and 5, the transmit character length: 00 five or fewer, 01 seven, 10 six, 11 eight
    /// (Zilog Z85230/Z80230 ESCC Technical Manual, 1991, Figure 18, p.24). RR0 bit 5 is CTS and bit 3
    /// DCD. The test SCC has the default pins: address bit 0 picks channel A, bit 1 the data port, so
    /// channel B control is address 0 and its data address 2.
    /// </remarks>
    [TestFixture]
    public class Z8530SerialPrinterTests
    {
        private const uint ChBControl = 0;

        // WR0 command 2.
        private const byte ResetExternalStatusInterrupts = 0x10;
        private const uint ChBData = 2;

        // WR5 values: transmitter enabled (bit 3) with each character length.
        private const byte Wr5EightBits = 0x68;
        private const byte Wr5SevenBits = 0x28;
        private const byte Wr5SixBits = 0x48;
        private const byte Wr5FiveOrFewer = 0x08;

        [Test]
        public void WithThePrinterOn_TheChannelsBytesReachThePrinter_NotTheTerminal()
        {
            Z8530SCC scc = new Z8530SCC();
            Z8530ChannelConsole ttyb = new Z8530ChannelConsole(scc, channelA: false, "ttyb");
            List<byte> toTerminal = new List<byte>();
            ttyb.OnByteOutput += b => toTerminal.Add(b);
            RawCapture raw = new RawCapture();
            ttyb.Printer.AddOutput(raw);

            ttyb.AttachPrinter(true);
            WriteRegister(scc, 5, Wr5EightBits);
            Send(scc, "HELLO\r\n");
            ttyb.Printer.Flush();

            Assert.That(ttyb.Printer.GetText(), Does.Contain("HELLO"));
            Assert.That(raw.Bytes, Is.EqualTo(new byte[] { 0x48, 0x45, 0x4C, 0x4C, 0x4F, 0x0D, 0x0A }));
            Assert.That(toTerminal, Is.Empty, "the printer, not the terminal tab, is on the line");
            Assert.That(ttyb.Printer.PortId, Is.EqualTo("ttyb"));
            Assert.That(ttyb.Printer.Connection, Is.EqualTo(PrinterConnection.Serial));
        }

        [Test]
        public void WithThePrinterOff_TheBytesGoToTheTerminalAsBefore()
        {
            Z8530SCC scc = new Z8530SCC();
            Z8530ChannelConsole ttyb = new Z8530ChannelConsole(scc, channelA: false, "ttyb");
            List<byte> toTerminal = new List<byte>();
            ttyb.OnByteOutput += b => toTerminal.Add(b);

            ttyb.AttachPrinter(true);
            ttyb.AttachPrinter(false);
            WriteRegister(scc, 5, Wr5EightBits);
            Send(scc, "A");

            Assert.That(toTerminal, Is.EqualTo(new byte[] { 0x41 }));
            Assert.That(ttyb.Printer.GetText(), Is.Empty);
        }

        [Test]
        public void TheCharacterLengthInWr5_DecidesWhichBitsReachThePrinter()
        {
            Z8530SCC scc = new Z8530SCC();
            Z8530ChannelConsole ttyb = new Z8530ChannelConsole(scc, channelA: false, "ttyb");
            RawCapture raw = new RawCapture();
            ttyb.Printer.AddOutput(raw);
            ttyb.AttachPrinter(true);

            WriteRegister(scc, 5, Wr5SevenBits);
            scc.WriteByte(ChBData, 0xC1);
            WriteRegister(scc, 5, Wr5SixBits);
            scc.WriteByte(ChBData, 0xFF);
            WriteRegister(scc, 5, Wr5EightBits);
            scc.WriteByte(ChBData, 0xC1);
            ttyb.Printer.Flush();

            Assert.That(raw.Bytes, Is.EqualTo(new byte[] { 0x41, 0x3F, 0xC1 }));
        }

        [Test]
        public void ABytesSentWithFiveBitsOrFewer_FailsLoudly()
        {
            Z8530SCC scc = new Z8530SCC();
            Z8530ChannelConsole ttyb = new Z8530ChannelConsole(scc, channelA: false, "ttyb");
            ttyb.AttachPrinter(true);
            WriteRegister(scc, 5, Wr5FiveOrFewer);

            NotSupportedException? ex = Assert.Throws<NotSupportedException>(() => scc.WriteByte(ChBData, 0x41));
            Assert.That(ex!.Message, Does.Contain("not modeled yet"));
        }

        [Test]
        public void ThePrinter_HoldsCtsAndDcdActive_AndTakingItOffPutsThemBack()
        {
            Z8530SCC scc = new Z8530SCC();
            Z8530ChannelConsole ttyb = new Z8530ChannelConsole(scc, channelA: false, "ttyb");
            Assert.That(ReadRr0(scc) & 0x28, Is.EqualTo(0), "nothing drives CTS or DCD before");

            ttyb.AttachPrinter(true);
            Assert.That(ReadRr0(scc) & 0x28, Is.EqualTo(0x28), "RR0 bit 5 CTS and bit 3 DCD active");
            Assert.That(scc.CTS_A || scc.DCD_A, Is.False, "channel A is left alone");

            ttyb.AttachPrinter(false);
            Assert.That(ReadRr0(scc) & 0x28, Is.EqualTo(0));
        }

        // The Macintosh Plus and earlier: DCD is the mouse, not on the connector (Guide to the
        // Macintosh Family Hardware, 2nd ed., pp. 360-362). A port that names only CTS must leave
        // DCD where the machine put it, on, off and while the machine moves it in between.
        [Test]
        public void APortThatNamesOnlyCts_LeavesDcdToTheMachine()
        {
            Z8530SCC scc = new Z8530SCC();
            Z8530ChannelConsole port = new Z8530ChannelConsole(scc, channelA: false, "printer-port",
                printerHandshake: Z8530PrinterHandshake.Cts);
            Assert.That(port.PrinterHandshake, Is.EqualTo(Z8530PrinterHandshake.Cts));

            port.AttachPrinter(true);
            Assert.That(scc.CTS_B, Is.True, "the printer's DTR reaches CTS");
            Assert.That(scc.DCD_B, Is.False, "DCD is not the printer's: it stays where the machine had it");

            // The machine moves DCD (a mouse step) while the printer is on the line.
            scc.SetDCD(false, true);
            port.AttachPrinter(false);
            Assert.That(scc.CTS_B, Is.False, "CTS goes back to its level from before");
            Assert.That(scc.DCD_B, Is.True, "taking the printer off must not put back an old DCD level");
        }

        // ImageWriter II Technical Reference Manual, p.88 and p.193: with switch A-5 open CTRL-S
        // deselects the printer and its DTR goes false; CTRL-Q selects it and DTR goes true. On a
        // Macintosh printer port the printer's DTR is HSKi, received at CTS.
        [Test]
        public void APrinterThatGoesOffLine_DropsCts_UntilItIsSelectedAgain()
        {
            Z8530SCC scc = new Z8530SCC();
            Z8530ChannelConsole port = new Z8530ChannelConsole(scc, channelA: false, "printer-port",
                printerHandshake: Z8530PrinterHandshake.Cts);
            port.Printer.SetModel(new ImageWriter2Printer());
            port.AttachPrinter(true);
            WriteRegister(scc, 5, Wr5EightBits);
            Assert.That(scc.CTS_B, Is.True, "selected at power-on");

            // ESC Z CTRL-P NUL opens switch A-5 (Table 6-6 p.88), then CTRL-S.
            Send(scc, "\u001BZ\u0010\u0000\u0013");
            Assert.That(scc.CTS_B, Is.False, "deselected: DTR false");
            Assert.That(ReadRr0(scc) & 0x20, Is.EqualTo(0), "RR0 bit 5 follows CTS");

            Send(scc, "\u0011");
            Assert.That(scc.CTS_B, Is.True, "selected again");
        }

        [Test]
        public void WhileThePrinterIsOn_NothingFromTheHostReachesTheChannel()
        {
            Z8530SCC scc = new Z8530SCC();
            Z8530ChannelConsole ttyb = new Z8530ChannelConsole(scc, channelA: false, "ttyb");
            ttyb.AttachPrinter(true);
            Assert.That(ttyb.TryWriteByte(0x41), Is.True);

            Assert.That(ttyb.DeliverQueuedInput(), Is.EqualTo(0), "the printer sends nothing back");
            Assert.That(ReadRr0(scc) & 0x01, Is.EqualTo(0), "no character available");

            ttyb.AttachPrinter(false);
            Assert.That(ttyb.DeliverQueuedInput(), Is.EqualTo(1), "a terminal on the line gets what waited");
        }

        [Test]
        public void TakingThePrinterOff_EndsItsPrintJob()
        {
            Z8530SCC scc = new Z8530SCC();
            Z8530ChannelConsole ttyb = new Z8530ChannelConsole(scc, channelA: false, "ttyb");
            RawCapture raw = new RawCapture();
            ttyb.Printer.AddOutput(raw);
            ttyb.AttachPrinter(true);
            WriteRegister(scc, 5, Wr5EightBits);
            Send(scc, "X");
            Assert.That(raw.JobsDone, Is.EqualTo(0));

            ttyb.AttachPrinter(false);

            Assert.That(raw.JobsDone, Is.EqualTo(1));
        }

        [Test]
        public void TheSetting_PutsThePrinterOnTheLine_ListsIt_AndTellsAWindow()
        {
            Z8530SCC scc = new Z8530SCC();
            Z8530ChannelConsole ttya = new Z8530ChannelConsole(scc, channelA: true, "ttya");
            Z8530ChannelConsole ttyb = new Z8530ChannelConsole(scc, channelA: false, "ttyb");
            Z8530PrinterPorts ports = new Z8530PrinterPorts(ttyb);
            int changes = 0;
            ports.PrintersChanged += () => changes++;
            Assert.That(ports.PrinterPorts.Count, Is.EqualTo(0));
            Assert.That(ports.SettingOf("ttyb"), Is.EqualTo("terminal"));

            Assert.That(ports.TryConfigure("--ttyb=printer"), Is.True);
            Assert.That(ttyb.PrinterAttached, Is.True);
            Assert.That(ports.SettingOf("ttyb"), Is.EqualTo("printer"));
            Assert.That(ports.PrinterPorts.Count, Is.EqualTo(1));
            Assert.That(ports.PrinterPorts[0], Is.SameAs(ttyb.Printer));
            Assert.That(ports.Printers[0], Is.SameAs(ttyb.Printer));
            Assert.That(changes, Is.EqualTo(1));

            Assert.That(ports.TryConfigure("--TTYB=Printer"), Is.True, "names and values in any case");
            Assert.That(changes, Is.EqualTo(1), "the same setting again changes nothing");

            Assert.That(ports.TryConfigure("--ttya=printer"), Is.False, "ttya is not one of the ports");
            Assert.That(ttya.PrinterAttached, Is.False);
            Assert.That(ports.TryConfigure("--display=bw"), Is.False);
            Assert.That(ports.TryConfigure("ttyb=printer"), Is.False, "an argument starts with --");

            Assert.That(ports.TryConfigure("--ttyb=terminal"), Is.True);
            Assert.That(ttyb.PrinterAttached, Is.False);
            Assert.That(ports.PrinterPorts.Count, Is.EqualTo(0));
            Assert.That(changes, Is.EqualTo(2));
        }

        [Test]
        public void TheSetting_RefusesAChoiceThePortDoesNotHave()
        {
            Z8530SCC scc = new Z8530SCC();
            Z8530ChannelConsole ttyb = new Z8530ChannelConsole(scc, channelA: false, "ttyb");
            Z8530PrinterPorts ports = new Z8530PrinterPorts(ttyb);

            ArgumentException? ex = Assert.Throws<ArgumentException>(() => ports.TryConfigure("--ttyb=modem"));
            Assert.That(ex!.Message, Does.StartWith("ttyb: 'modem' is not a choice for this port"));
            Assert.That(ttyb.PrinterAttached, Is.False);
            Assert.Throws<ArgumentException>(() => ports.SetConnection("ttyc", "printer"));
        }

        /// <summary>
        /// "shared" marks the port in the machine's device list for the shared serial server, and
        /// terminal or printer clear it again; built without a device list, "shared" is refused
        /// instead of being kept as a setting that nothing could act on (added 2026-11-18).
        /// </summary>
        [Test]
        public void Shared_MarksThePortInTheDeviceList_AndIsRefusedWithoutOne()
        {
            Z8530SCC scc = new Z8530SCC();
            Z8530ChannelConsole ttyb = new Z8530ChannelConsole(scc, channelA: false, "ttyb");
            RetroCore.Machines.Base.Console.CharacterDeviceManager devices = new RetroCore.Machines.Base.Console.CharacterDeviceManager();
            Z8530PrinterPorts ports = new Z8530PrinterPorts(devices, ttyb);

            Assert.That(ports.TryConfigure("--ttyb=shared"), Is.True);
            Assert.That(devices.IsShared("ttyb"), Is.True);
            Assert.That(ports.SettingOf("ttyb"), Is.EqualTo("shared"));
            Assert.That(ttyb.PrinterAttached, Is.False);
            ports.SetConnection("ttyb", "printer");
            Assert.That(devices.IsShared("ttyb"), Is.False, "a printer is not offered by the server");
            ports.SetConnection("ttyb", "shared");
            ports.SetConnection("ttyb", "terminal");
            Assert.That(devices.IsShared("ttyb"), Is.False, "a terminal is not offered by the server");

            Z8530PrinterPorts withoutList = new Z8530PrinterPorts(new Z8530ChannelConsole(new Z8530SCC(), channelA: false, "ttyb"));
            ArgumentException? ex = Assert.Throws<ArgumentException>(() => withoutList.TryConfigure("--ttyb=shared"));
            Assert.That(ex!.Message, Does.Contain("cannot be shared"));
        }

        // Points WR0 at a register of channel B and writes it.
        private static void WriteRegister(Z8530SCC scc, byte register, byte value)
        {
            scc.WriteByte(ChBControl, register);
            scc.WriteByte(ChBControl, value);
        }

        // RR0 of channel B: the register pointer is 0 after every access.
        // RR0 as it is now. After a reset the enables of CTS and DCD in WR15 are on, so the first change holds both bits
        // until the program opens the latches: "To guarantee the current status the processor should issue a Reset
        // External/Status Interrupts command in WR0" (Zilog Z8030/Z8530 SCC Technical Manual, 1986, chapter 4).
        private static int ReadRr0(Z8530SCC scc)
        {
            scc.WriteByte(ChBControl, ResetExternalStatusInterrupts);
            return scc.ReadByte(ChBControl);
        }

        private static void Send(Z8530SCC scc, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                scc.WriteByte(ChBData, (byte)text[i]);
            }
        }

        // An output that keeps every byte the port received and counts the jobs that ended.
        private sealed class RawCapture : IPrintOutput
        {
            public List<byte> Bytes { get; } = new List<byte>();

            public int JobsDone { get; private set; }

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
                JobsDone++;
            }
        }
    }
}
