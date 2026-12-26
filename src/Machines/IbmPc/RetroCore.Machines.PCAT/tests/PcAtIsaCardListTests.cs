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
    /// The PC/AT's card list (ISA design, phase 2): the default cards, the <c>--isaN=</c>
    /// arguments that set a slot, its jumpers and its serial port, the warnings and problems in
    /// plain words, and the round trip from a machine's cards to its arguments and back.
    /// </summary>
    [TestFixture]
    public class PcAtIsaCardListTests
    {
        /// <summary>
        /// A new machine has the cards PcAtDefaultCards names: COM1 in slot 1 and COM2 in slot 7,
        /// the 8-bit slots, an NE2000 in slot 2 on IRQ 2 (IRQ 9 on the AT), so it does not
        /// clash with COM2 on IRQ 3, the card's factory setting, and the parallel printer card in
        /// slot 3 at its factory settings (378h, IRQ 7).
        /// </summary>
        /// <remarks>
        /// Changed 2026-11-16 by Ronny's decisions of the default card set: until then the list had
        /// no NE2000 and this test said so; later that day the parallel printer card was added.
        /// Changed 2026-11-17 (ISA design phase 3): the hard disk and floppy controllers, built
        /// into the board until then, are the cards atdisk (slot 6) and ide2 (slot 8).
        /// Changed 2026-11-18: the video card, built into the board until then, is card vga in
        /// slot 5.
        /// </remarks>
        [Test]
        public void NewMachine_HasTheDefaultCards_Com1InSlot1_Ne2000InSlot2_ParallelInSlot3_Com2InSlot7()
        {
            PcAt286Machine machine = new PcAt286Machine();
            string[] current = machine.CurrentCardSetup().ToArgs(machine.CardCatalogue);
            string[] defaults = machine.DefaultCardSetup().ToArgs(machine.CardCatalogue);
            int com1 = machine.Isa.SlotOf(machine.SerialCard(0));
            int com2 = machine.Isa.SlotOf(machine.SerialCard(1));
            bool ne2000 = machine.Ne2000.Fitted;
            int parallel = machine.Isa.SlotOf(machine.ParallelCard(0)!);
            machine.Dispose();

            string[] expected =
            {
                "--isa1=serial", "--isa2=ne2000,irq=2", "--isa3=parallel", "--isa4=empty", "--isa5=vga",
                "--isa6=atdisk", "--isa7=serial,port=COM2", "--isa8=ide2",
            };
            Assert.That(current, Is.EqualTo(expected));
            Assert.That(defaults, Is.EqualTo(expected));
            Assert.That(com1, Is.EqualTo(1), "COM1 is serial card 0, console tty0");
            Assert.That(com2, Is.EqualTo(7), "COM2 is serial card 1, console tty1");
            Assert.That(ne2000, Is.True, "the NE2000 is in the default card set");
            Assert.That(parallel, Is.EqualTo(3), "the parallel printer card is in the default card set, slot 3");
        }

        /// <summary>
        /// <c>--isa3=ne2000,io=320,irq=3</c> puts the NE2000 in slot 3 on those jumpers, where it
        /// answers on the bus; <c>--isa3=empty</c> takes it out again.
        /// </summary>
        [Test]
        public void IsaArgument_FitsTheNe2000InTheNamedSlot_WithItsJumpers_AndEmptyTakesItOut()
        {
            PcAt286Machine machine = new PcAt286Machine();
            // Slot 2 is emptied first: since 2026-11-16 the default card list has an NE2000 there
            // (Ronny's decision), and this test is about the one card the argument puts in slot 3.
            machine.ConfigureFromArgs(new[] { "--isa2=empty", "--isa3=ne2000,io=320,irq=3" });
            int slot = machine.Isa.SlotOf(machine.Ne2000);
            IsaJumperSettings settings = machine.Isa.SettingsIn(3)!;
            // The station PROM's first byte, read through the remote DMA as a driver reads it
            // (AN-887 section 3.2): proof the card is on the bus at 320h, not 300h.
            byte at320 = machine.Bus.ReadIO(0x320);
            byte at300 = machine.Bus.ReadIO(0x300);
            machine.ConfigureFromArgs(new[] { "--isa3=empty" });
            bool fittedAfter = machine.Ne2000.Fitted;
            byte at320After = machine.Bus.ReadIO(0x320);
            machine.Dispose();

            Assert.That(slot, Is.EqualTo(3));
            Assert.That(settings.Get(Ne2000Card.IoJumper), Is.EqualTo("320"));
            Assert.That(settings.Get(Ne2000Card.IrqJumper), Is.EqualTo("3"));
            Assert.That(at320, Is.Not.EqualTo((byte)0xFF), "the DP8390's command register answers at 320h");
            Assert.That(at300, Is.EqualTo((byte)0xFF), "nothing at 300h");
            Assert.That(fittedAfter, Is.False);
            Assert.That(at320After, Is.EqualTo((byte)0xFF), "nothing at 320h once the slot is empty");
        }

        /// <summary>
        /// The COM1 card moved to slot 4 is still serial card 0 with console tty0 (its connection
        /// setting belongs to the card, decision D5), and still answers at 3F8h.
        /// </summary>
        [Test]
        public void MovingCom1ToSlot4_KeepsItsCardAndConsole()
        {
            PcAt286Machine machine = new PcAt286Machine();
            machine.ConfigureFromArgs(new[] { "--isa1=empty", "--isa4=serial,port=COM1", "--isa4.port1=none" });
            int slot = machine.Isa.SlotOf(machine.SerialCard(0));
            string console = machine.SerialLine(0).Console.Name;
            string connection = machine.SerialConnectionOf(0);
            // The scratch register (offset 7) keeps what is written to it (NS16450 data sheet).
            machine.Bus.WriteIO(0x3FF, 0x5A);
            byte scratch = machine.Bus.ReadIO(0x3FF);
            string[] args = machine.CurrentCardSetup().ToArgs(machine.CardCatalogue);
            machine.Dispose();

            Assert.That(slot, Is.EqualTo(4));
            Assert.That(console, Is.EqualTo("tty0"));
            Assert.That(connection, Is.EqualTo("none"), "--isa4.port1 set the card's port");
            Assert.That(scratch, Is.EqualTo((byte)0x5A));
            Assert.That(args[0], Is.EqualTo("--isa1=empty"));
            Assert.That(args, Does.Contain("--isa4=serial"));
            Assert.That(args, Does.Contain("--isa4.port1=none"));
        }

        /// <summary>
        /// A third serial card also set to COM1 is let in (decision D4) on one of the cards past
        /// COM4, gets its own console, and the clash is a warning naming both slots.
        /// </summary>
        [Test]
        public void SecondCardOnCom1_IsFitted_AndTheClashIsAWarning()
        {
            PcAt286Machine machine = new PcAt286Machine();
            machine.ConfigureFromArgs(new[] { "--isa2=serial,port=COM1" });
            IIsaCard? card = machine.Isa.CardIn(2);
            int consoles = machine.Consoles.Count;
            List<IsaSetupWarning> warnings = machine.CurrentCardSetup().FindWarnings(machine.CardCatalogue, machine.GetCardForPlanning);
            machine.Dispose();

            Assert.That(card, Is.SameAs(machine.SerialCard(4)), "the first card past COM4");
            Assert.That(consoles, Is.EqualTo(3));
            Assert.That(Texts(warnings), Does.Contain("Slot 1 (Serial port (NS16450)) and slot 2 (Serial port (NS16450)) both use I/O ports 3F8h-3FFh."));
        }

        /// <summary>
        /// A 16-bit card asked for in an 8-bit slot is not refused: the rest of the list is fitted,
        /// the slot stays empty, and the machine says why in plain words.
        /// </summary>
        [Test]
        public void Ne2000InAnEightBitSlot_IsLeftOut_WithAProblemInPlainWords()
        {
            PcAt286Machine machine = new PcAt286Machine();
            machine.ConfigureFromArgs(new[] { "--isa1=ne2000", "--isa2=serial,port=COM3" });
            IIsaCard? inSlot1 = machine.Isa.CardIn(1);
            IIsaCard? inSlot2 = machine.Isa.CardIn(2);
            IReadOnlyList<string> problems = machine.CardSetupProblems();
            machine.Dispose();

            Assert.That(inSlot1, Is.Null);
            Assert.That(inSlot2, Is.SameAs(machine.SerialCard(2)), "COM3 is serial card 2");
            Assert.That(problems, Is.EqualTo(new[]
            {
                "Slot 1 is an 8-bit slot and the NE2000 network card (DP8390) is a 16-bit card. A 16-bit card in an 8-bit slot is not emulated, so the slot is left empty.",
            }));
        }

        /// <summary>
        /// A card the machine cannot build, a jumper value the card does not offer, and a port
        /// connection the machine does not take are refused in plain words, and the cards stay
        /// as they were.
        /// </summary>
        /// <param name="arg">
        /// The argument.
        /// </param>
        /// <param name="expected">
        /// The error.
        /// </param>
        [TestCase("--isa3=soundblaster", "isa3: there is no card called 'soundblaster'. The cards are ")]
        [TestCase("--isa3=ne2000,io=280", "isa3: jumper 'io' (I/O base) of the NE2000 network card (DP8390) can be 300, 320, 340, 360, not '280'.")]
        [TestCase("--isa9=serial", "isa9: this machine has slots 1 to 8.")]
        [TestCase("--isa7.port1=telnet", "isa7.port1: ")]
        // Slot 4: since 2026-11-16 the default card list has an NE2000 in slot 2 and the parallel
        // printer card in slot 3.
        [TestCase("--isa4.port1=none", "isa4.port1: slot 4 is empty, so it has no serial port.")]
        public void BadCardArgument_IsRefusedInPlainWords_AndChangesNothing(string arg, string expected)
        {
            PcAt286Machine machine = new PcAt286Machine();
            string[] before = machine.CurrentCardSetup().ToArgs(machine.CardCatalogue);
            ArgumentException? ex = Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--isa5=ne2000", arg }));
            string[] after = machine.CurrentCardSetup().ToArgs(machine.CardCatalogue);
            machine.Dispose();

            Assert.That(ex!.Message, Does.StartWith(expected));
            Assert.That(after, Is.EqualTo(before), "nothing was fitted, not even the good argument before it");
        }

        /// <summary>
        /// The cards of one machine, written as arguments (the text of an .ini line), give a new
        /// machine exactly the same cards, jumpers and port connections.
        /// </summary>
        /// <remarks>
        /// Changed 2026-11-17: the first machine's line puts COM4 in slot 6, where the disk adapter
        /// card (atdisk) now is by default; the line names no disk card, so the adapter moves to
        /// the first free 16-bit slot, 4, instead of going out (IsaCardSetup.KeepCardsThatWereOnBoard).
        /// </remarks>
        [Test]
        public void CardsAsArguments_GiveANewMachineTheSameCards()
        {
            PcAt386Machine first = new PcAt386Machine();
            first.ConfigureFromArgs(new[]
            {
                "--isa1=empty", "--isa2=ne2000,io=340,irq=5", "--isa6=serial,port=COM4", "--isa6.port1=tcp-client:bbs.example.org:23",
            });
            string[] args = first.CurrentCardSetup().ToArgs(first.CardCatalogue);
            string ini = first.CurrentCardSetup().ToIniLine("pcat386", first.CardCatalogue);
            first.Dispose();

            PcAt386Machine second = new PcAt386Machine();
            second.ConfigureFromArgs(args);
            string[] again = second.CurrentCardSetup().ToArgs(second.CardCatalogue);
            string connection = second.SerialConnectionOf(3);
            second.Dispose();

            Assert.That(again, Is.EqualTo(args));
            Assert.That(args, Is.EqualTo(new[]
            {
                "--isa1=empty", "--isa2=ne2000,io=340,irq=5", "--isa3=parallel", "--isa4=atdisk", "--isa5=vga",
                "--isa6=serial,port=COM4", "--isa6.port1=tcp-client:bbs.example.org:23", "--isa7=serial,port=COM2", "--isa8=ide2",
            }));
            Assert.That(connection, Is.EqualTo("tcp-client:bbs.example.org:23"), "COM4 is serial card 3");
            Assert.That(ini, Is.EqualTo("machine.start pcat386 --args \"--isa-list=4 " + string.Join(" ", args) + "\""));
        }

        /// <summary>
        /// The older settings still work after the card list: serial-ports=4 adds COM3 and COM4
        /// in free 8-bit-first slots, and the list then shows them.
        /// </summary>
        [Test]
        public void OlderSerialPortsSetting_StillWorks_AndShowsInTheList()
        {
            PcAt286Machine machine = new PcAt286Machine();
            // Since 2026-11-18 the video card is in slot 5 of the default card set, so the eight
            // slots hold seven cards: COM3 and COM4 need a card taken out first (the NE2000).
            machine.ConfigureFromArgs(new[] { "--isa2=empty" });
            machine.ConfigureFromArgs(new[] { "--serial-ports=4" });
            List<IsaPlannedSerialPort> ports = machine.CurrentCardSetup().SerialPorts(machine.CardCatalogue, machine.GetCardForPlanning);
            machine.Dispose();

            string[] names = new string[ports.Count];
            for (int i = 0; i < names.Length; i++)
            {
                names[i] = ports[i].GuestName + " in slot " + ports[i].Slot;
            }
            // Slots 4 and 5: since 2026-11-16 the default NE2000 is in slot 2 and the parallel
            // printer card in slot 3 (Ronny's decisions).
            // Slots 2 and 4: the NE2000 was taken out of slot 2, and the video card is in slot 5.
            Assert.That(names, Is.EqualTo(new[] { "COM1 in slot 1", "COM3 in slot 2", "COM4 in slot 4", "COM2 in slot 7" }));
        }

        private static List<string> Texts(List<IsaSetupWarning> warnings)
        {
            List<string> texts = new List<string>(warnings.Count);
            for (int i = 0; i < warnings.Count; i++)
            {
                texts.Add(warnings[i].Text);
            }
            return texts;
        }
    }
}
