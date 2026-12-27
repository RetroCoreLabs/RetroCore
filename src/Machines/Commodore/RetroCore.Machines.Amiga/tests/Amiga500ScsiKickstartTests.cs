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
using RetroCore.Buses.SCSI;
using RetroCore.Testing;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// A real Kickstart finds the A590, runs its boot ROM and starts from the disk. Needs the files of
    /// <see cref="Amiga500WorkbenchTests"/> and the boot ROMs of the unit in the same store.
    /// </summary>
    [TestFixture]
    [Explicit("Runs a real Kickstart for many emulated seconds.")]
    public class Amiga500ScsiKickstartTests
    {
        private const long ClocksPerSecond = 7_093_790;
        private const string Workbench13 = "amiga-workbench/workbench-1.3-r34.20-a500-a2000-gb-disk1of2-workbench.adf";

        // The disk's blocks 44 and up are the Workbench floppy; no floppy is in the drive.
        [TestCase("6.0", 0)]
        [TestCase("6.6", 0)]
        [TestCase("7.0", 2048)]
        public void Kickstart13_RunsTheRom_AndStartsFromTheDisk(string rom, int kilobytes)
        {
            byte[] disk = TestHardDisk.WithFloppy(File.ReadAllBytes(Amiga500WorkbenchTests.DiskPath(Workbench13)));
            Amiga500Machine machine = Machine(rom, kilobytes, disk);
            List<long> blocks = WatchReads(machine.A590!.GetSCSIDevice(0)!);

            RunUntilTheDiskRests(machine, blocks, 90);

            TestContext.Out.WriteLine("Own ID register " + machine.A590.Scsi.PeekRegister(0).ToString("X2") + ", blocks " + string.Join(" ", blocks));
            Assert.That(machine.Expansion.AddressOf(0), Is.EqualTo(0xE90000), "Kickstart placed the controller");
            if (kilobytes != 0) Assert.That(machine.Expansion.AddressOf(1), Is.EqualTo(0x200000), "and the memory");
            Assert.That(blocks, Has.Some.EqualTo(0L), "the rigid disk block");
            Assert.That(blocks, Has.Some.EqualTo((long)TestHardDisk.PartitionBlock));
            Assert.That(Amiga500WorkbenchTests.OtherDots(machine, Amiga500WorkbenchTests.s_iconsRight), Is.GreaterThan(1000), "pictures of the disks");
            Assert.That(Amiga500WorkbenchTests.OtherDots(machine, Amiga500WorkbenchTests.s_restLeft), Is.Zero, "no command window, requester or Guru");
        }

        // A disk without a rigid disk block: the ROM tries this many blocks from the start. The later ones
        // do the 16 of devices/hardblocks.h.
        [TestCase("6.0", 10)]
        [TestCase("6.6", 16)]
        [TestCase("7.0", 16)]
        public void EmptyDisk_IsSearchedForARigidDiskBlock(string rom, int count)
        {
            Amiga500Machine machine = Machine(rom, 0, new byte[2048 * TestHardDisk.BlockBytes]);
            List<long> blocks = WatchReads(machine.A590!.GetSCSIDevice(0)!);
            for (int second = 0; second < 20; second++) TestRom.RunClocks(machine, ClocksPerSecond);
            TestContext.Out.WriteLine(string.Join(" ", blocks));
            for (long block = 0; block < count; block++) Assert.That(blocks, Has.Some.EqualTo(block));
            Assert.That(blocks, Has.None.GreaterThan((long)count - 1));
        }

        private static Amiga500Machine Machine(string rom, int kilobytes, byte[] disk)
        {
            Amiga500Machine machine = new Amiga500Machine(512, Amiga500KickstartPictureTests.Kickstart("1.3"));
            machine.ConfigureFromArgs(new[] { "--a590=on", "--a590ram=" + kilobytes });
            machine.A590!.SetRom(File.ReadAllBytes(Amiga500WorkbenchTests.DiskPath("../library/Amiga/boards/a590-a2091-" + rom + ".rom")), kilobytes != 0);
            machine.ColdReset();
            Assert.That(machine.Storage.Mount("scsi", 0, new MemoryStream(disk), "test.hdf", readOnly: false), Is.True);
            return machine;
        }

        private static List<long> WatchReads(SCSIFullDevice target)
        {
            List<long> blocks = new List<long>();
            BlockReadDelegate read = target.BlockReadCallback!;
            target.BlockReadCallback = (controller, unit, offset, length) =>
            {
                blocks.Add(offset / TestHardDisk.BlockBytes);
                return read(controller, unit, offset, length);
            };
            return blocks;
        }

        // Eight seconds without a read is the end of the start.
        private static void RunUntilTheDiskRests(Amiga500Machine machine, List<long> blocks, int seconds)
        {
            int quiet = 0;
            int second = 0;
            while (second < seconds && quiet < 8)
            {
                int before = blocks.Count;
                TestRom.RunClocks(machine, ClocksPerSecond);
                second++;
                quiet = before != 0 && blocks.Count == before ? quiet + 1 : 0;
                TestContext.Out.WriteLine(second + " s: PC " + machine.Processor.State.PC.ToString("X6") + ", blocks read " + blocks.Count);
                if (second % 10 == 0) OsTestReport.Current!.SaveScreen(machine.Display, "second " + second);
            }
            OsTestReport.Current!.SaveScreen(machine.Display, "at rest after " + second + " seconds");
            Assert.That(quiet, Is.EqualTo(8), "the disk never came to rest");
        }
    }
}
