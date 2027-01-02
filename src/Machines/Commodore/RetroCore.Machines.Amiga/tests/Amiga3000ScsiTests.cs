//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// The SCSI port of the Amiga 3000 as a driver program sees it. The register facts are on the page of amiga-internals about
    /// the WD33C93.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public class Amiga3000ScsiTests
    {
        private const uint Port = 0xDD0000;
        private const uint Control = Port + 0x0A;
        private const uint Address = Port + 0x0C;
        private const uint Start = Port + 0x12;
        private const uint Flush = Port + 0x16;
        private const uint Clear = Port + 0x1A;
        private const uint Istr = Port + 0x1E;
        private const uint Stop = Port + 0x3E;
        private const uint ScsiPort = Port + 0x41;
        private const uint ScsiPortAgain = Port + 0x49;
        private const uint FastMemory = 0x07010000;
        private const uint Intreqr = 0xDFF01E;
        private const int Ports = 0x0008;

        // CNTR
        private const ushort InterruptOn = 0x04;
        private const ushort ResetPorts = 0x10;
        private const ushort ToDisk = 0x02;

        // Enough for one block at 25 MHz.
        private const int OneBlock = 220_000;

        [Test]
        public void ResetOfTheChip_AsksForInt2_UntilItsStatusIsRead()
        {
            Amiga3000Machine machine = Machine();
            TestRom.RunClocks(machine, 400);
            Assert.That(machine.Bus.ReadMemory16(Istr), Is.EqualTo(0xD1), "told also while INTEN keeps it from the processor");
            Assert.That(machine.Bus.ReadMemory16(Intreqr) & Ports, Is.Zero);
            machine.Bus.WriteMemory16(Control, InterruptOn);
            Assert.That(machine.Bus.ReadMemory16(Intreqr) & Ports, Is.EqualTo(Ports));
            Assert.That(ScsiChipDriver.Read(machine, ScsiPort, 0x17), Is.Zero, "status: reset");
            Assert.That(machine.Bus.ReadMemory16(Istr), Is.EqualTo(1));
        }

        [Test]
        public void TheResetBit_ResetsTheScsiChip()
        {
            Amiga3000Machine machine = Settled();
            machine.Bus.WriteMemory16(Control, ResetPorts);
            machine.Bus.WriteMemory16(Control, 0);
            TestRom.RunClocks(machine, 400);
            Assert.That(machine.Bus.ReadMemory16(Istr), Is.EqualTo(0xD1));
        }

        /// <summary>
        /// Commodore's Unix looks at the high half of the word with the chip's own status, byte by byte.
        /// </summary>
        [Test]
        public void TheScsiPorts_AnswerOnTheLowHalfOnly_AndTwice()
        {
            Amiga3000Machine machine = Settled();
            ScsiChipDriver.Write(machine, ScsiPort, 0x01, 0x5A);
            Assert.That(ScsiChipDriver.Read(machine, ScsiPort, 0x01), Is.EqualTo(0x5A));
            machine.Bus.WriteMemory(ScsiPortAgain, 0x01);
            Assert.That(machine.Bus.ReadMemory(Port + 0x42), Is.Zero, "the high half, which does not move on to the next register");
            Assert.That(machine.Bus.ReadMemory(Port + 0x47), Is.EqualTo(0x5A));
            machine.Bus.WriteMemory(ScsiPort + 0x3F80, 0x01);
            Assert.That(machine.Bus.ReadMemory(ScsiPort + 0x3F82), Is.EqualTo(0x5A), "the last repeat");
        }

        [Test]
        public void TheRegisters_KeepWhatIsWritten()
        {
            Amiga3000Machine machine = Settled();
            machine.Bus.WriteMemory32(Port + 0x04, 0x00123456);
            machine.Bus.WriteMemory32(Address, 0x07ABCDEF);
            Assert.That(machine.Bus.ReadMemory32(Port + 0x04), Is.EqualTo(0x00123456u));
            Assert.That(machine.Bus.ReadMemory32(Address), Is.EqualTo(0x07ABCDECu), "the older chip has no two lowest lines");
            machine.Bus.WriteMemory16(Control, InterruptOn);
            Assert.That(machine.Bus.ReadMemory16(Control), Is.EqualTo(InterruptOn));
        }

        /// <summary>
        /// The memory is above the first 16 MB, which only a chip with all 32 address lines reaches.
        /// </summary>
        [TestCase(FastMemory)]
        [TestCase(0x00010000u)]
        public void ABlock_IsWrittenAndReadBack(uint memory)
        {
            byte[] image = ScsiChipDriver.Image();
            Amiga3000Machine machine = Machine();
            Mount(machine, 6, image);
            Settle(machine);
            Transfer(machine, 0x08, 5, InterruptOn, memory);
            for (uint i = 0; i < 512; i++) Assert.That(machine.Bus.ReadMemory(memory + i), Is.EqualTo(image[(5 * 512) + i]), "byte " + i);
            Assert.That(machine.Bus.ReadMemory16(memory + 512), Is.Zero, "and no further");
            Assert.That(machine.Bus.ReadMemory16(Intreqr) & Ports, Is.EqualTo(Ports), "INT2 at the end");

            Transfer(machine, 0x0A, 9, InterruptOn | ToDisk, memory);
            Transfer(machine, 0x08, 9, InterruptOn, memory + 0x1000);
            for (uint i = 0; i < 512; i++) Assert.That(machine.Bus.ReadMemory(memory + 0x1000 + i), Is.EqualTo(image[(5 * 512) + i]), "byte " + i);
        }

        [Test]
        public void Flush_EndsTheTransfer_ButOnlyWhenWritten()
        {
            Amiga3000Machine machine = Settled();
            machine.Bus.WriteMemory16(Start, 0);
            Assert.That(machine.Bus.ReadMemory16(Istr) & 1, Is.Zero, "running");
            machine.Bus.ReadMemory16(Flush);
            Assert.That(machine.Bus.ReadMemory16(Istr) & 1, Is.Zero, "a read does nothing");
            machine.Bus.WriteMemory16(Flush, 0);
            Assert.That(machine.Bus.ReadMemory16(Istr) & 1, Is.EqualTo(1));
        }

        [Test]
        public void SevenAddresses_ForDisksTapesAndCds_AndNoIde()
        {
            Amiga3000Machine machine = Machine();
            Mount(machine, 6, ScsiChipDriver.Image());
            Assert.That(machine.ScsiPort!.GetSCSIDevice(6), Is.Not.Null);
            Assert.That(machine.Storage.Mount("scsi", 7, new MemoryStream(ScsiChipDriver.Image()), "disk.hdf", readOnly: false), Is.False);
            Assert.That(machine.Storage.Mount("ide", 0, new MemoryStream(ScsiChipDriver.Image()), "disk.hdf", readOnly: false), Is.False);
        }

        internal static Amiga3000Machine Machine() => Amiga3000BoardTests.WithMemoryAtZero();

        private static Amiga3000Machine Settled()
        {
            Amiga3000Machine machine = Machine();
            Settle(machine);
            return machine;
        }

        private static void Mount(Amiga3000Machine machine, int id, byte[] image)
        {
            Assert.That(machine.Storage.Mount("scsi", id, new MemoryStream(image), "disk.hdf", readOnly: false), Is.True);

            // These tests are about the transfer: the disk does not refuse their first command
            // with unit attention (ANSI X3.131-1994 7.9, page 83).
            machine.ScsiPort!.GetSCSIDevice(id)!.UnitAttention = false;
        }

        // Takes the interrupt of the reset away.
        private static void Settle(Amiga3000Machine machine)
        {
            TestRom.RunClocks(machine, 400);
            ScsiChipDriver.Read(machine, ScsiPort, 0x17);
        }

        private static void Transfer(Amiga3000Machine machine, byte operation, byte block, int control, uint address)
        {
            machine.Bus.WriteMemory16(Control, (ushort)control);
            machine.Bus.WriteMemory32(Address, address);
            machine.Bus.WriteMemory16(Start, 0);
            ScsiChipDriver.Command(machine, ScsiPort, 6, operation, block);
            TestRom.RunClocks(machine, OneBlock);
            Assert.That(machine.Bus.ReadMemory16(Istr) & 0x50, Is.EqualTo(0x50), "done");
            Assert.That(ScsiChipDriver.Read(machine, ScsiPort, 0x17), Is.EqualTo(0x16), "select and transfer is complete");
            Assert.That(ScsiChipDriver.Read(machine, ScsiPort, 0x0F), Is.Zero, "status of the disk: good");
            machine.Bus.WriteMemory16(Flush, 0);
            machine.Bus.WriteMemory16(Clear, 0);
            machine.Bus.WriteMemory16(Stop, 0);
            // The bus gets free after the command: one interrupt more.
            TestRom.RunClocks(machine, 800);
            Assert.That(ScsiChipDriver.Read(machine, ScsiPort, 0x17), Is.EqualTo(0x85));
        }
    }
}
