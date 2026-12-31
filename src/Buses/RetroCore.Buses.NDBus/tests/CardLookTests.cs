//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Buses.NDBus;
using RetroCore.Buses.NDBus.HDLC;
using RetroCore.Common;

namespace RetroCore.Buses.NDBus.Tests
{
    /// <summary>
    /// The registers of the cards as the chip tools show them: they are described, and a look at them changes nothing.
    /// </summary>
    /// <remarks>
    /// Two cards of the same kind get the same writes and reads. One of them is looked at, every register, before
    /// each step. Both must give the same words.
    /// </remarks>
    [TestFixture]
    [NonParallelizable] // changes a setting of the whole program
    public sealed class CardLookTests
    {
        private const int W = 1000;
        private const int Clocks = 2000;

        private Numeric.NumericPresentation _before;

        /// <summary>
        /// The cards read their addresses in octal.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _before = Numeric.currentNumericPresentation;
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
        }

        /// <summary>
        /// Puts the setting back.
        /// </summary>
        [TearDown]
        public void TearDown() => Numeric.currentNumericPresentation = _before;

        /// <summary>
        /// Every card with a register map, by the name in <see cref="Make"/>.
        /// </summary>
        private static readonly string[] s_cards =
        {
            "RTC", "TERMINAL", "FLOPPY-DMA", "FLOPPY-PIO", "HDLC", "SYNC-MODEM", "PRINTER", "TAPE-READER", "TAPE-PUNCH",
            "MAGTAPE", "PARITY", "NORD50", "NORD50-REGS", "HAWK", "SMD", "WINCHESTER", "SCSI", "ETHERNET", "ND500", "OCTOBUS",
        };

        /// <summary>
        /// The cards where a read moves something on that the next reads show.
        /// </summary>
        private static readonly string[] s_cardsWithReadsThatChange =
        {
            "TERMINAL", "FLOPPY-PIO", "TAPE-READER", "SMD", "WINCHESTER", "SCSI", "ND500", "OCTOBUS", "RACK", "SYNC-MODEM",
        };

        /// <summary>
        /// Each card is described with registers of one word, all inside its window.
        /// </summary>
        /// <param name="card">
        /// The card.
        /// </param>
        [TestCaseSource(nameof(s_cards))]
        public void EveryRegister_IsAWord_InsideTheWindowOfTheCard(string card)
        {
            NDBusDeviceBase device = Make(card);
            ChipRegisterDescriptor[] registers = ChipRegisterInspection.DescribeRegisters(device);
            Assert.That(registers.Length, Is.GreaterThan(1));
            for (int i = 0; i < registers.Length; i++)
            {
                Assert.That(registers[i].WidthBytes, Is.EqualTo(2), registers[i].Name);
                Assert.That(registers[i].Offset, Is.LessThan(device.IOLength), registers[i].Name);
                Assert.That(registers[i].Description, Is.Not.Empty, registers[i].Name);
            }
        }

        /// <summary>
        /// A look gives the word the next read gives, on every register whose read is only a read.
        /// </summary>
        /// <param name="card">
        /// The card.
        /// </param>
        [TestCaseSource(nameof(s_cards))]
        public void ALook_GivesTheWordOfTheRead(string card)
        {
            NDBusDeviceBase device = Make(card);
            Run(device, Steps(card), null);
            ChipRegisterDescriptor[] registers = ChipRegisterInspection.DescribeRegisters(device);
            for (int i = 0; i < registers.Length; i++)
            {
                if (registers[i].Access != RegisterAccess.ReadOnly) continue;
                ulong look = ChipRegisterInspection.ReadRegister(device, registers[i], 0, live: false);
                Assert.That(look, Is.EqualTo(device.Read((int)registers[i].Offset)), registers[i].Name);
            }
        }

        /// <summary>
        /// The card that is looked at gives the same words as the one that is not.
        /// </summary>
        /// <param name="card">
        /// The card.
        /// </param>
        [TestCaseSource(nameof(s_cards))]
        [TestCase("RACK")]
        public void ALook_ChangesNothing(string card)
        {
            List<ushort> alone = Run(Make(card), Steps(card), null);
            NDBusDeviceBase watched = Make(card);
            List<ushort> looked = Run(watched, Steps(card), LookAtAll);
            Assert.That(looked, Is.EqualTo(alone));
        }

        /// <summary>
        /// The same steps with plain reads instead of looks give other words, so the test above can fail.
        /// </summary>
        /// <param name="card">
        /// The card.
        /// </param>
        [TestCaseSource(nameof(s_cardsWithReadsThatChange))]
        public void APlainRead_WouldChangeTheCard(string card)
        {
            List<ushort> alone = Run(Make(card), Steps(card), null);
            List<ushort> read = Run(Make(card), Steps(card), ReadAll);
            Assert.That(read, Is.Not.EqualTo(alone));
        }

