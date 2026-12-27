//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using RetroCore.Buses.ATA;
using RetroCore.Testing;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// A real Kickstart 3.1.4 finds the IDE port and reads the disk. Needs the ROM file, as
    /// <see cref="Amiga500KickstartPictureTests"/> does.
    /// </summary>
    [TestFixture]
    [Explicit("Runs a real Kickstart for many emulated seconds.")]
    public class Amiga500IdeKickstartTests
    {
        private const long ClocksPerSecond = 7_093_790;
        private const int FloppyBytes = 901120;

        // Command 20 is READ SECTORS. Kickstart asks for the partition block after block 0 only when it has read block 0 with every byte
        // in its place; without that it goes on to block 2.
        [Test]
        public void Kickstart314_ReadsBlock0_AndFollowsIt()
        {
            byte[] floppy = new byte[FloppyBytes];
            Encoding.ASCII.GetBytes("DOS").CopyTo(floppy, 0);
            List<string> commands = Run(TestHardDisk.WithFloppy(floppy), "--ide=on");
            Assert.That(commands, Has.Some.EqualTo("EC master"), "IDENTIFY");
            Assert.That(commands, Has.Some.EqualTo("20 master block 0"));
            Assert.That(commands, Has.Some.EqualTo("20 master block " + TestHardDisk.PartitionBlock));
            Assert.That(commands, Has.None.EqualTo("20 master block 2"));
        }

        // RDB_LOCATION_LIMIT of devices/hardblocks.h: the rigid disk block is in one of the first 16 blocks.
        [Test]
        public void Kickstart314_LooksForTheRigidDiskBlock_InTheFirst16Blocks()
        {
            List<string> commands = Run(new byte[FloppyBytes], "--ide=on");
            for (int block = 0; block < 16; block++) Assert.That(commands, Has.Some.EqualTo("20 master block " + block));
            Assert.That(commands, Has.None.EqualTo("20 master block 16"));
        }

        [Test]
        public void Kickstart314_WithoutTheOption_DoesNotTouchThePort() => Assert.That(Run(null, "--ide=off"), Is.Empty);

        // The Install disk is only there for icon.library; the system itself comes from the hard disk.
        [Test]
        public void Workbench314_StartsFromTheIdeDisk()
        {
            byte[] floppy = File.ReadAllBytes(Amiga500WorkbenchTests.DiskPath("amigaos-3.1.4/Workbench3_1_4.adf"));
            Amiga500Machine machine = Machine(TestHardDisk.WithFloppy(floppy), "--ide=on", "--" + AmigaMachineBase.FloppyDrivesOption + "=2");
            Amiga500WorkbenchTests.InsertDisk(machine, "amigaos-3.1.4/Install3_1_4.adf", 1);
            List<string> commands = Record(machine);
            int quiet = 0;
            for (int second = 1; second <= 120 && quiet < 10; second++)
            {
                int before = commands.Count;
                TestRom.RunClocks(machine, ClocksPerSecond);
                quiet = before > 0 && commands.Count == before ? quiet + 1 : 0;
                TestContext.Out.WriteLine(second + " s: " + commands.Count + " commands, DF1 cylinder " + machine.Floppy.Drive(1).Cylinder);
                if (second % 5 == 0) OsTestReport.Current!.SaveScreen(machine.Display, "second " + second);
            }
            OsTestReport.Current!.SaveScreen(machine.Display, "at rest");
            TestContext.Out.WriteLine(string.Join(Environment.NewLine, commands));
            Assert.That(commands.Count, Is.GreaterThan(100), "the system is read from the disk");
            Assert.That(Amiga500WorkbenchTests.OtherDots(machine, Amiga500WorkbenchTests.s_iconsInWindow), Is.GreaterThan(1000), "pictures of the disks");
            Assert.That(Amiga500WorkbenchTests.OtherDots(machine, Amiga500WorkbenchTests.s_restOfWindow), Is.Zero, "no command window, requester or Guru");
        }

        private static List<string> Run(byte[]? disk, string option)
        {
            Amiga500Machine machine = Machine(disk, option);
            List<string> commands = Record(machine);
            for (int second = 0; second < 30; second++) TestRom.RunClocks(machine, ClocksPerSecond);
            TestContext.Out.WriteLine(string.Join(Environment.NewLine, commands));
            OsTestReport.Current!.SaveScreen(machine.Display, option);
            return commands;
        }

        private static Amiga500Machine Machine(byte[]? disk, params string[] options)
        {
            Amiga500Machine machine = new Amiga500Machine(1536, Amiga500KickstartPictureTests.Kickstart("3.1.4"));
            machine.ConfigureFromArgs(options);
            if (disk != null) Assert.That(machine.Storage.Mount("ide", 0, new MemoryStream(disk), "test.hdf", readOnly: false), Is.True);
            return machine;
        }

        // Every command the machine gives to a drive, from here on.
        private static List<string> Record(Amiga500Machine machine)
        {
            List<string> commands = new List<string>();
            AtaBus bus = machine.Ide.Bus;
            bus.OnBusActivity += (register, value, isWrite) =>
            {
                if (isWrite && register == AtaRegister.Command) commands.Add(Describe(bus, (byte)value));
            };
            return commands;
        }

        private static string Describe(AtaBus bus, byte command)
        {
            string text = command.ToString("X2") + (bus.SelectedDriveNumber == 0 ? " master" : " slave");
            if (command != (byte)AtaCommand.ReadSectors && command != (byte)AtaCommand.ReadMultiple) return text;
            int head = bus.PeekRegister(AtaRegister.DriveHead);
            if ((head & (int)AtaDeviceHeadBits.Lba) == 0) return text + " by cylinder and head";
            int block = ((head & 15) << 24) | (bus.PeekRegister(AtaRegister.LbaHigh) << 16)
                | (bus.PeekRegister(AtaRegister.LbaMid) << 8) | bus.PeekRegister(AtaRegister.LbaLow);
            int count = bus.PeekRegister(AtaRegister.SectorCount);
            return text + " block " + block + (count == 1 ? "" : ", " + count + " blocks");
        }
    }
}
