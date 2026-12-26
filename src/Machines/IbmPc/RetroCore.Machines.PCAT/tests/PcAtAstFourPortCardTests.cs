//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Buses.Isa;
using RetroCore.Devices.Isa;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The AST FourPort (Async Cluster Adapter) on the PC/AT: its switches and factory settings,
    /// the ports and interrupt lines each setting claims, its four ports in the serial-port list,
    /// the shared interrupt line and its vector register, compatible mode's COM1 and COM2, and the
    /// settings and guest actions that no source describes, which fail loudly.
    /// </summary>
    /// <remarks>
    /// Every expected value comes from AST's "Async Cluster Adapter User's Manual", 000344-001A,
    /// June 1986 (bitsavers.org, pdf/astResearch), page numbers as given in each test.
    /// </remarks>
    [TestFixture]
    public class PcAtAstFourPortCardTests
    {
        // The master 8259's IRQ 5 bit, the line the enhanced-mode tests put the card on.
        private const int Irq5Bit = 0x20;

        /// <summary>
        /// The card is not in the PC/AT's default card set.
        /// </summary>
        [Test]
        public void NewMachine_HasNoFourPort()
        {
            PcAt286Machine machine = new PcAt286Machine();
            string[] args = machine.CurrentCardSetup().ToArgs(machine.CardCatalogue);
            machine.Dispose();

            for (int i = 0; i < args.Length; i++)
            {
                Assert.That(args[i], Does.Not.Contain("fourport"));
            }
        }

        /// <summary>
        /// Fitted by the card list, the card's four ports appear in the serial-port list, each with
        /// its own console (tty8 to tty11), in the machine's console list, and a port connection
        /// set in the list reaches its port and comes back in the machine's arguments.
        /// </summary>
        [Test]
        public void FittedCard_ListsFourPorts_WithTheirConsoles_AndTheirConnections()
        {
            PcAt286Machine machine = new PcAt286Machine();
            machine.ConfigureFromArgs(new[] { "--isa3=fourport,mode=enhanced,irq=5", "--isa3.port3=none" });
            List<IsaSlotSerialPort> rows = machine.Isa.GetSerialPorts();
            List<string> fourPortRows = new List<string>();
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].SlotNumber == 3)
                {
                    fourPortRows.Add(rows[i].Port.Number + ":" + rows[i].Port.GuestName + "=" + rows[i].Port.Console.Name);
                }
            }
            List<string> consoles = new List<string>();
            for (int i = 0; i < machine.Consoles.Count; i++)
            {
                consoles.Add(machine.Consoles[i].Name);
            }
            string connection = machine.SerialConnectionOf(10);
            string[] args = machine.CurrentCardSetup().ToArgs(machine.CardCatalogue);
            machine.Dispose();

            Assert.That(fourPortRows, Is.EqualTo(new[] { "1:2A0h=tty8", "2:2A8h=tty9", "3:2B0h=tty10", "4:2B8h=tty11" }));
            Assert.That(consoles, Is.EqualTo(new[] { "tty0", "tty1", "tty8", "tty9", "tty10", "tty11" }));
            Assert.That(connection, Is.EqualTo("none"), "--isa3.port3 reached channel 3 (line 10)");
            Assert.That(args, Does.Contain("--isa3=fourport,mode=enhanced,irq=5"));
            Assert.That(args, Does.Contain("--isa3.port3=none"));
        }

        /// <summary>
        /// Enhanced mode, the shared line (manual section 4.2.2, pages 4-5 and 4-6): after
        /// power-up the line stays off until the vector is written with bit 7 set; then a channel
        /// that requests (channel 3, transmitter empty) drives it, and the vector reads its bit
        /// as 0, with the Not Used bits 1 and bit 7 the Global Interrupt: FBh. OUT1 turns the
        /// channel off, and bit 7 written 0 turns the line off.
        /// </summary>
        [Test]
        public void EnhancedMode_SharedLine_FollowsTheGlobalInterruptAndOut1_AndTheVectorNamesTheChannel()
        {
            PcAt286Machine machine = new PcAt286Machine();
            machine.ConfigureFromArgs(new[] { "--isa3=fourport,mode=enhanced,irq=5" });
            InitMasterPic(machine);
            machine.Bus.WriteIO(0x2B3, 0x03);   // channel 3 LCR: 8 data bits
            machine.Bus.WriteIO(0x2B1, 0x02);   // channel 3 IER: transmitter holding register empty
            int beforeEnable = ReadIrr(machine) & Irq5Bit;

            machine.Bus.WriteIO(0x2BF, 0x80);   // Global Interrupt on
            int enabled = ReadIrr(machine) & Irq5Bit;
            byte vector = machine.Bus.ReadIO(0x2BF);

            machine.Bus.WriteIO(0x2B4, 0x04);   // channel 3 MCR: OUT1
            int out1 = ReadIrr(machine) & Irq5Bit;
            machine.Bus.WriteIO(0x2B4, 0x00);
            int out1Off = ReadIrr(machine) & Irq5Bit;

            machine.Bus.WriteIO(0x2BF, 0x00);   // Global Interrupt off
            int disabled = ReadIrr(machine) & Irq5Bit;
            machine.Dispose();

            Assert.That(beforeEnable, Is.EqualTo(0), "the line is off after power-up until the vector is written (page 4-6, NOTE)");
            Assert.That(enabled, Is.EqualTo(Irq5Bit), "Global Interrupt on and channel 3 requesting: IRQ 5");
            Assert.That(vector, Is.EqualTo((byte)0xFB), "channel 3 is bit 2 (figure 4-2), 0 while it interrupts");
            Assert.That(out1, Is.EqualTo(0), "OUT1 turns channel 3 off");
            Assert.That(out1Off, Is.EqualTo(Irq5Bit), "OUT1 cleared: channel 3 drives the line again");
            Assert.That(disabled, Is.EqualTo(0), "Global Interrupt off: no IRQ 5");
        }

        /// <summary>
        /// Channel 4's scratch register address is the vector (manual page 4-3, NOTE): a byte
        /// written there does not read back, and only its bit 7 counts.
        /// </summary>
        [Test]
        public void Channel4ScratchAddress_IsTheVector()
        {
            PcAt286Machine machine = new PcAt286Machine();
            machine.ConfigureFromArgs(new[] { "--isa3=fourport,mode=enhanced,irq=5" });
            machine.Bus.WriteIO(0x2AF, 0x5A);   // channel 1's scratch register is a real one
            machine.Bus.WriteIO(0x2BF, 0x5A);
            byte scratch1 = machine.Bus.ReadIO(0x2AF);
            byte vectorOff = machine.Bus.ReadIO(0x2BF);
            machine.Bus.WriteIO(0x2BF, 0xA5);
            byte vectorOn = machine.Bus.ReadIO(0x2BF);
            machine.Dispose();

            Assert.That(scratch1, Is.EqualTo((byte)0x5A));
            Assert.That(vectorOff, Is.EqualTo((byte)0x7F), "5Ah has bit 7 clear: Global Interrupt off, no channel interrupting");
            Assert.That(vectorOn, Is.EqualTo((byte)0xFF), "A5h has bit 7 set: Global Interrupt on, no channel interrupting");
        }

        /// <summary>
        /// A machine reset turns the shared line off again (manual page 4-6, NOTE: the write must
        /// be done "after each reset or powerup").
        /// </summary>
        [Test]
        public void Reset_TurnsTheSharedLineOff()
        {
            PcAt286Machine machine = new PcAt286Machine();
            machine.ConfigureFromArgs(new[] { "--isa3=fourport,mode=enhanced,irq=5" });
            machine.Bus.WriteIO(0x2BF, 0x80);
            bool before = machine.FourPortCard(0)!.GlobalInterruptEnabled;
            machine.Isa.Reset();
            bool after = machine.FourPortCard(0)!.GlobalInterruptEnabled;
            machine.Dispose();

            Assert.That(before, Is.True);
            Assert.That(after, Is.False);
        }

        /// <summary>
        /// Compatible mode (manual section 4.2.1, pages 4-4 and 4-5): channel 1 at 3F8h interrupts
        /// on IRQ 4 with OUT2 set, as COM1 does; channel 4 at 2B8h goes through the shared line
        /// and the vector reads F7h, the manual's own worked example.
        /// </summary>
        [Test]
        public void CompatibleMode_Com1OnIrq4_AndChannel4OnTheSharedLine_ReadsF7()
        {
            PcAt286Machine machine = new PcAt286Machine();
            machine.ConfigureFromArgs(new[] { "--isa1=empty", "--isa7=empty", "--isa3=fourport,irq=5" });
            InitMasterPic(machine);
            machine.Bus.WriteIO(0x3FB, 0x03);   // channel 1 (COM1) LCR
            machine.Bus.WriteIO(0x3F9, 0x02);   // channel 1 IER: transmitter empty
            int com1NoOut2 = ReadIrr(machine) & 0x10;
            machine.Bus.WriteIO(0x3FC, 0x08);   // channel 1 MCR: OUT2
            int com1 = ReadIrr(machine) & 0x10;

            machine.Bus.WriteIO(0x2BF, 0x80);
            machine.Bus.WriteIO(0x2BB, 0x03);   // channel 4 LCR
            machine.Bus.WriteIO(0x2B9, 0x02);   // channel 4 IER: transmitter empty
            int shared = ReadIrr(machine) & Irq5Bit;
            byte vector = machine.Bus.ReadIO(0x2BF);
            machine.Dispose();

            Assert.That(com1NoOut2, Is.EqualTo(0), "OUT2 off: no IRQ 4");
            Assert.That(com1, Is.EqualTo(0x10), "OUT2 on: IRQ 4");
            Assert.That(shared, Is.EqualTo(Irq5Bit), "channel 4 on the switches' line");
            Assert.That(vector, Is.EqualTo((byte)0xF7), "manual page 4-5: 0F7h, bit 3 = channel 4");
        }

        /// <summary>
        /// Interrupt sharing (SW3-3 OFF) is not built: the card stays out of its slot and the card
        /// list says "not modeled yet".
        /// </summary>
        [Test]
        public void InterruptSharing_IsRefused_NotModeledYet()
        {
            PcAt286Machine machine = new PcAt286Machine();
            machine.ConfigureFromArgs(new[] { "--isa3=fourport,mode=enhanced,irq=5,sharing=on" });
            bool fitted = machine.Isa.CardIn(3) != null;
            string problems = string.Join(" | ", machine.CardSetupProblems());
            machine.Dispose();

            Assert.That(fitted, Is.False);
            Assert.That(problems, Does.Contain("not modeled yet"));
        }

        /// <summary>
        /// Compatible mode with IRQ 4 on the switches is refused: the manual says not to enable
        /// IRQ 3 or IRQ 4 in compatible mode (table 2-1, page 2-4).
        /// </summary>
        [Test]
        public void CompatibleMode_WithIrq4_IsRefused()
        {
            PcAt286Machine machine = new PcAt286Machine();
            machine.ConfigureFromArgs(new[] { "--isa1=empty", "--isa7=empty", "--isa3=fourport,irq=4" });
            bool fitted = machine.Isa.CardIn(3) != null;
            string problems = string.Join(" | ", machine.CardSetupProblems());
            machine.Dispose();

            Assert.That(fitted, Is.False);
            Assert.That(problems, Does.Contain("table 2-1"));
        }

        /// <summary>
        /// In enhanced mode OUT1 and OUT2 together are forbidden by the manual without saying what
        /// happens (page 4-6): the write fails loudly.
        /// </summary>
        [Test]
        public void EnhancedMode_Out1AndOut2Together_FailsLoudly()
        {
            PcAt286Machine machine = new PcAt286Machine();
            machine.ConfigureFromArgs(new[] { "--isa3=fourport,mode=enhanced,irq=5" });
            AstFourPortNotModeledException? ex = Assert.Throws<AstFourPortNotModeledException>(() => machine.Bus.WriteIO(0x2A4, 0x0C));
            machine.Dispose();

            Assert.That(ex!.Message, Does.Contain("not modeled yet"));
        }

        /// <summary>
        /// A vector read while a channel requests and the Global Interrupt is off fails loudly: no
        /// source says whether the channel's bit shows then. The chip browser's peek does not fail.
        /// </summary>
        [Test]
        public void VectorRead_WithTheSharedLineOff_AndAChannelRequesting_FailsLoudly()
        {
            PcAt286Machine machine = new PcAt286Machine();
            machine.ConfigureFromArgs(new[] { "--isa3=fourport,mode=enhanced,irq=5" });
            machine.Bus.WriteIO(0x2A3, 0x03);
            machine.Bus.WriteIO(0x2A1, 0x02);   // channel 1 requests (transmitter empty)
            Assert.Throws<AstFourPortNotModeledException>(() => machine.Bus.ReadIO(0x2BF));
            byte peek = 0;
            IReadOnlyList<RetroCore.Abstractions.Chips.IIODevice> devices = machine.Bus.GetIODevices();
            for (int i = 0; i < devices.Count; i++)
            {
                if (devices[i] is AstFourPortPorts ports && ports.StartPort == 0x2B8)
                {
                    peek = ports.PeekPort(0x2BF);
                }
            }
            machine.Dispose();

            Assert.That(peek, Is.EqualTo((byte)0x7E), "peek: channel 1's bit 0, Global Interrupt off");
        }

        // Initialises the master 8259 as the BIOS does (vector 08h, cascade on IRQ 2), all lines
        // unmasked.
        private static void InitMasterPic(PcAt286Machine machine)
        {
            machine.Bus.WriteIO(0x20, 0x11);
            machine.Bus.WriteIO(0x21, 0x08);
            machine.Bus.WriteIO(0x21, 0x04);
            machine.Bus.WriteIO(0x21, 0x01);
            machine.Bus.WriteIO(0x21, 0x00);
        }

        // The master 8259's interrupt request register, read as a guest does: OCW3 "read IRR"
        // (0Ah) to port 20h, then a read of port 20h.
        private static int ReadIrr(PcAt286Machine machine)
        {
            machine.Bus.WriteIO(0x20, 0x0A);
            return machine.Bus.ReadIO(0x20);
        }
    }
}