        /// <summary>
        /// The memory address of the SMD controller is read in two halves on a flip-flop.
        /// </summary>
        [Test]
        public void Smd_ALookBetweenTheTwoHalves_LeavesTheHighHalfForTheNextRead()
        {
            NDBusDeviceBase smd = Make("SMD");
            smd.Write(1, 0x0012);
            smd.Write(1, 0x3456);
            Assert.That(smd.Read(0), Is.EqualTo(0x3456));
            Assert.That(smd.PeekPort16(smd.IOBase), Is.EqualTo(0x0012));
            smd.PeekPort16(smd.IOBase + 4); // reading the status starts again with the low half
            Assert.That(smd.Read(0), Is.EqualTo(0x0012));
        }

        /// <summary>
        /// The Ethernet II card hands the tools the chips on the bus of its own 68000, and its status registers there
        /// can be looked at.
        /// </summary>
        [Test]
        public void EthernetII_ChipsOnTheCard_AreFound()
        {
            NDBusEthernetII card = (NDBusEthernetII)Make("ETHERNET");
            Assert.That(card.ChipsOnBoard.Count, Is.EqualTo(3));
            object registers = card.ChipsOnBoard[0];
            Assert.That(ChipRegisterInspection.DisplayName(registers), Is.EqualTo("ETH-IO"));

            Assert.That(ChipRegisterInspection.TryResolveRegister(registers, "HardwareStatus", out ChipRegisterDescriptor? status), Is.True);
            ulong off = ChipRegisterInspection.ReadRegister(registers, status!, 0, live: false);
            Assert.That(off & 0x04, Is.EqualTo(0x04), "the transceiver has no power after a reset");
            ((IMemoryDevice)registers).WriteByte(0xEF00A9, 1);
            ulong on = ChipRegisterInspection.ReadRegister(registers, status!, 0, live: false);
            Assert.That(on & 0x04, Is.EqualTo(0), "power on is shown as 0");

            card.MemoryMap.WriteMemory(0xEF0023, 1);
            Assert.That(ChipRegisterInspection.TryResolveRegister(registers, "ParityDisable", out ChipRegisterDescriptor? parity), Is.True);
            Assert.That(ChipRegisterInspection.ReadRegister(registers, parity!, 0, live: false), Is.EqualTo(1));
        }

        /// <summary>
        /// Four reads of the HDLC card clear what they show: the receiver status, the character length and both transfer
        /// status words. A look clears none of it.
        /// </summary>
        /// <param name="port">
        /// The register number.
        /// </param>
        /// <param name="expected">
        /// What the register shows after a frame has ended, a character length of 7 and both lists run out.
        /// </param>
        [TestCase(2, 0x03)]
        [TestCase(8, 0x0900)]
        [TestCase(10, 0x0900)]
        public void Hdlc_ALookAtAStatusRegister_LeavesIt(int port, int expected)
        {
            NDBusHDLC card = new NDBusHDLC(1, string.Empty);
            Private<HdlcSignals>(card, "signals").SetRxStatus(HdlcSignals.RxStatusRSOM | HdlcSignals.RxStatusREOM);
            Registers regs = Private<Registers>(card, "regs");
            regs.ReceiverTransferStatus |= (RTSBits)0x0900;
            regs.TransmitterTransferStatus |= (TTSBits)0x0900;

            Assert.That(card.PeekPort16(card.IOBase + (uint)port) & expected, Is.EqualTo(expected), "the first look");
            Assert.That(card.PeekPort16(card.IOBase + (uint)port) & expected, Is.EqualTo(expected), "the second look");
            Assert.That(card.Read(port) & expected, Is.EqualTo(expected), "the program still sees it");
            Assert.That(card.PeekPort16(card.IOBase + (uint)port) & expected, Is.Not.EqualTo(expected), "and its read clears it");
        }

        /// <summary>
        /// A look at a serial channel of the Ethernet II card leaves the character for the 68000.
        /// </summary>
        [Test]
        public void EthernetII_ALookAtTheSerialChannel_LeavesTheCharacter()
        {
            IMemoryDevice registers = new ETH_IOMem(0xEF0000, 0x200, "registers");
            registers.WriteByte(0xEF0000, 0x41);

            for (int look = 0; look < 2; look++)
            {
                Assert.That(registers.PeekByte(0xEF0008) & 1, Is.EqualTo(1), "character available");
                Assert.That(registers.PeekByte(0xEF0000), Is.EqualTo(0x41));
            }

            Assert.That(registers.ReadByte(0xEF0000), Is.EqualTo(0x41));
            Assert.That(registers.PeekByte(0xEF0008) & 1, Is.Zero, "taken by the program");
        }

        private static T Private<T>(object card, string field)
            => (T)card.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(card)!;

        /// <summary>
        /// What is done between two steps.
        /// </summary>
        /// <param name="card">
        /// The card.
        /// </param>
        private delegate void Between(NDBusDeviceBase card);

        private static void LookAtAll(NDBusDeviceBase card)
        {
            ChipRegisterDescriptor[] registers = ChipRegisterInspection.DescribeRegisters(card);
            for (int i = 0; i < registers.Length; i++)
            {
                if (registers[i].IsReadable) card.PeekPort16(card.IOBase + (uint)registers[i].Offset);
            }
            if (registers.Length == 0) card.PeekPort16(card.IOBase);
        }

