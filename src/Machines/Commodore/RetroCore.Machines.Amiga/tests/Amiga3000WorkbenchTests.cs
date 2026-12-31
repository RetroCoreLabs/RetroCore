//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// The Amiga 3000 with its real Kickstart ROMs. Needs the files that <see cref="Amiga500WorkbenchTests"/> needs.
    /// </summary>
    [TestFixture]
    [Explicit("Starts Workbench from a real disk, for minutes of emulated time.")]
    public class Amiga3000WorkbenchTests
    {
        private static Amiga3000Machine Machine(string kickstart) =>
            new Amiga3000Machine(Amiga500KickstartPictureTests.Kickstart(kickstart, typeof(Amiga3000Machine)));

        /// <summary>
        /// Workbench starts from a floppy, and Kickstart finds all memory of the board.
        /// </summary>
        [TestCase("3.1", Amiga1200WorkbenchTests.Workbench31, 16384)]
        [TestCase("3.1", Amiga1200WorkbenchTests.Workbench31, 0)]
        [TestCase("3.1-40.55", Amiga1200WorkbenchTests.Workbench31, 16384)]
        public void WorkbenchStarts(string kickstart, string disk, int kilobytes)
        {
            Amiga3000Machine machine = Machine(kickstart);
            machine.ConfigureFromArgs(new[] { "--fastram=" + kilobytes });
            Amiga500WorkbenchTests.InsertDisk(machine, disk);
            Amiga500WorkbenchTests.RunUntilTheDrivesRest(machine, 120);
            AssertWorkbench(machine, "Workbench with " + kilobytes + " KB of fast memory");
            Assert.That(KickstartMemory.FastBytes(machine, out _), Is.EqualTo((uint)kilobytes * 1024));
        }

        /// <summary>
        /// Workbench starts from a hard disk on the SCSI port, with no floppy in the first drive.
        /// </summary>
        [TestCase(0)]
        [TestCase(6)]
        public void Workbench_StartsFromTheScsiDisk(int address)
        {
            Amiga3000Machine machine = Machine("3.1");
            byte[] disk = TestHardDisk.WithFloppy(File.ReadAllBytes(Amiga500WorkbenchTests.DiskPath(Amiga1200WorkbenchTests.Workbench31)));
            Assert.That(machine.Storage.Mount("scsi", address, new MemoryStream(disk), "test.hdf", readOnly: false), Is.True);
            TestRom.RunClocks(machine, 60 * (long)machine.CpuClockHz);
            AssertWorkbench(machine, "after 60 seconds");
        }

        /// <summary>
        /// The picture that asks for a disk.
        /// </summary>
        [TestCase("2.04")]
        [TestCase("3.1")]
        [TestCase("3.1.4")]
        public void InsertDiskPicture(string kickstart)
        {
            Amiga3000Machine machine = Machine(kickstart);
            TestRom.RunClocks(machine, 15 * (long)machine.CpuClockHz);
            OsTestReport.Current!.SaveScreen(machine.Display, "after 15 seconds");
            TestContext.Out.WriteLine($"PC {machine.Processor.State.PC:X8}");
            Assert.That(Amiga500WorkbenchTests.OtherDots(machine, Amiga500WorkbenchTests.s_iconsInWindow), Is.GreaterThan(200));
            // Commodore's Unix looks at this too, and does not start when the 68030 is taken for a 68020.
            Assert.That(KickstartMemory.ProcessorFlags(machine), Is.EqualTo(0x37), "a 68030 with a 68882");
        }

        private static void AssertWorkbench(Amiga3000Machine machine, string title)
        {
            OsTestReport.Current!.SaveScreen(machine.Display, title);
            Assert.That(Amiga500WorkbenchTests.OtherDots(machine, Amiga500WorkbenchTests.s_iconsInWindow), Is.GreaterThan(1000), "pictures of the disks");
            Assert.That(Amiga500WorkbenchTests.OtherDots(machine, Amiga500WorkbenchTests.s_restOfWindow), Is.Zero, "no command window, requester or Guru");
        }
    }
}
