//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Printing;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Machines.Base.Scheduler;
using NUnit.Framework;
using RetroCore.Buses.Isa;
using RetroCore.Devices.Isa;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The IBM Parallel Printer Adapter as the ISA card <c>parallel</c>, with its printer.
    /// </summary>
    /// <remarks>
    /// Page numbers are those of the IBM Personal Computer Technical Reference, 6025008, August
    /// 1981: the adapter p.2-65 to 2-69 and its logic p.D-34 (and p.D-22 for the status bits), the
    /// printer's interface p.2-71 to 2-77. The BIOS INT 17h code is p.5-123 of the IBM PC AT
    /// Technical Reference, March 1984.
    /// </remarks>
    [TestFixture]
    public class PcAtParallelPrinterCardTests
    {
        private const ushort Data = 0x378;
        private const ushort Status = 0x379;
        private const ushort Control = 0x37A;

        /// <summary>
        /// The default machine has the parallel printer card (Ronny's decision of 2026-11-16, later
        /// the same day the card was built): its status port answers at 379h with the printer at
        /// rest, and its printer is listed as port parallel1.
        /// </summary>
        /// <remarks>
        /// Until that decision the default machine had no parallel card, and this test said so.
        /// </remarks>
        [Test]
        public void DefaultMachine_HasTheParallelCard_At378()
        {
            PcAt286Machine machine = new PcAt286Machine();
            byte status = machine.Bus.ReadIO(Status);
            int printers = machine.Printers.Count;
            string port = machine.PrinterPorts.Count > 0 ? machine.PrinterPorts[0].PortId : "";
            machine.Dispose();

            Assert.That(status, Is.Not.EqualTo((byte)0xFF), "the card answers at 379h");
            Assert.That(printers, Is.EqualTo(1));
            Assert.That(port, Is.EqualTo("parallel1"));
        }

        /// <summary>
        /// The data port reads back what was written to it, also at the alias 37Ch (A2 not decoded).
        /// </summary>
        [Test]
        public void DataPort_ReadsBackTheLatch_AndRepeatsAt37C()
        {
            PcAt286Machine machine = Fitted("--isa3=parallel");
            machine.Bus.WriteIO(Data, 0xAA);
            byte first = machine.Bus.ReadIO(Data);
            byte alias = machine.Bus.ReadIO(0x37C);
            machine.Bus.WriteIO(0x37C, 0x55);
            byte second = machine.Bus.ReadIO(Data);
            machine.Dispose();

            Assert.That(first, Is.EqualTo((byte)0xAA));
            Assert.That(alias, Is.EqualTo((byte)0xAA), "37Ch is 378h");
            Assert.That(second, Is.EqualTo((byte)0x55), "a write to 37Ch is a write to 378h");
        }

        /// <summary>
        /// A read of the data port before anything was written fails loudly: the 74LS374 has no
        /// clear and the book does not say what it holds at power on.
        /// </summary>
        [Test]
        public void DataPort_ReadBeforeAnyWrite_FailsLoudly()
        {
            PcAt286Machine machine = Fitted("--isa3=parallel");
            try
            {
                NotSupportedException? ex = Assert.Throws<NotSupportedException>(() => machine.Bus.ReadIO(Data));
                Assert.That(ex!.Message, Does.Contain("not modeled yet"));
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// After a reset the control latch is clear (p.2-68: IRQ enable 0, pin 17 high, pin 16
        /// low, pin 14 high, pin 1 high), so the port reads E0h: bits 0-4 as written, 5-7 undriven.
        /// Bits 0-4 read back as written; bits 5-7 cannot be written.
        /// </summary>
        [Test]
        public void ControlPort_ReadsBackBits0To4_AndClearsOnReset()
        {
            PcAt286Machine machine = Fitted("--isa3=parallel");
            byte afterReset = machine.Bus.ReadIO(Control);
            HoldInit(machine);
            machine.Bus.WriteIO(Control, 0xEC);
            byte written = machine.Bus.ReadIO(Control);
            machine.Bus.WriteIO(Control, 0x1C);
            byte irqOn = machine.Bus.ReadIO(Control);
            machine.Isa.Reset();
            byte reset = machine.Bus.ReadIO(Control);
            machine.Dispose();

            Assert.That(afterReset, Is.EqualTo((byte)0xE0));
            Assert.That(written, Is.EqualTo((byte)0xEC), "0Ch kept, bits 5-7 read 1 however written");
            Assert.That(irqOn, Is.EqualTo((byte)0xFC));
            Assert.That(reset, Is.EqualTo((byte)0xE0), "the bus RESET line clears the control latch");
        }

        /// <summary>
        /// The status port with the printer at rest: not busy (bit 7 = 1), -ACK high (bit 6 = 1),
        /// paper in (bit 5 = 0), selected (bit 4 = 1), no error (bit 3 = 1), bits 2-0 undriven:
        /// DFh. Writes to 379h and 37Bh change nothing (their decoder outputs are not connected).
        /// </summary>
        [Test]
        public void StatusPort_AtRest_ReadsDF_AndWritesTo379And37BDoNothing()
        {
            PcAt286Machine machine = Fitted("--isa3=parallel");
            HoldInit(machine);
            machine.Bus.WriteIO(Control, 0x0C);
            machine.Bus.WriteIO(Data, 0x12);
            machine.Bus.WriteIO(Status, 0x00);
            machine.Bus.WriteIO(0x37B, 0x00);
            byte status = machine.Bus.ReadIO(Status);
            byte data = machine.Bus.ReadIO(Data);
            byte control = machine.Bus.ReadIO(Control);
            byte offset3 = machine.Bus.ReadIO(0x37B);
            machine.Dispose();

            Assert.That(status, Is.EqualTo((byte)0xDF));
            Assert.That(data, Is.EqualTo((byte)0x12));
            Assert.That(control, Is.EqualTo((byte)0xEC));
            Assert.That(offset3, Is.EqualTo((byte)0xFF), "37Bh: nothing drives the bus");
        }

        /// <summary>
        /// A byte strobed in: BUSY high at once (status bit 7 = 0); ACKNLG low 995 us after the
        /// STROBE edge (bit 6 = 0), when the byte reaches the printer; 5 us later ACKNLG and BUSY
        /// are back at rest. The byte is in the printer's text.
        /// </summary>
        [Test]
        public void StrobedByte_GoesBusy_ThenAcknowledges_AndIsPrinted()
        {
            PcAt286Machine machine = Fitted("--isa3=parallel");
            HoldInit(machine);
            machine.Bus.WriteIO(Control, 0x0C);
            ParallelPrinter printer = machine.ParallelCard(0)!.Printer;

            machine.Bus.WriteIO(Data, (byte)'A');
            machine.Bus.WriteIO(Control, 0x0D);
            machine.Bus.WriteIO(Control, 0x0C);
            byte busy = machine.Bus.ReadIO(Status);

            int elapsed = 0;
            byte status = busy;
            while (elapsed < 2000 && (status & 0x40) != 0)
            {
                RunMicroseconds(machine, 5);
                elapsed += 5;
                status = machine.Bus.ReadIO(Status);
            }
            string textAtAck = printer.Capture.GetText();
            RunMicroseconds(machine, 10);
            byte after = machine.Bus.ReadIO(Status);
            machine.Dispose();

            Assert.That(busy, Is.EqualTo((byte)0x5F), "BUSY high, -ACK high");
            Assert.That(elapsed, Is.InRange(990, 1000), "ACKNLG starts 995 us after the STROBE edge");
            Assert.That(status, Is.EqualTo((byte)0x1F), "BUSY still high, -ACK low");
            Assert.That(textAtAck, Is.EqualTo("A"), "the byte is taken when ACKNLG starts");
            Assert.That(after, Is.EqualTo((byte)0xDF), "back at rest");
        }

        /// <summary>
        /// With control bit 4 set, IRQ 7 is requested when ACKNLG starts (pin 10 high to low,
        /// p.2-67); with it clear, the card leaves the line alone.
        /// </summary>
        /// <param name="enable">
        /// Whether control bit 4 is set.
        /// </param>
        [TestCase(true)]
        [TestCase(false)]
        public void Acknowledge_RequestsIrq7_OnlyWhenEnabled(bool enable)
        {
            PcAt286Machine machine = Fitted("--isa3=parallel");
            InitMasterPic(machine);
            HoldInit(machine);
            byte idle = enable ? (byte)0x1C : (byte)0x0C;
            machine.Bus.WriteIO(Control, idle);
            int beforeAck = ReadIrr(machine) & 0x80;

            machine.Bus.WriteIO(Data, (byte)'x');
            machine.Bus.WriteIO(Control, (byte)(idle | 0x01));
            machine.Bus.WriteIO(Control, idle);
            int busyIrr = ReadIrr(machine) & 0x80;
            int elapsed = 0;
            while (elapsed < 2000 && (machine.Bus.ReadIO(Status) & 0x40) != 0)
            {
                RunMicroseconds(machine, 5);
                elapsed += 5;
            }
            int atAck = ReadIrr(machine) & 0x80;
            machine.Dispose();

            Assert.That(beforeAck, Is.EqualTo(0), "no request at rest");
            Assert.That(busyIrr, Is.EqualTo(0), "no request while busy, before ACKNLG");
            Assert.That(atAck, Is.EqualTo(enable ? 0x80 : 0), enable ? "IRQ 7 requested on ACKNLG" : "the line is left alone");
        }

        /// <summary>
        /// Sending a byte while the printer is busy fails loudly: the book forbids it (p.2-76,
        /// note 4) and does not say what the printer does.
        /// </summary>
        [Test]
        public void StrobeWhileBusy_FailsLoudly()
        {
            PcAt286Machine machine = Fitted("--isa3=parallel");
            HoldInit(machine);
            machine.Bus.WriteIO(Control, 0x0C);
            machine.Bus.WriteIO(Data, 0x41);
            machine.Bus.WriteIO(Control, 0x0D);
            machine.Bus.WriteIO(Control, 0x0C);
            try
            {
                Assert.Throws<NotSupportedException>(() => machine.Bus.WriteIO(Control, 0x0D));
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// An INIT pulse shorter than the 50 us the printer asks for (p.2-75) fails loudly.
        /// </summary>
        [Test]
        public void ShortInitPulse_FailsLoudly()
        {
            PcAt286Machine machine = Fitted("--isa3=parallel");
            try
            {
                Assert.Throws<NotSupportedException>(() => machine.Bus.WriteIO(Control, 0x0C));
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// The card at 278h answers there, not at 378h, and the fitted card's printer is the
        /// machine's printer for the printer window.
        /// </summary>
        [Test]
        public void JumperAt278_AnswersAt278_AndItsPrinterIsListed()
        {
            PcAt286Machine machine = Fitted("--isa3=parallel,io=278");
            HoldInit(machine);
            machine.Bus.WriteIO(0x27A, 0x0C);
            byte status278 = machine.Bus.ReadIO(0x279);
            byte status378 = machine.Bus.ReadIO(Status);
            IReadOnlyList<IPrinterDevice> printers = machine.Printers;
            machine.Dispose();

            Assert.That(status278, Is.EqualTo((byte)0xDF));
            Assert.That(status378, Is.EqualTo((byte)0xFF), "nothing at 378h");
            Assert.That(printers.Count, Is.EqualTo(1));
            Assert.That(printers[0].Name, Is.EqualTo("Parallel printer 1"));
        }

        /// <summary>
        /// Taking the card out through the card list takes its printer out of the machine's list
        /// and tells the printer window.
        /// </summary>
        [Test]
        public void CardTakenOut_LeavesThePrinterList_AndRaisesPrintersChanged()
        {
            PcAt286Machine machine = Fitted("--isa3=parallel");
            int changes = 0;
            machine.PrintersChanged += () => changes++;
            machine.ConfigureFromArgs(new[] { "--isa3=empty" });
            int printers = machine.Printers.Count;
            machine.Dispose();

            Assert.That(printers, Is.EqualTo(0));
            Assert.That(changes, Is.EqualTo(1));
        }

        /// <summary>
        /// The BIOS's power-on test finds the card (40:08 holds 0378h, one printer in the equipment
        /// word bits 14-15), and BIOS INT 17h AH=0 prints a character through it: the handshake
        /// is BUSY high (only a STROBE edge raises it), ACKNLG low 995 us later with STROBE back
        /// high (else the printer would fail loudly), then ACKNLG and BUSY back to rest; the
        /// character is in the printer's text and INT 17h returns no time-out.
        /// </summary>
        /// <param name="bios">
        /// The BIOS file in the PC/AT ROMs folder.
        /// </param>
        [TestCase(PcAtTestBios.Award286)]
        [TestCase(PcAtTestBios.Dtk386)]
        public void BiosInt17_PrintsACharacter_WithTheStrobeBusyAckHandshake(string bios)
        {
            PcAtMachineBase machine = bios == PcAtTestBios.Award286
                ? PcAtTestBios.New286(bios)
                : PcAtTestBios.New386(bios);
            machine.ConfigureFromArgs(new[] { "--isa3=parallel" });
            ParallelPrinter printer = machine.ParallelCard(0)!.Printer;

            int table = 0;
            int equipment = 0;
            long run = 0;
            const long Budget = 60_000_000;
            while (run < Budget)
            {
                run += machine.Run(1_000_000);
                table = machine.Bus.ReadMemory(0x408) | (machine.Bus.ReadMemory(0x409) << 8);
                equipment = machine.Bus.ReadMemory(0x410) | (machine.Bus.ReadMemory(0x411) << 8);
                if (table == 0x378 && ((equipment >> 14) & 3) == 1) break;
            }
            Assert.That(table, Is.EqualTo(0x378), "BIOS data area 40:08 after " + run + " instructions");
            Assert.That((equipment >> 14) & 3, Is.EqualTo(1), "equipment word 40:10 bits 14-15: one printer");
            // Let the power-on test finish what it does with the port.
            run += machine.Run(5_000_000);
            printer.Capture.Clear();

            List<string> steps = new List<string>();
            long strobeClock = -1;
            printer.LinesChanged += () =>
            {
                ParallelPrinterLines lines = printer.PeekLines();
                if (strobeClock < 0) strobeClock = printer.Clocks;
                steps.Add((printer.Clocks - strobeClock) + ":"
                    + ((lines & ParallelPrinterLines.Busy) != 0 ? "BUSY" : "busy") + ","
                    + ((lines & ParallelPrinterLines.Acknowledge) != 0 ? "ack" : "ACK"));
            };

            // 0000:0600  MOV AH,0 / MOV AL,'A' / XOR DX,DX / INT 17h / JMP $
            byte[] code = { 0xB4, 0x00, 0xB0, 0x41, 0x31, 0xD2, 0xCD, 0x17, 0xEB, 0xFE };
            for (int i = 0; i < code.Length; i++)
            {
                machine.Bus.WriteMemory(0x600u + (uint)i, code[i]);
            }
            machine.Cpu80x86.Registers.State.CS = 0x0000;
            machine.Cpu80x86.Registers.State.CsBase = 0;
            machine.Cpu80x86.Registers.State.CsShadowSelector = 0;
            machine.Cpu80x86.Registers.State.EIP = 0x600;
            int guard = 0;
            while (machine.Cpu80x86.Registers.State.EIP != 0x608 || machine.Cpu80x86.Registers.State.CS != 0)
            {
                machine.Run(1000);
                Assert.That(++guard, Is.LessThan(20_000), "INT 17h did not return to 0000:0608");
            }
            byte ah = (byte)(machine.Cpu80x86.Registers.State.EAX >> 8);
            machine.Run(200_000);
            string text = printer.Capture.GetText();
            machine.Dispose();

            Assert.That(text, Is.EqualTo("A"));
            Assert.That(ah & 0x01, Is.EqualTo(0), "INT 17h status AH=" + ah.ToString("X2") + ": no time-out");
            Assert.That(steps, Is.EqualTo(new[] { "0:BUSY,ack", "199:BUSY,ACK", "200:busy,ack" }));
        }

        // Builds a 286 AT and fits the cards one argument names.
        private static PcAt286Machine Fitted(string arg)
        {
            PcAt286Machine machine = new PcAt286Machine();
            machine.ConfigureFromArgs(new[] { arg });
            return machine;
        }

        // The card goes in with INIT low; keep it low long enough (more than 50 us, p.2-75).
        private static void HoldInit(PcAt286Machine machine)
        {
            RunMicroseconds(machine, 60);
        }

        // Runs the machine's scheduler (not the CPU) for a time.
        private static void RunMicroseconds(PcAtMachineBase machine, int microseconds)
        {
            int cycles = (int)(machine.CpuClockHz * microseconds / 1_000_000.0);
            machine.DeviceScheduler!.ProcessTicks(cycles);
        }

        // Program the master 8259 as an AT BIOS does: edge triggered, cascade, vectors 08h-0Fh,
        // 8086 mode, nothing masked.
        private static void InitMasterPic(PcAt286Machine machine)
        {
            machine.Bus.WriteIO(0x20, 0x11);
            machine.Bus.WriteIO(0x21, 0x08);
            machine.Bus.WriteIO(0x21, 0x04);
            machine.Bus.WriteIO(0x21, 0x01);
            machine.Bus.WriteIO(0x21, 0x00);
        }

        // The master 8259's interrupt request register: OCW3 "read IRR" (0Ah), then a read.
        private static int ReadIrr(PcAt286Machine machine)
        {
            machine.Bus.WriteIO(0x20, 0x0A);
            return machine.Bus.ReadIO(0x20);
        }
    }
}