        private static void ReadAll(NDBusDeviceBase card)
        {
            ChipRegisterDescriptor[] registers = ChipRegisterInspection.DescribeRegisters(card);
            for (int i = 0; i < registers.Length; i++)
            {
                if (registers[i].IsReadable) card.ReadPort16(card.IOBase + (uint)registers[i].Offset);
            }
            if (registers.Length == 0) card.ReadPort16(card.IOBase);
        }

        private static List<ushort> Run(NDBusDeviceBase card, int[] steps, Between? between)
        {
            List<ushort> words = new List<ushort>();
            for (int i = 0; i < steps.Length; i++)
            {
                between?.Invoke(card);
                if (steps[i] == Clocks)
                {
                    // Longer than a character takes on the line.
                    for (int c = 0; c < 200_000; c++) card.Clock();
                }
                else if (steps[i] >= W)
                {
                    card.Write(steps[i] - W, (ushort)steps[++i]);
                }
                else
                {
                    words.Add(card.Read(steps[i]));
                }
            }
            return words;
        }

        /// <summary>
        /// What is done with a card: a number is a read of that register, <see cref="W"/> plus a number and then a word
        /// is a write. <see cref="Clocks"/> lets time pass.
        /// </summary>
        /// <param name="card">
        /// The card.
        /// </param>
        /// <returns>
        /// The steps.
        /// </returns>
        private static int[] Steps(string card)
        {
            switch (card)
            {
                case "SMD": return new[] { W + 1, 0x12, W + 1, 0x3456, 0, 0, 0, 4, 0, 2, 6 };
                case "WINCHESTER": return new[] { W + 1, 0x12, W + 1, 0x3456, 0, 0, 0, 4, 0, 2, 6 };
                case "ND500": return new[] { W + 1, 0x12, W + 1, 0x3456, 0, 0, 0, 2, 4, 0 };
                // Clear the buffer address, two words, clear it again, read them back.
                case "FLOPPY-PIO": return new[] { W + 3, 1 << 5, W + 1, 0x1234, W + 1, 0x5678, W + 3, 1 << 5, 4, 0, 0, 2 };
                case "TAPE-READER": return new[] { 2, 0, 2 };
                case "TERMINAL": return new[] { 2, W + 3, 1 << 3, W + 5, 0x41, Clocks, 2, 0, 2, 6 };
                // Test mode: the memory address counts up on each read. A command the NCR 5386 does not have gives an
                // interrupt, and the read of its interrupt register takes that away.
                case "SCSI": return new[] { W + 7, 0x12, W + 1, 0x3456, W + 5, 1 << 3, 0, 0, 6, W + 0x23, 0x17, 4, (int)NDBusScsiRegister.ReadInterruptRegister, (int)NDBusScsiRegister.ReadInterruptRegister, 4 };
                // Test mode: what is sent comes back in the input register.
                case "OCTOBUS": return new[] { W + 7, 1 << 3, W + 5, 0x0141, W + 5, 0x0142, 2, 0, 2, 0, 6 };
                case "RACK": return new[] { 0, 0, 0, 0 };
                // Test mode: the card receives what it sends, first the sync character and then a letter.
                case "SYNC-MODEM":
                    return new[] { W + 1, 0x16, W + 3, 1 << 3, W + 7, 1 << 2, W + 5, 0x16, Clocks, W + 5, 0x41, Clocks, 2, 0, 2, 6 };
                default: return new[] { 0, 2, 4, 6, 0, 2, 4, 6 };
            }
        }

        private static NDBusDeviceBase Make(string card)
        {
            switch (card)
            {
                case "RTC": return new NDBusRTC(0);
                case "TERMINAL": return new NDBusTerminal(0);
                case "FLOPPY-DMA": return new NDBusFloppyDMA(0);
                case "FLOPPY-PIO": return new NDBusFloppyPIO(0);
                case "HDLC": return new NDBusHDLC(1, string.Empty);
                case "SYNC-MODEM": return new NDBusSyncModem(0);
                case "PRINTER": return new NDBusLinePrinter(0);
                case "TAPE-READER": return new NDBusPapertapeReader(0);
                case "TAPE-PUNCH": return new NDBusPapertapeWriter(0);
                case "MAGTAPE": return new NDBusMagTape(0);
                case "PARITY": return new NDBusMemoryParity(0);
                case "NORD50": return new NDBusNord50(0);
                case "NORD50-REGS": return new NDBusNord50Regs(0);
                case "RACK": return new NDBusRackController(0);
                case "HAWK": return new NDBusDiscControllerHawk(0);
                case "SMD": return new NDBusDiscControllerSMD(ControllerType.SMD_15MHZ_CONTR, 0);
                case "WINCHESTER": return new NDBusDiscControllerWinchester(0);
                case "SCSI": return new NDBusDiscControllerSCSI(0);
                case "ETHERNET": return new NDBusEthernetII(0);
                case "ND500": return new NDBusND500IF(0);
                default: return new NDBusOctobus(0);
            }
        }
    }
}
