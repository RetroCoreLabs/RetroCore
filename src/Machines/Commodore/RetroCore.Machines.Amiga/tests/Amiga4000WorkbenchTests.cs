//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using System.IO;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// The Amiga 4000/030 with its real Kickstart ROMs. Needs the files that <see cref="Amiga500WorkbenchTests"/> needs.
    /// </summary>
    [TestFixture]
    [Explicit("Starts Workbench from a real disk, for minutes of emulated time.")]
    public class Amiga4000WorkbenchTests
    {
        private const string Workbench314 = "amigaos-3.1.4/Workbench3_1_4.adf";

        // The FAQ of AmigaOS 3.1.4: icon.library is no longer in the ROM. It is on the Install disk, and not on the
        // Workbench disk.
        private static void InsertTheDiskWithIconLibrary(Amiga4000Machine machine)
        {
            machine.ConfigureFromArgs(new[] { "--" + AmigaMachineBase.FloppyDrivesOption + "=2" });
            Amiga500WorkbenchTests.InsertDisk(machine, "amigaos-3.1.4/Install3_1_4.adf", 1);
        }

        private static Amiga4000Machine Machine(string kickstart) =>
            new Amiga4000Machine(Amiga500KickstartPictureTests.Kickstart(kickstart, typeof(Amiga4000Machine)));

        /// <summary>
        /// Red is a colour of the check mark, and nothing before the picture uses it.
        /// </summary>
        [TestCase("3.0")]
        [TestCase("3.1")]
        [TestCase("3.1-40.70")]
        [TestCase("3.1.4")]
        public void InsertDiskPicture(string kickstart)
        {
            Amiga4000Machine machine = Machine(kickstart);
            for (int second = 1; second <= 10; second++) TestRom.RunClocks(machine, (long)machine.CpuClockHz);
            OsTestReport.Current!.SaveScreen(machine.Display, "after 10 seconds");
            TestContext.Out.WriteLine($"PC {machine.Processor.State.PC:X8}, RAMSEY control {machine.Bus.ReadMemory(0xDE0003):X2}, "
                + $"Fat Gary {machine.Bus.ReadMemory(0xDE0000):X2} {machine.Bus.ReadMemory(0xDE0001):X2} {machine.Bus.ReadMemory(0xDE0002):X2}");
            Assert.That(Amiga500KickstartPictureTests.CountDots(machine, 0xFFFF0000u), Is.GreaterThan(200));
            Assert.That(KickstartMemory.FoundGenlock(machine), Is.False);
            Assert.That(KickstartMemory.ProcessorFlags(machine), Is.EqualTo(0x07), "a 68EC030, no FPU");
        }

        /// <summary>
        /// Workbench starts from a floppy, with either processor, and Kickstart finds all memory of the board.
        /// </summary>
        [TestCase("3.0", Amiga1200WorkbenchTests.Workbench30, "68ec030", 16384)]
        [TestCase("3.1", Amiga1200WorkbenchTests.Workbench31, "68ec030", 16384)]
        [TestCase("3.1", Amiga1200WorkbenchTests.Workbench31, "68030", 4096)]
        [TestCase("3.1", Amiga1200WorkbenchTests.Workbench31, "68ec030", 0)]
        [TestCase("3.1.4", Workbench314, "68ec030", 16384)]
        [TestCase("3.1.4", Workbench314, "68030", 16384)]
        [TestCase("3.1", Amiga1200WorkbenchTests.Workbench31, "68040", 16384)]
        [TestCase("3.1", Amiga1200WorkbenchTests.Workbench31, "68060", 16384)]
        [TestCase("3.1.4", Workbench314, "68040", 16384)]
        [TestCase("3.1.4", Workbench314, "68060", 16384)]
        public void WorkbenchStarts(string kickstart, string disk, string processor, int kilobytes)
        {
            Amiga4000Machine machine = Machine(kickstart);
            machine.ConfigureFromArgs(new[] { "--cpu=" + processor, "--fastram=" + kilobytes });
            Amiga500WorkbenchTests.InsertDisk(machine, disk);
            if (disk == Workbench314) InsertTheDiskWithIconLibrary(machine);
            Stopwatch watch = Stopwatch.StartNew();
            long clocks = machine.Cpu.TotalCycles;
            Amiga500WorkbenchTests.RunUntilTheDrivesRest(machine, 120);
            TestContext.Out.WriteLine($"{(machine.Cpu.TotalCycles - clocks) / watch.Elapsed.TotalSeconds / 1e6:F0} of {machine.CpuClockHz / 1e6:F0} MHz");
            AssertWorkbench(machine, "Workbench with a " + processor + " and " + kilobytes + " KB of fast memory");
            Assert.That(KickstartMemory.FastBytes(machine, out _), Is.EqualTo((uint)kilobytes * 1024));
        }

        /// <summary>
        /// Kickstart knows a 68040 by what it reads back from the cache control register, and then sets that processor up
        /// (3.1 for the Amiga 4000, from $F80C48): the first 16 MB are not cached for data, and its instruction cache is on. It
        /// takes a 68060 for a 68040.
        /// </summary>
        [TestCase("3.0", "68040")]
        [TestCase("3.1", "68040")]
        [TestCase("3.1", "68060")]
        [TestCase("3.1.4", "68040")]
        [TestCase("3.1.4", "68060")]
        public void KickstartKnowsA68040(string kickstart, string processor)
        {
            Amiga4000Machine machine = Machine(kickstart);
            machine.ConfigureFromArgs(new[] { "--cpu=" + processor });
            TestRom.RunClocks(machine, 5 * (long)machine.CpuClockHz);
            Assert.That(KickstartMemory.ProcessorFlags(machine), Is.EqualTo(0x0F), "a 68040");
            Assert.That(machine.Processor.State.DTT0, Is.EqualTo(0x0000_C040u), "the first 16 MB are not cached for data");
            Assert.That(machine.Processor.State.CACR, Is.EqualTo(0x0000_8000u), "the instruction cache is on, the data cache is off");
        }

        /// <summary>
        /// Workbench starts from a hard disk on the IDE port, with no floppy in the first drive.
        /// </summary>
        [TestCase("3.1", Amiga1200WorkbenchTests.Workbench31)]
        [TestCase("3.1.4", Workbench314)]
        public void Workbench_StartsFromTheIdeDisk(string kickstart, string workbench)
        {
            Amiga4000Machine machine = Machine(kickstart);
            if (workbench == Workbench314) InsertTheDiskWithIconLibrary(machine);
            byte[] disk = TestHardDisk.OfWholeCylinders(File.ReadAllBytes(Amiga500WorkbenchTests.DiskPath(workbench)));
            Assert.That(machine.Storage.Mount("ide", 0, new MemoryStream(disk), "test.hdf", readOnly: false), Is.True);
            TestRom.RunClocks(machine, 40 * (long)machine.CpuClockHz);
            AssertWorkbench(machine, "after 40 seconds");
        }

        private static void AssertWorkbench(Amiga4000Machine machine, string title)
        {
            OsTestReport.Current!.SaveScreen(machine.Display, title);
            Assert.That(Amiga500WorkbenchTests.OtherDots(machine, Amiga500WorkbenchTests.s_iconsInWindow), Is.GreaterThan(1000), "pictures of the disks");
            Assert.That(Amiga500WorkbenchTests.OtherDots(machine, Amiga500WorkbenchTests.s_restOfWindow), Is.Zero, "no command window, requester or Guru");
        }
    }
}
