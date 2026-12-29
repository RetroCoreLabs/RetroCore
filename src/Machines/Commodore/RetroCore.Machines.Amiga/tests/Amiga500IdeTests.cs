//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.ATA;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// The IDE port as an option of the Amiga 500.
    /// </summary>
    [TestFixture]
    public class Amiga500IdeTests
    {
        private const uint Intena = 0xDFF09A;
        private const uint IntenaRepeat = 0xDE109A;
        private const uint Intenar = 0xDFF01C;
        private const uint Intreqr = 0xDFF01E;
        private const uint CiaATimerALow = 0xBFE401;
        private const uint CiaAInterrupt = 0xBFED01;
        private const uint CiaAControlA = 0xBFEE01;
        private const int Ports = 0x0008;

        [Test]
        public void WithoutTheOption_TheRegistersRepeatAndThereIsNoPort()
        {
            Amiga500Machine machine = new Amiga500Machine(512, TestRom.With(0x60FE));
            machine.Bus.WriteMemory16(IntenaRepeat, 0x8008);
            Assert.That(machine.Bus.ReadMemory16(Intenar), Is.EqualTo(0x0008), "$DE109A is INTENA");
            Assert.That(machine.Bus.ReadMemory(0xDA9000), Is.Zero, "nothing answers, and the processor stands in the ROM");
            Assert.That(HasSlot(machine), Is.False);
            Assert.That(HasIdeClock(machine), Is.False);
        }

        [Test]
        public void WithTheOption_ThePortCoversTheRepeat_AndOffPutsItBack()
        {
            Amiga500Machine machine = Machine();
            machine.Bus.WriteMemory16(IntenaRepeat, 0x8008);
            Assert.That(machine.Bus.ReadMemory16(Intenar), Is.EqualTo(0), "$DE109A is not INTENA");
            Assert.That(machine.Bus.ReadMemory(0xDA9000), Is.EqualTo(0));
            Assert.That(HasSlot(machine), Is.True);
            Assert.That(HasIdeClock(machine), Is.True);

            machine.ConfigureFromArgs(new[] { "--ide=off" });
            machine.Bus.WriteMemory16(IntenaRepeat, 0x8008);
            Assert.That(machine.Bus.ReadMemory16(Intenar), Is.EqualTo(0x0008));
            Assert.That(HasSlot(machine), Is.False);
            Assert.That(HasIdeClock(machine), Is.False);
        }

        [Test]
        public void AWrongValue_IsRefused() =>
            Assert.Throws<ArgumentException>(() => new Amiga500Machine(512, TestRom.With(0x60FE)).ConfigureFromArgs(new[] { "--ide=yes" }));

        // The processor writes the command; only the scheduler can then finish it.
        [Test]
        public void MountedImage_IsReadByTheProcessorsCommand_AndUnmounted()
        {
            byte[] image = new byte[32 * 512];
            image[512] = 0x12;
            image[513] = 0x34;
            Amiga500Machine machine = Machine();
            Assert.That(machine.Storage.Mount("ide", 1, new MemoryStream(image), "disk.hdf", readOnly: false), Is.True);

            ReadSector(machine, 0xF0, 1);
            Assert.That(machine.Bus.ReadMemory16(0xDA0000), Is.EqualTo(0x1234));

            Assert.That(machine.Storage.Unmount("ide", 1), Is.True);
            Assert.That(machine.Bus.ReadMemory(0xDA001E), Is.EqualTo(0xFF));
        }

        [Test]
        public void ImageFile_KeepsWhatTheMachineWrites()
        {
            string path = Path.Combine(Path.GetTempPath(), "amiga-ide-" + Guid.NewGuid().ToString("N") + ".hdf");
            File.WriteAllBytes(path, new byte[32 * 512]);
            try
            {
                Amiga500Machine machine = Machine();
                Assert.That(machine.Storage.MountFile("ide", 0, path, readOnly: false), Is.True);
                Issue(machine, 0xE0, 2, AtaCommand.WriteSectors);
                for (int i = 0; i < 256; i++) machine.Bus.WriteMemory16(0xDA0000, 0xCAFE);
                Assert.That(machine.Storage.Unmount("ide", 0), Is.True);

                byte[] after = File.ReadAllBytes(path);
                Assert.That(after[1024], Is.EqualTo(0xCA));
                Assert.That(after[1025], Is.EqualTo(0xFE));
            }
            finally
            {
                File.Delete(path);
            }
        }

        // 16 heads of 63 sectors: a cylinder is 516,096 bytes.
        [TestCase(2 * 516_096, null)]
        [TestCase(1804 * 512, "last 407,552 bytes")]
        [TestCase(32 * 512, "smaller than 516,096 bytes")]
        public void ADiskWithAnUnreadEnd_IsMountedWithAWarning(int bytes, string? warning)
        {
            Amiga500Machine machine = Machine();

            Assert.That(machine.Storage.Mount("ide", 1, new MemoryStream(new byte[bytes]), "disk.hdf", readOnly: false), Is.True);

            Assert.That(machine.MountNote("ide", 1), warning == null ? Is.Null : Does.Contain(warning!));
            Assert.That(machine.MountNote("ide", 0), Is.Null, "the other drive");
            machine.Storage.Unmount("ide", 1);
            Assert.That(machine.MountNote("ide", 1), Is.Null, "the warning goes with the disk");
        }

        [Test]
        public void ATooSmallImage_IsRefused_AndLeavesNoDrive()
        {
            Amiga500Machine machine = Machine();
            Assert.That(machine.Storage.Mount("ide", 0, new MemoryStream(new byte[100]), "small.hdf", readOnly: false), Is.False);
            Assert.That(machine.Ide.Bus.HasDevice(0), Is.False);
        }

        // INT2 is one wire: when the CIA lets go the drive still holds it.
        [Test]
        public void Int2_StaysWhileOneOfTwoPartsHoldsIt()
        {
            Amiga500Machine machine = Machine();
            machine.Storage.Mount("ide", 0, new MemoryStream(new byte[32 * 512]), "disk.hdf", readOnly: false);
            machine.Bus.WriteMemory(0xDAA000, 0x80);
            ReadSector(machine, 0xE0, 0);
            Assert.That(machine.Bus.ReadMemory16(Intreqr) & Ports, Is.EqualTo(Ports), "the drive");

            // Timer A of CIA-A, one shot, one count.
            machine.Bus.WriteMemory(CiaAInterrupt, 0x81);
            machine.Bus.WriteMemory(CiaATimerALow, 1);
            machine.Bus.WriteMemory(CiaATimerALow + 0x100, 0);
            machine.Bus.WriteMemory(CiaAControlA, 0x09);
            TestRom.RunClocks(machine, 200);
            Assert.That(machine.Bus.ReadMemory(CiaAInterrupt) & 0x81, Is.EqualTo(0x81), "the CIA asked too, and has let go now");

            machine.Bus.WriteMemory16(0xDFF09C, Ports);
            Assert.That(machine.Bus.ReadMemory16(Intreqr) & Ports, Is.EqualTo(Ports), "the drive still holds the wire");

            machine.Bus.ReadMemory(0xDA001E);
            machine.Bus.WriteMemory(0xDA9000, 0x7C);
            machine.Bus.WriteMemory16(0xDFF09C, Ports);
            Assert.That(machine.Bus.ReadMemory16(Intreqr) & Ports, Is.EqualTo(0), "all have let go");
        }

        // A ROM that branches to itself, so time passes and nothing else happens.
        private static Amiga500Machine Machine()
        {
            Amiga500Machine machine = new Amiga500Machine(512, TestRom.With(0x60FE));
            machine.ConfigureFromArgs(new[] { "--ide=on" });
            return machine;
        }

        private static void ReadSector(Amiga500Machine machine, byte driveHead, byte sector) =>
            Issue(machine, driveHead, sector, AtaCommand.ReadSectors);

        private static void Issue(Amiga500Machine machine, byte driveHead, byte sector, AtaCommand command)
        {
            machine.Bus.WriteMemory(0xDA001A, driveHead);
            machine.Bus.WriteMemory(0xDA000A, 1);
            machine.Bus.WriteMemory(0xDA000E, sector);
            machine.Bus.WriteMemory(0xDA0012, 0);
            machine.Bus.WriteMemory(0xDA0016, 0);
            machine.Bus.WriteMemory(0xDA001E, (byte)command);
            Assert.That(machine.Bus.ReadMemory(0xDA101A) & 0x80, Is.EqualTo(0x80), "busy at once");
            // The busy time of the shared drive, in clocks of the channel, and one to spare.
            TestRom.RunClocks(machine, (long)(machine.CpuClockHz * (AtaDevice.CommandBusyClocks + 1) / AtaBus.ClockHz));
            Assert.That(machine.Bus.ReadMemory(0xDA101A) & 0x88, Is.EqualTo(0x08), "ready for the data");
        }

        private static bool HasSlot(Amiga500Machine machine)
        {
            IReadOnlyList<StorageSlotDescriptor> slots = machine.Storage.GetSlots();
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].SlotId == "ide") return true;
            }
            return false;
        }

        private static bool HasIdeClock(Amiga500Machine machine) => string.Join("\n", machine.GetSchedulerInfo()).Contains("IDE channel");
    }
}
