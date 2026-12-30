//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using RetroCore.Abstractions.Machines.Console;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// The Super Serial Card. Sources: Apple drawing 050-0045-A and the "Super Serial Card User's Manual".
    /// </summary>
    [TestFixture]
    public class SuperSerialCardTests
    {
        private const string RomFile = "3410065A.BIN";

        // A card with a ROM of our own, for what the chips do. Every byte of it is the low byte of its place.
        private static SuperSerialCard PlugIn(AppleIIMachine machine, int slot)
        {
            byte[] rom = new byte[SuperSerialCard.RomSize];
            for (int i = 0; i < rom.Length; i++) rom[i] = (byte)(i ^ (i >> 8));
            SuperSerialCard card = new SuperSerialCard(rom, machine.SerialPorts);
            machine.InstallCard(slot, card);
            return card;
        }

        private static byte Read(AppleIIMachine machine, uint address) => machine.Bus.ReadMemory(address);

        /// <summary>The switches for an ImageWriter II in slot 1 and for the Personal Modem in slot 2.</summary>
        [Test]
        public void TheSwitches_StandForWhatIsConnected()
        {
            AppleIIPlusMachine machine = new AppleIIPlusMachine();
            PlugIn(machine, 1);
            PlugIn(machine, 2);

            Assert.That(Read(machine, 0xC091), Is.EqualTo(0xEE), "9600 baud, printer mode");
            Assert.That(Read(machine, 0xC092), Is.EqualTo(0x78), "1 stop bit, no delay, 80 characters, line feeds");
            Assert.That(Read(machine, 0xC0A1), Is.EqualTo(0x8C), "1200 baud, modem mode");
            Assert.That(Read(machine, 0xC0A2), Is.EqualTo(0x72), "1 stop bit, 7 data bits, no parity, no line feeds");
            Assert.That(Read(machine, 0xC093), Is.EqualTo(0xFF), "no switches are on the bus");
        }

        /// <summary>The last page of the ROM is the slot's page, and all of it is at $C800.</summary>
        [Test]
        public void TheRom_IsInTwoPlaces()
        {
            AppleIIPlusMachine machine = new AppleIIPlusMachine();
            SuperSerialCard card = PlugIn(machine, 1);

            Assert.That(Read(machine, 0xC105), Is.EqualTo(card.ExpansionRom![0x705]));
            Assert.That(Read(machine, 0xC812), Is.EqualTo(card.ExpansionRom[0x012]));
            Assert.That(Read(machine, 0xCF05), Is.EqualTo(card.ExpansionRom[0x705]));
        }

        /// <summary>A terminal sends a character to the program and gets one back.</summary>
        [Test]
        public void ATerminal_IsHeardAndAnswered()
        {
            AppleIIPlusMachine machine = new AppleIIPlusMachine();
            PlugIn(machine, 2);
            IMachineConsole terminal = machine.SerialPorts.LineOf(2).Console;
            StringBuilder screen = new StringBuilder();
            terminal.OnByteOutput += value => screen.Append((char)value);
            machine.Bus.WriteMemory(0xC0AB, 0x1E);      // 9600 baud, 8 data bits
            machine.Bus.WriteMemory(0xC0AA, 0x0B);

            terminal.TryWriteBytes(Encoding.ASCII.GetBytes("A"));
            machine.Run(5_000);
            Assert.That(Read(machine, 0xC0A9) & 0x08, Is.Not.Zero, "a character is there");
            Assert.That(Read(machine, 0xC0A8), Is.EqualTo((byte)'A'));

            machine.Bus.WriteMemory(0xC0A8, (byte)'B');
            machine.Run(5_000);
            Assert.That(screen.ToString(), Is.EqualTo("B"));
        }

        /// <summary>A host lists the terminals and printers of the cards that are there, and no others.</summary>
        [Test]
        public void TheLists_FollowTheCards()
        {
            AppleIIPlusMachine machine = new AppleIIPlusMachine();
            IConsoleHost host = machine;
            Assert.That(host.Consoles, Is.Empty);
            Assert.That(machine.PrinterPorts, Is.Empty);

            PlugIn(machine, 1);
            PlugIn(machine, 2);
            Assert.That(host.Consoles, Has.Count.EqualTo(2));
            Assert.That(machine.PrinterPorts, Has.Count.EqualTo(1));

            machine.ConfigureFromArgs(new[] { "--serial1=terminal" });
            Assert.That(machine.PrinterPorts, Is.Empty);
            Assert.That(Read(machine, 0xC091), Is.EqualTo(0x8C));

            machine.Slots.Remove(2);
            Assert.That(host.Consoles, Has.Count.EqualTo(1));
        }

        /// <summary>The card goes in slots 1 and 2 only.</summary>
        [Test]
        public void TheCard_IsForSlot1And2()
        {
            AppleIIPlusMachine machine = new AppleIIPlusMachine();

            Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--slot4=ssc" }));
        }

        /// <summary>The real ROM: <c>PR#1</c> sends the output of BASIC to the printer.</summary>
        [Test]
        public void Basic_PrintsOnThePrinter()
        {
            if (!File.Exists(AppleIIFiles.Rom(RomFile))) Assert.Ignore(AppleIIFiles.Missing(AppleIIFiles.Rom(RomFile)));
            AppleIIMachine machine = AppleIIBasic.Start(typeof(AppleIIPlusMachine));
            machine.ConfigureFromArgs(new[] { "--slot1=ssc" });
            machine.Run(2_000_000);

            AppleIIBasic.Type(machine, "PR#1\rPRINT 6*7\rPR#0\r");

            Assert.That(machine.PrinterPorts[0].GetText(), Does.Contain("\n42"),
                string.Join("\n", machine.ReadScreenText()));
        }

        /// <summary>The real ROM: <c>IN#2</c> takes a program line from the terminal.</summary>
        [Test]
        public void Basic_TakesALineFromTheTerminal()
        {
            if (!File.Exists(AppleIIFiles.Rom(RomFile))) Assert.Ignore(AppleIIFiles.Missing(AppleIIFiles.Rom(RomFile)));
            AppleIIMachine machine = AppleIIBasic.Start(typeof(AppleIIPlusMachine));
            machine.ConfigureFromArgs(new[] { "--slot2=ssc" });
            machine.Run(2_000_000);

            AppleIIBasic.Type(machine, "IN#2\r");
            machine.SerialPorts.LineOf(2).Console.TryWriteBytes(Encoding.ASCII.GetBytes("PRINT 6*7\r"));
            machine.Run(3_000_000);

            Assert.That(string.Join("\n", machine.ReadScreenText()), Does.Contain("\n42"));
        }
    }
}
