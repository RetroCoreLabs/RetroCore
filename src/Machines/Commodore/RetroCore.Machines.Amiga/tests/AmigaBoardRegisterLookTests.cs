//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Machines.Amiga.Board;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// The registers of the board chips, of the A590 and of the battery clocks as the chip tools show them. Looking must
    /// not change the machine.
    /// </summary>
    [TestFixture]
    public class AmigaBoardRegisterLookTests
    {
        private const uint A590 = 0xE90000;

        private static ulong Look(object chip, string register)
        {
            bool found = ChipRegisterInspection.TryResolveRegister(chip, register, out ChipRegisterDescriptor? descriptor);
            Assert.That(found, Is.True, register);
            return ChipRegisterInspection.ReadRegister(chip, descriptor!, 0, live: false);
        }

        [Test]
        public void FatGary_ShowsItsBits_AndTheNumberOfRamsey()
        {
            FatGaryRegisters gary = new FatGaryRegisters(FatGaryRegisters.Ramsey7);
            gary.WriteByte(0xDE0001, 0x80);
            gary.WriteByte(0xDE0003, 0x5A);
            Assert.That(Look(gary, "Timeout"), Is.EqualTo(0x7F));
            Assert.That(Look(gary, "TimeoutEnable"), Is.EqualTo(0xFF));
            Assert.That(Look(gary, "ColdStart"), Is.EqualTo(0xFF));
            Assert.That(Look(gary, "RamseyControl"), Is.EqualTo(0x5A));
            Assert.That(Look(gary, "RamseyVersion"), Is.EqualTo(0x0F));
        }

        /// <summary>
        /// The words of the A590: its interrupt register, its control register and the address of the DMA, which a program
        /// can only write. A read of the SCSI chip's status register through $92 would take its interrupt back.
        /// </summary>
        [Test]
        public void A590_ShowsItsRegisters_AndKeepsTheInterruptOfTheScsiChip()
        {
            Amiga500Machine machine = Amiga500AutoconfigTests.Machine("--a590ram=0");
            Amiga500AutoconfigTests.Place(machine, A590);
            TestRom.RunClocks(machine, 100);
            machine.Bus.WriteMemory16(A590 + 0x42, 0x10);
            machine.Bus.WriteMemory16(A590 + 0x84, 0x0012);
            machine.Bus.WriteMemory16(A590 + 0x86, 0x3456);
            machine.Bus.WriteMemory16(A590 + 0x90, 0x17);   // register $17 of the SCSI chip: its status

            object board = machine.A590!;
            Assert.That(Look(board, "InterruptStatus"), Is.EqualTo(0xD0));
            Assert.That(Look(board, "Control"), Is.EqualTo(0x10));
            Assert.That(Look(board, "Address"), Is.EqualTo(0x123456));
            Look(board, "ScsiData");
            Assert.That(Look(board, "InterruptStatus"), Is.EqualTo(0xD0), "a look leaves the interrupt");
            machine.Bus.ReadMemory16(A590 + 0x92);
            Assert.That(Look(board, "InterruptStatus"), Is.Zero, "a read takes it back");
        }

        /// <summary>
        /// The words of the SDMAC of the Amiga 3000, and the SCSI chip behind it. A look must not take the interrupt back.
        /// </summary>
        [Test]
        public void Sdmac_ShowsItsRegisters_AndKeepsTheInterruptOfTheScsiChip()
        {
            Amiga3000Machine machine = Amiga3000ScsiTests.Machine();
            IWordBusDevice words = machine.ScsiPort!;
            words.Write16(0xDD000A, 0x14, true);          // reset: the SCSI chip asks for an interrupt when it is done
            words.Write16(0xDD000A, 0x04, true);
            words.Write16(0xDD0004, 0x0001, true);
            words.Write16(0xDD0006, 0x0200, true);
            words.Write16(0xDD000C, 0x0712, true);
            words.Write16(0xDD000E, 0x3454, true);
            words.Write16(0xDD0040, 0x17, true);          // register $17 of the SCSI chip: its status
            TestRom.RunClocks(machine, 1000);

            object chip = machine.ScsiPort!;
            Assert.That(Look(chip, "Control"), Is.EqualTo(0x04));
            Assert.That(Look(chip, "TransferCount"), Is.EqualTo(0x10200));
            Assert.That(Look(chip, "Address"), Is.EqualTo(0x07123454));
            ulong status = Look(chip, "InterruptStatus");
            Assert.That(status & 0x50, Is.EqualTo(0x50));
            Look(chip, "ScsiData");
            Assert.That(Look(chip, "InterruptStatus"), Is.EqualTo(status), "a look leaves the interrupt");
            words.Read16(0xDD0042, true);
            Assert.That(Look(chip, "InterruptStatus") & 0x50, Is.Zero, "a read takes it back");
            Assert.That(((IChipHost)chip).ChipsOnBoard, Is.EqualTo(new object[] { machine.ScsiPort!.Scsi }));
        }

        /// <summary>
        /// The clock chip is behind an address decoder of the board; the tools list the chip itself.
        /// </summary>
        [Test]
        public void BatteryClocks_ListTheirChip_AndAPeekShowsWhatAReadGives()
        {
            OkiBatteryClock oki = new OkiBatteryClock();
            RicohBatteryClock ricoh = new RicohBatteryClock();
            Assert.That(((IChipHost)oki).ChipsOnBoard, Is.EqualTo(new object[] { oki.Chip }));
            Assert.That(((IChipHost)ricoh).ChipsOnBoard, Is.EqualTo(new object[] { ricoh.Chip }));

            ricoh.WriteByte(0xDC0037, 0x0A);              // mode register: the first page of memory
            ricoh.WriteByte(0xDC0007, 0x07);              // its cell 1
            Assert.That(ricoh.PeekByte(0xDC0007), Is.EqualTo(0x07), "the page that the mode register picks");
            Assert.That(ricoh.ReadByte(0xDC0007), Is.EqualTo(0x07));
            Assert.That(ricoh.PeekByte(0xDC0037), Is.EqualTo(0x0A));

            oki.WriteByte(0xDC0037, 0x01);                // hold: the digits stand still
            for (uint register = 0; register < 13; register++)
            {
                uint address = 0xDC0003 + (register * 4);
                Assert.That(oki.PeekByte(address), Is.EqualTo(oki.ReadByte(address)), "register " + register);
            }
        }
    }
}
