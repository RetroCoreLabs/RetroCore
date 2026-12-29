//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// The Amiga 1200 with its real Kickstart ROMs. Needs the files that
    /// <see cref="Amiga500WorkbenchTests"/> needs.
    /// </summary>
    [TestFixture]
    [Explicit("Starts Workbench from a real disk, for minutes of emulated time.")]
    public class Amiga1200WorkbenchTests
    {
        private const string Workbench31 = "amiga-workbench/workbench-3.1-r40.42-m10-disk2of6-workbench.adf";
        private const string Workbench30 = "amiga-workbench/workbench-3.0-r39.29-a1200-a4000-m10-disk2of6-workbench.adf";

        // From the pointer's first place to the picture of the Workbench disk, measured on the saved picture:
        // one step of the mouse is one dot of it, across and down.
        private const int IconRight = 50;
        private const int IconDown = 140;

        private static Amiga1200Machine Machine(string kickstart) =>
            new Amiga1200Machine(Amiga500KickstartPictureTests.Kickstart(kickstart, typeof(Amiga1200Machine)));

        /// <summary>
        /// Red is a colour of the check mark, and nothing before the picture uses it.
        /// </summary>
        [TestCase("3.0")]
        [TestCase("3.1")]
        public void InsertDiskPicture(string kickstart)
        {
            Amiga1200Machine machine = Machine(kickstart);
            for (int second = 1; second <= 10; second++) TestRom.RunClocks(machine, (long)machine.CpuClockHz);
            OsTestReport.Current!.SaveScreen(machine.Display, "after 10 seconds");
            Assert.That(Amiga500KickstartPictureTests.CountDots(machine, 0xFFFF0000u), Is.GreaterThan(200));
        }

        /// <summary>
        /// Workbench starts from a floppy, the pointer follows the mouse, and two clicks open the disk's window.
        /// </summary>
        [TestCase("3.0", Workbench30)]
        [TestCase("3.1", Workbench31)]
        public void WorkbenchStarts_AndTheDiskOpens(string kickstart, string disk)
        {
            Amiga1200Machine machine = Machine(kickstart);
            Amiga500WorkbenchTests.InsertDisk(machine, disk);
            Amiga500WorkbenchTests.RunUntilTheDrivesRest(machine, 120);
            Assert.That(Amiga500WorkbenchTests.OtherDots(machine, Amiga500WorkbenchTests.s_iconsInWindow), Is.GreaterThan(1000), "pictures of the disks");
            Assert.That(Amiga500WorkbenchTests.OtherDots(machine, Amiga500WorkbenchTests.s_restOfWindow), Is.Zero, "no command window, requester or Guru");

            uint intuition = AmigaRealRomInputTests.FindLibrary(machine, "intuition.library");
            machine.MovePointer(IconRight, IconDown, false, false);
            Wait(machine, 0.5);
            (int x, int y) = AmigaRealRomInputTests.Pointer(machine, intuition);
            TestContext.Out.WriteLine($"Pointer at {x},{y}");
            Assert.That(x, Is.GreaterThan(IconRight / 2));
            for (int click = 0; click < 2; click++)
            {
                machine.MovePointer(0, 0, true, false);
                Wait(machine, 0.1);
                machine.MovePointer(0, 0, false, false);
                Wait(machine, 0.1);
            }
            Wait(machine, 20);
            OsTestReport.Current!.SaveScreen(machine.Display, "the disk is open");
            Assert.That(Amiga500WorkbenchTests.OtherDots(machine, Amiga500WorkbenchTests.s_restOfWindow), Is.GreaterThan(5000), "the window of the disk");
        }

        /// <summary>
        /// Workbench starts from a hard disk on the IDE port, with no floppy in the drive.
        /// </summary>
        [Test]
        public void Workbench31_StartsFromTheIdeDisk()
        {
            Amiga1200Machine machine = Machine("3.1");
            byte[] disk = TestHardDisk.WithFloppy(File.ReadAllBytes(Amiga500WorkbenchTests.DiskPath(Workbench31)));
            // Kickstart 3.1 reads by cylinder, head and sector, and takes only the whole cylinders the drive tells of:
            // 16 heads of 63 sectors.
            const int cylinder = 16 * 63 * TestHardDisk.BlockBytes;
            Array.Resize(ref disk, (disk.Length + cylinder - 1) / cylinder * cylinder);
            Assert.That(machine.Storage.Mount("ide", 0, new MemoryStream(disk), "test.hdf", readOnly: false), Is.True);
            Wait(machine, 40);
            OsTestReport.Current!.SaveScreen(machine.Display, "after 40 seconds");
            Assert.That(Amiga500WorkbenchTests.OtherDots(machine, Amiga500WorkbenchTests.s_iconsInWindow), Is.GreaterThan(1000), "pictures of the disks");
            Assert.That(Amiga500WorkbenchTests.OtherDots(machine, Amiga500WorkbenchTests.s_restOfWindow), Is.Zero, "no command window, requester or Guru");
        }

        private static void Wait(Amiga1200Machine machine, double seconds) => TestRom.RunClocks(machine, (long)(seconds * machine.CpuClockHz));
    }
}
