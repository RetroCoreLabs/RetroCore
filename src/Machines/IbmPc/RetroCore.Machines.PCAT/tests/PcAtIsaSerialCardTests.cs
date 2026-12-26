//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.Base.Console;
using NUnit.Framework;
using RetroCore.Buses.Isa;
using RetroCore.Devices.Isa;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The PC/AT serial ports as ISA cards (<see cref="PcSerialCard"/>): what the card claims for
    /// each jumper setting, the clash warning, the card catalogue, the cards the serial-ports
    /// setting fits, the serial-port list built from them, and the BIOS finding the ports.
    /// </summary>
    [TestFixture]
    public class PcAtIsaSerialCardTests
    {
        /// <summary>
        /// Two serial cards both jumpered COM1 are let in (decision D4), and the clash check names
        /// both slots and the ports they share.
        /// </summary>
        [Test]
        public void TwoCardsOnCom1_AreAllowed_AndWarnedAboutByName()
        {
            PcAt286Machine machine = new PcAt286Machine();
            PcSerialCard extra = new PcSerialCard(new MachineConsole("extra", ConsoleKind.Serial), 0x3F8);
            int slot = machine.Isa.FindFreeSlot(IsaSlotWidth.Bits8);
            machine.Isa.Insert(slot, extra, PcSerialCard.SettingsFor(1), IsaCardRoms.Empty);

            List<IsaClash> clashes = machine.Isa.FindClashes();
            int com1Slot = machine.Isa.SlotOf(machine.SerialCard(0));
            string? portClash = null;
            for (int i = 0; i < clashes.Count; i++)
            {
                if (clashes[i].FirstResource.Kind == IsaResourceKind.IoPorts)
                {
                    portClash = clashes[i].Description;
                }
            }
            machine.Dispose();

            Assert.That(portClash, Is.Not.Null, "a clash on the ports: " + string.Join(" | ", Descriptions(clashes)));
            Assert.That(portClash, Does.Contain("Slot " + com1Slot + " (Serial port (NS16450))"));
            Assert.That(portClash, Does.Contain("slot " + slot + " (Serial port (NS16450))"));
            Assert.That(portClash, Does.Contain("both use I/O ports 3F8h-3FFh"));
        }

        /// <summary>
        /// The default machine (two serial ports, as the serial-ports setting's default) has
        /// exactly COM1 and COM2 as cards, with no clash between them.
        /// </summary>
        [Test]
        public void DefaultMachine_HasTwoSerialCards_AndNoClash()
        {
            PcAt286Machine machine = new PcAt286Machine();
            List<IsaSlotSerialPort> ports = machine.Isa.GetSerialPorts();
            List<IsaClash> clashes = machine.Isa.FindClashes();
            machine.Dispose();

            Assert.That(ports.Count, Is.EqualTo(2));
            Assert.That(ports[0].Port.GuestName, Is.EqualTo("COM1"));
            Assert.That(ports[0].Port.Console.Name, Is.EqualTo("tty0"));
            Assert.That(ports[1].Port.GuestName, Is.EqualTo("COM2"));
            Assert.That(ports[1].Port.Console.Name, Is.EqualTo("tty1"));
            Assert.That(clashes, Is.Empty, string.Join(" | ", Descriptions(clashes)));
        }

        /// <summary>
        /// The serial-port list follows the serial-ports setting: four cards at four ports, one row
        /// each, every row naming its card's slot; back to one, one row. COM3 shares IRQ 4 with
        /// COM1 and COM4 IRQ 3 with COM2, which the clash check reports, and only that.
        /// </summary>
        [Test]
        public void SerialPortList_IsBuiltFromTheFittedCards()
        {
            PcAt286Machine machine = new PcAt286Machine();
            // Since 2026-11-18 the video card is in slot 5 of the default card set, so the eight
            // slots hold seven cards: COM3 and COM4 need a card taken out first (the NE2000).
            machine.ConfigureFromArgs(new[] { "--isa2=empty" });
            machine.ConfigureFromArgs(new[] { "--serial-ports=4" });
            List<IsaSlotSerialPort> four = machine.Isa.GetSerialPorts();
            List<IsaClash> clashes = machine.Isa.FindClashes();
            machine.ConfigureFromArgs(new[] { "--serial-ports=1" });
            List<IsaSlotSerialPort> one = machine.Isa.GetSerialPorts();
            machine.Dispose();

            Assert.That(four.Count, Is.EqualTo(4));
            List<string> names = new List<string>();
            for (int i = 0; i < four.Count; i++)
            {
                names.Add(four[i].Port.GuestName + "=" + four[i].Port.Console.Name);
                Assert.That(four[i].CardName, Is.EqualTo("Serial port (NS16450)"));
                Assert.That(four[i].Port.Number, Is.EqualTo(1), "one port per card");
            }
            Assert.That(names, Is.EquivalentTo(new[] { "COM1=tty0", "COM2=tty1", "COM3=tty2", "COM4=tty3" }));

            Assert.That(clashes.Count, Is.EqualTo(2), string.Join(" | ", Descriptions(clashes)));
            for (int i = 0; i < clashes.Count; i++)
            {
                Assert.That(clashes[i].FirstResource.Kind, Is.EqualTo(IsaResourceKind.Irq), clashes[i].Description);
            }

            Assert.That(one.Count, Is.EqualTo(1));
            Assert.That(one[0].Port.GuestName, Is.EqualTo("COM1"));
        }

        /// <summary>
        /// The 8-bit serial cards go in the 8-bit slots first, keeping the 16-bit slots free.
        /// </summary>
        [Test]
        public void SerialCards_TakeThe8BitSlotsFirst()
        {
            PcAt286Machine machine = new PcAt286Machine();
            int com1 = machine.Isa.SlotOf(machine.SerialCard(0));
            int com2 = machine.Isa.SlotOf(machine.SerialCard(1));
            machine.Dispose();

            Assert.That(machine.Isa.SlotWidth(com1), Is.EqualTo(IsaSlotWidth.Bits8));
            Assert.That(machine.Isa.SlotWidth(com2), Is.EqualTo(IsaSlotWidth.Bits8));
        }

        /// <summary>
        /// A port whose card is taken out answers nothing and drops its interrupt line; put back,
        /// it answers again and, with its interrupt still pending in the chip and OUT 2 still set,
        /// drives IRQ 3 again at once.
        /// </summary>
        [Test]
        public void CardTakenOut_DropsItsPortsAndItsInterrupt()
        {
            PcAt286Machine machine = new PcAt286Machine();
            InitMasterPic(machine);
            machine.Bus.WriteIO(0x2FB, 0x03);   // COM2 LCR: 8 data bits
            machine.Bus.WriteIO(0x2FC, 0x08);   // COM2 MCR: OUT 2
            machine.Bus.WriteIO(0x2F9, 0x02);   // COM2 IER: transmitter holding register empty
            Assert.That(ReadIrr(machine) & 0x08, Is.EqualTo(0x08), "IRQ 3 requested while the card is in");

            PcSerialCard com2 = machine.SerialCard(1);
            int slot = machine.Isa.SlotOf(com2);
            machine.Isa.Remove(slot);
            Assert.That(ReadIrr(machine) & 0x08, Is.EqualTo(0), "card out: IRQ 3 dropped");
            Assert.That(machine.Bus.ReadIO(0x2FB), Is.EqualTo((byte)0xFF), "card out: COM2's ports float");
            Assert.That(com2.Fitted, Is.False);

            machine.Isa.Insert(slot, com2, PcSerialCard.SettingsFor(2), IsaCardRoms.Empty);
            Assert.That(machine.Bus.ReadIO(0x2FB), Is.EqualTo((byte)0x03), "card back: COM2's LCR reads back");
            Assert.That(ReadIrr(machine) & 0x08, Is.EqualTo(0x08), "card back: IRQ 3 requested again");
            machine.Dispose();
        }

        /// <summary>
        /// With four serial cards fitted, the BIOS's power-on test finds the cards at COM1 and
        /// COM2: it writes their bases into the BIOS data area's port table at 40:00-40:07, the
        /// table DOS takes its COM ports from, and counts them in the equipment word at 40:10
        /// (bits 9-11). The cards at COM3 and COM4 answer on the bus (their scratch registers
        /// hold a byte), but neither BIOS looks for them.
        /// </summary>
        /// <remarks>
        /// Measured, not assumed (2026-11-15): with recording devices on 3E8h-3EFh and
        /// 2E8h-2EFh, both BIOSes ran 60 million instructions of power-on test without one read
        /// or write there, and left 03F8 02F8 0000 0000 in the table with two ports counted. (The
        /// IBM adapter itself can only be COM1 or COM2: Technical Reference, "Serial/Parallel
        /// Adapter", pages 1-2.) A program that wants COM3 or COM4 must probe them itself or be
        /// given their address.
        /// </remarks>
        /// <param name="bios">
        /// The BIOS file in the PC/AT ROMs folder.
        /// </param>
        [TestCase(PcAtTestBios.Award286)]
        [TestCase(PcAtTestBios.Dtk386)]
        public void Bios_FindsCom1AndCom2_AndCom3AndCom4AnswerOnTheBus(string bios)
        {
            PcAtMachineBase machine = bios == PcAtTestBios.Award286
                ? PcAtTestBios.New286(bios)
                : PcAtTestBios.New386(bios);
            // Since 2026-11-18 the video card is in slot 5 of the default card set, so the eight
            // slots hold seven cards: COM3 and COM4 need a card taken out first (the NE2000).
            machine.ConfigureFromArgs(new[] { "--isa2=empty" });
            machine.ConfigureFromArgs(new[] { "--serial-ports=4" });

            ushort[] expected = { 0x3F8, 0x2F8, 0x0000, 0x0000 };
            ushort[] found = new ushort[4];
            int equipment = 0;
            long run = 0;
            const long Budget = 60_000_000;
            while (run < Budget)
            {
                run += machine.Run(1_000_000);
                for (int i = 0; i < 4; i++)
                {
                    found[i] = (ushort)(machine.Bus.ReadMemory(0x400u + (uint)(2 * i)) | (machine.Bus.ReadMemory(0x401u + (uint)(2 * i)) << 8));
                }
                equipment = machine.Bus.ReadMemory(0x410) | (machine.Bus.ReadMemory(0x411) << 8);
                if (found[0] == 0x3F8 && found[1] == 0x2F8 && ((equipment >> 9) & 7) == 2) break;
            }

            // The scratch register (base + 7) holds what was written to it (NS16450 data sheet,
            // "Scratchpad Register"); a port with no card reads FFh.
            machine.Bus.WriteIO(0x3EF, 0x5A);
            machine.Bus.WriteIO(0x2EF, 0xA5);
            byte com3 = machine.Bus.ReadIO(0x3EF);
            byte com4 = machine.Bus.ReadIO(0x2EF);
            machine.Dispose();

            Assert.That(found, Is.EqualTo(expected),
                "BIOS data area 40:00-40:07 after " + run + " instructions: " + found[0].ToString("X4") + " " + found[1].ToString("X4") +
                " " + found[2].ToString("X4") + " " + found[3].ToString("X4"));
            Assert.That((equipment >> 9) & 7, Is.EqualTo(2), "equipment word 40:10 bits 9-11: the number of serial ports");
            Assert.That(com3, Is.EqualTo(0x5A), "COM3 card's scratch register");
            Assert.That(com4, Is.EqualTo(0xA5), "COM4 card's scratch register");
        }

        // Program the master 8259 as an AT BIOS does: edge triggered, cascade, vectors 08h-0Fh,
        // 8086 mode, nothing masked (as PcAtSerialPortTests does).
        private static void InitMasterPic(PcAt286Machine machine)
        {
            machine.Bus.WriteIO(0x20, 0x11);
            machine.Bus.WriteIO(0x21, 0x08);
            machine.Bus.WriteIO(0x21, 0x04);
            machine.Bus.WriteIO(0x21, 0x01);
            machine.Bus.WriteIO(0x21, 0x00);
        }

        // The master 8259's interrupt request register, read as a guest does: OCW3 "read IRR"
        // (0x0A) to port 0x20, then a read of port 0x20.
        private static int ReadIrr(PcAt286Machine machine)
        {
            machine.Bus.WriteIO(0x20, 0x0A);
            return machine.Bus.ReadIO(0x20);
        }

        // The text of each clash, for a failure message.
        private static List<string> Descriptions(List<IsaClash> clashes)
        {
            List<string> text = new List<string>(clashes.Count);
            for (int i = 0; i < clashes.Count; i++)
            {
                text.Add(clashes[i].Description);
            }
            return text;
        }
    }
}
