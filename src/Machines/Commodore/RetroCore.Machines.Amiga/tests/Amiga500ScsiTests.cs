//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Chips;
using NUnit.Framework;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// The A590 as a driver program sees it: its DMAC, its SCSI chip and the disks behind it.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public class Amiga500ScsiTests
    {
        private const uint Board = 0xE90000;
        private const uint Istr = Board + 0x40;
        private const uint Control = Board + 0x42;
        private const uint Buffer = 0xC10000;
        private const uint Intena = 0xDFF09A;
        private const uint Intreq = 0xDFF09C;
        private const uint Intreqr = 0xDFF01E;
        private const int Ports = 0x0008;

        // CNTR
        private const ushort Dma = 0x20;
        private const ushort InterruptOn = 0x10;
        private const ushort ToDisk = 0x08;

        [Test]
        public void ResetOfTheChip_AsksForInt2_UntilItsStatusIsRead()
        {
            Amiga500Machine machine = Machine();
            TestRom.RunClocks(machine, 100);
            Assert.That(machine.Bus.ReadMemory16(Istr), Is.EqualTo(0xC0), "the chip asks; the DMAC does not pass it on");
            Assert.That(machine.Bus.ReadMemory16(Intreqr) & Ports, Is.EqualTo(0));

            machine.Bus.WriteMemory16(Control, InterruptOn);
            Assert.That(machine.Bus.ReadMemory16(Istr), Is.EqualTo(0xD0));
            Assert.That(machine.Bus.ReadMemory16(Intreqr) & Ports, Is.EqualTo(Ports));

            Assert.That(ReadScsi(machine, 0x17), Is.EqualTo(0), "status: reset");
            Assert.That(machine.Bus.ReadMemory16(Istr), Is.EqualTo(0));
            machine.Bus.WriteMemory16(Intreq, Ports);
            Assert.That(machine.Bus.ReadMemory16(Intreqr) & Ports, Is.EqualTo(0));
        }

        // Boot ROM 7.0 writes to FLUSH and then waits for the bit. The level 2 interrupt is shared, so the handler
        // of the card may read the same register in between, for an interrupt of another chip.
        [Test]
        public void BufferEmpty_StaysAfterItIsRead_UntilTheNextTransfer()
        {
            Amiga500Machine machine = Machine();
            Settle(machine);
            machine.Bus.WriteMemory16(Board + 0xE8, 0);
            Assert.That(machine.Bus.ReadMemory16(Istr), Is.EqualTo(1), "read by the interrupt handler");
            Assert.That(machine.Bus.ReadMemory16(Istr), Is.EqualTo(1), "read by the program that waits");
            machine.Bus.WriteMemory16(Board + 0xE0, 0);
            Assert.That(machine.Bus.ReadMemory16(Istr), Is.EqualTo(0), "started again");
            machine.Bus.WriteMemory16(Board + 0xE8, 0);
            machine.Bus.WriteMemory16(Board + 0xE2, 0);
            Assert.That(machine.Bus.ReadMemory16(Istr), Is.EqualTo(0), "stopped");
        }

        [Test]
        public void ResetBit_ResetsTheScsiChip()
        {
            Amiga500Machine machine = Machine();
            Settle(machine);
            Assert.That(machine.Bus.ReadMemory16(Istr), Is.EqualTo(0));
            machine.Bus.WriteMemory16(Control, 0x40);
            machine.Bus.WriteMemory16(Control, 0);
            TestRom.RunClocks(machine, 100);
            Assert.That(machine.Bus.ReadMemory16(Istr), Is.EqualTo(0xC0));
        }

        [Test]
        public void ReadBlock_ArrivesInMemory_ByteForByte()
        {
            byte[] image = Image();
            Amiga500Machine machine = Machine();
            Mount(machine, 3, image);
            Settle(machine);
            Transfer(machine, 3, 0x08, 5, Dma | InterruptOn, Buffer);
            for (uint i = 0; i < 512; i++) Assert.That(machine.Bus.ReadMemory(Buffer + i), Is.EqualTo(image[(5 * 512) + i]), "byte " + i);
            Assert.That(machine.Bus.ReadMemory16(Buffer + 512), Is.EqualTo(0), "and no further");
            Assert.That(machine.Bus.ReadMemory16(Intreqr) & Ports, Is.EqualTo(Ports), "INT2 at the end");
        }

        [Test]
        public void WrittenBlock_CanBeReadBack()
        {
            Amiga500Machine machine = Machine();
            Mount(machine, 0, Image());
            Settle(machine);
            for (uint i = 0; i < 512; i += 2) machine.Bus.WriteMemory16(Buffer + i, (ushort)(0xA500 + i));
            Transfer(machine, 0, 0x0A, 9, Dma | InterruptOn | ToDisk, Buffer);
            Transfer(machine, 0, 0x08, 9, Dma | InterruptOn, Buffer + 0x1000);
            for (uint i = 0; i < 512; i += 2) Assert.That(machine.Bus.ReadMemory16(Buffer + 0x1000 + i), Is.EqualTo((ushort)(0xA500 + i)), "word " + i);
        }

        // Without ST_DMA the chip waits with its bytes and nothing lands in memory.
        [Test]
        public void WithoutTheStartStrobe_NothingMoves()
        {
            Amiga500Machine machine = Machine();
            Mount(machine, 0, Image());
            Settle(machine);
            machine.Bus.WriteMemory16(Control, Dma | InterruptOn);
            Command(machine, 0, 0x08, 5);
            TestRom.RunClocks(machine, 60_000);
            Assert.That(machine.Bus.ReadMemory16(Buffer), Is.EqualTo(0));
            Assert.That(machine.Bus.ReadMemory16(Istr) & 0x40, Is.EqualTo(0), "not done");
        }

        // The chip tools find the custom chips, the unit and the SCSI chip on it.
        [TestCase("Agnus", "DMACONR")]
        [TestCase("Denise", "BPLCON0")]
        [TestCase("Paula", "INTENAR")]
        [TestCase("A590", "Control")]
        [TestCase("WD33C93", "OwnId")]
        public void TheChipTools_ListTheChipsOfTheMachine(string chip, string register)
        {
            List<DiscoveredChip> chips = ChipDiscovery.CollectVisible(Machine().Bus);
            bool found = false;
            for (int i = 0; i < chips.Count && !found; i++)
            {
                found = chips[i].Chip.GetType().Name.StartsWith(chip, StringComparison.Ordinal)
                    && ChipRegisterInspection.TryResolveRegister(chips[i].Chip, register, out _);
            }
            Assert.That(found, Is.True);
        }

        [Test]
        public void SevenDisks_AndNoEighth()
        {
            Amiga500Machine machine = Machine();
            for (int id = 0; id < 7; id++)
            {
                Mount(machine, id, Image());
                Assert.That(machine.A590!.GetSCSIDevice(id), Is.Not.Null);
            }
            Assert.That(machine.Storage.Mount("scsi", 7, new MemoryStream(Image()), "disk.hdf", readOnly: false), Is.False);
            Assert.That(machine.Storage.Unmount("scsi", 2), Is.True);
            Assert.That(machine.Storage.IsMounted("scsi", 2), Is.False);
        }

        /// <summary>
        /// The disk window shows this name; it was "Sun3Disk".
        /// </summary>
        [Test]
        public void ADisk_IsNotCalledASunDisk()
        {
            Amiga500Machine machine = Machine();
            Mount(machine, 3, Image());
            Assert.That(machine.Storage.DescribeUnit("scsi", 3)![1].Value, Is.EqualTo("GenericDisk"));
        }

        private static Amiga500Machine Machine()
        {
            Amiga500Machine machine = Amiga500AutoconfigTests.Machine("--a590ram=0");
            Amiga500AutoconfigTests.Place(machine, Board);
            return machine;
        }

        private static byte[] Image()
        {
            byte[] image = new byte[64 * 512];
            for (int i = 0; i < image.Length; i++) image[i] = (byte)((i * 7) + (i / 512));
            return image;
        }

        private static void Mount(Amiga500Machine machine, int id, byte[] image) =>
            Assert.That(machine.Storage.Mount("scsi", id, new MemoryStream(image), "disk.hdf", readOnly: false), Is.True);

        // Takes the interrupt of the reset away.
        private static void Settle(Amiga500Machine machine)
        {
            TestRom.RunClocks(machine, 100);
            ReadScsi(machine, 0x17);
        }

        // The order of a driver: control, address, start, SCSI command; at the end flush, clear, stop.
        private static void Transfer(Amiga500Machine machine, int id, byte operation, byte block, int control, uint address)
        {
            machine.Bus.WriteMemory16(Control, (ushort)control);
            machine.Bus.WriteMemory16(Board + 0x84, (ushort)(address >> 16));
            machine.Bus.WriteMemory16(Board + 0x86, (ushort)address);
            machine.Bus.WriteMemory16(Board + 0xE0, 0);
            Command(machine, id, operation, block);
            TestRom.RunClocks(machine, 60_000);
            Assert.That(machine.Bus.ReadMemory16(Istr) & 0x50, Is.EqualTo(0x50), "done");
            Assert.That(ReadScsi(machine, 0x17), Is.EqualTo(0x16), "select and transfer is complete");
            Assert.That(ReadScsi(machine, 0x0F), Is.EqualTo(0), "status of the disk: good");
            machine.Bus.WriteMemory16(Board + 0xE8, 0);
            Assert.That(machine.Bus.ReadMemory16(Istr) & 1, Is.EqualTo(1), "flushed");
            machine.Bus.WriteMemory16(Board + 0xE4, 0);
            machine.Bus.WriteMemory16(Board + 0xE2, 0);
            // The bus gets free after the command: one interrupt more.
            TestRom.RunClocks(machine, 200);
            Assert.That(ReadScsi(machine, 0x17), Is.EqualTo(0x85));
        }

        // READ(6) or WRITE(6) of one block, by Select-with-ATN-and-Transfer.
        private static void Command(Amiga500Machine machine, int id, byte operation, byte block)
        {
            byte[] registers = { 0x80, 25, operation, 0, 0, block, 1, 0 };
            for (int i = 0; i < registers.Length; i++) WriteScsi(machine, (byte)(i + 1), registers[i]);
            WriteScsi(machine, 0x0F, 0);
            WriteScsi(machine, 0x12, 0);
            WriteScsi(machine, 0x13, 2);
            WriteScsi(machine, 0x14, 0);
            WriteScsi(machine, 0x15, (byte)(id | (operation == 0x08 ? 0x40 : 0)));
            WriteScsi(machine, 0x18, 0x08);
        }

        private static void WriteScsi(Amiga500Machine machine, byte register, byte value)
        {
            machine.Bus.WriteMemory(Board + 0x91, register);
            machine.Bus.WriteMemory(Board + 0x93, value);
        }

        private static byte ReadScsi(Amiga500Machine machine, byte register)
        {
            machine.Bus.WriteMemory(Board + 0x91, register);
            return machine.Bus.ReadMemory(Board + 0x93);
        }
    }
}
