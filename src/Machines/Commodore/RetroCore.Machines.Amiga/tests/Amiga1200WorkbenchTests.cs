//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Input;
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

        /// <summary>
        /// Kickstart finds the memory cards, gives them their addresses and adds them to its list of free memory,
        /// and Workbench starts with them.
        /// </summary>
        [TestCase(1024, 0x200000u)]
        [TestCase(6144, 0x200000u)]
        [TestCase(8192, 0x200000u)]
        public void Workbench31_FindsTheFastMemory(int kilobytes, uint first)
        {
            Amiga1200Machine machine = Machine("3.1");
            machine.ConfigureFromArgs(new[] { "--fastram=" + kilobytes });
            Amiga500WorkbenchTests.InsertDisk(machine, Workbench31);
            Amiga500WorkbenchTests.RunUntilTheDrivesRest(machine, 120);
            OsTestReport.Current!.SaveScreen(machine.Display, "Workbench with " + kilobytes + " KB of fast memory");
            Assert.That(Amiga500WorkbenchTests.OtherDots(machine, Amiga500WorkbenchTests.s_iconsInWindow), Is.GreaterThan(1000), "pictures of the disks");
            Assert.That(Amiga500WorkbenchTests.OtherDots(machine, Amiga500WorkbenchTests.s_restOfWindow), Is.Zero, "no command window, requester or Guru");

            // exec/execbase.h: MemList is 322 bytes into ExecBase. exec/memory.h, struct MemHeader: next node 0,
            // attributes 14 (MEMF_FAST is 4), lower and upper bound 20 and 24.
            uint lowest = uint.MaxValue;
            uint found = 0;
            uint node = machine.Bus.ReadMemory32(machine.Bus.ReadMemory32(4) + 322);
            for (int i = 0; i < 16 && machine.Bus.ReadMemory32(node) != 0; i++)
            {
                uint lower = machine.Bus.ReadMemory32(node + 20);
                uint upper = machine.Bus.ReadMemory32(node + 24);
                int attributes = machine.Bus.ReadMemory16(node + 14);
                TestContext.Out.WriteLine($"Memory {lower:X6}-{upper:X6}, attributes {attributes:X4}");
                if ((attributes & 4) != 0)
                {
                    lowest = Math.Min(lowest, lower & 0xFFFF0000);
                    // The list entry itself lies in front of the lower bound.
                    found += upper - (lower & 0xFFFF0000);
                }
                node = machine.Bus.ReadMemory32(node);
            }
            Assert.That(lowest, Is.EqualTo(first));
            Assert.That(found, Is.EqualTo((uint)kilobytes * 1024));
        }

        /// <summary>
        /// Kickstart hands out chip memory above 2 MB, and Workbench starts with it.
        /// </summary>
        [TestCase(4096)]
        [TestCase(8192)]
        public void Workbench31_HasTheLargerChipMemory(int kilobytes)
        {
            Amiga1200Machine machine = Machine("3.1");
            machine.ConfigureFromArgs(new[] { "--chipram=" + kilobytes });
            Amiga500WorkbenchTests.InsertDisk(machine, Workbench31);
            Amiga500WorkbenchTests.RunUntilTheDrivesRest(machine, 120);
            OsTestReport.Current!.SaveScreen(machine.Display, "Workbench with " + kilobytes + " KB of chip memory");
            Assert.That(Amiga500WorkbenchTests.OtherDots(machine, Amiga500WorkbenchTests.s_iconsInWindow), Is.GreaterThan(1000), "pictures of the disks");
            Assert.That(Amiga500WorkbenchTests.OtherDots(machine, Amiga500WorkbenchTests.s_restOfWindow), Is.Zero, "no command window, requester or Guru");

            uint entry = machine.Bus.ReadMemory32(machine.Bus.ReadMemory32(4) + 322);
            uint free = machine.Bus.ReadMemory32(entry + 28);
            TestContext.Out.WriteLine($"Memory to {machine.Bus.ReadMemory32(entry + 24):X6}, {free / 1024} KB free");
            Assert.That(machine.Bus.ReadMemory16(entry + 14) & 2, Is.EqualTo(2), "chip memory");
            Assert.That(machine.Bus.ReadMemory32(entry + 24), Is.EqualTo((uint)kilobytes * 1024));
            Assert.That(free, Is.GreaterThan((uint)(kilobytes - 1024) * 1024));
        }

        /// <summary>
        /// Kickstart runs the program and the driver in the ROM of the Blizzard 1230 IV. The driver finds all of the card's
        /// memory, puts Kickstart into it, and Workbench starts.
        /// </summary>
        /// <remarks>
        /// Needs <c>blizzard-1230-iv.rom</c> in the ROMs folder beside the Kickstarts.
        /// </remarks>
        [TestCase(1)]
        [TestCase(16)]
        [TestCase(128)]
        public void Workbench31_StartsWithTheBlizzard1230(int megabytes)
        {
            byte[] kickstart = Amiga500KickstartPictureTests.Kickstart("3.1", typeof(Amiga1200Machine));
            Amiga1200Machine machine = Amiga1200ProcessorCardTests.WithCard(
                megabytes, kickstart, Amiga500KickstartPictureTests.Kickstart("blizzard-1230-iv.rom", typeof(Amiga1200Machine)));
            Amiga500WorkbenchTests.InsertDisk(machine, Workbench31);
            Stopwatch watch = Stopwatch.StartNew();
            long clocks = machine.Cpu.TotalCycles;
            Amiga500WorkbenchTests.RunUntilTheDrivesRest(machine, 120);
            TestContext.Out.WriteLine($"{(machine.Cpu.TotalCycles - clocks) / watch.Elapsed.TotalSeconds / 1e6:F0} of 50 MHz, Kickstart in memory: {machine.Blizzard!.IsKickstartInMemory}");
            OsTestReport.Current!.SaveScreen(machine.Display, "Workbench with a Blizzard 1230 IV, " + megabytes + " MB");

            // exec/execbase.h and exec/memory.h, as in Workbench31_FindsTheFastMemory. The driver adds its memory with
            // attributes 5 (fast, any program) and priority 10.
            uint found = 0;
            uint node = machine.Bus.ReadMemory32(machine.Bus.ReadMemory32(4) + 322);
            for (int i = 0; i < 16 && machine.Bus.ReadMemory32(node) != 0; i++)
            {
                uint lower = machine.Bus.ReadMemory32(node + 20);
                uint upper = machine.Bus.ReadMemory32(node + 24);
                int attributes = machine.Bus.ReadMemory16(node + 14);
                TestContext.Out.WriteLine($"Memory {lower:X8}-{upper:X8}, attributes {attributes:X4}, priority {(sbyte)machine.Bus.ReadMemory(node + 9)}");
                if ((attributes & 4) != 0) found += upper - (lower & 0xFFFF0000);
                node = machine.Bus.ReadMemory32(node);
            }
            uint mapped = machine.Blizzard.IsKickstartInMemory ? 512u * 1024 : 0;
            Assert.That(found, Is.EqualTo(((uint)megabytes * 1024 * 1024) - mapped));
            Assert.That(Amiga500WorkbenchTests.OtherDots(machine, Amiga500WorkbenchTests.s_iconsInWindow), Is.GreaterThan(1000), "pictures of the disks");
            Assert.That(Amiga500WorkbenchTests.OtherDots(machine, Amiga500WorkbenchTests.s_restOfWindow), Is.Zero, "no command window, requester or Guru");
        }

        /// <summary>
        /// The key 2, held down at the start, makes the card's program switch the card off. Kickstart then runs on the 68EC020.
        /// </summary>
        [Test]
        public void Key2_SwitchesTheBlizzard1230Off_UntilThePowerIsOff()
        {
            byte[] kickstart = Amiga500KickstartPictureTests.Kickstart("3.1", typeof(Amiga1200Machine));
            Amiga1200Machine machine = Amiga1200ProcessorCardTests.WithCard(
                16, kickstart, Amiga500KickstartPictureTests.Kickstart("blizzard-1230-iv.rom", typeof(Amiga1200Machine)));
            machine.KeyDown(HostKey.D2);
            for (int tenth = 0; tenth < 100 && machine.Blizzard != null; tenth++) Wait(machine, 0.1);
            Assert.That(machine.Blizzard, Is.Null, "the card is off");
            machine.KeyUp(HostKey.D2);
            Wait(machine, 10);
            OsTestReport.Current!.SaveScreen(machine.Display, "started on the 68EC020");
            Assert.That(machine.Processor.Level, Is.EqualTo(CPU.MC68K.CpuLevel.M68020));
            Assert.That(Amiga500KickstartPictureTests.CountDots(machine, 0xFFFF0000u), Is.GreaterThan(200), "the picture that asks for a disk");

            machine.ColdReset();
            Wait(machine, 10);
            Assert.That(machine.Processor.Level, Is.EqualTo(CPU.MC68K.CpuLevel.M68030));
            Assert.That(Amiga500KickstartPictureTests.CountDots(machine, 0xFFFF0000u), Is.GreaterThan(200), "the picture again");
        }

        /// <summary>
        /// Kickstart starts the driver on the folder drive's card, and the folder is a disk on the Workbench.
        /// </summary>
        [Test]
        public void Workbench31_ShowsAFolder()
        {
            string home = Path.Combine(Path.GetTempPath(), "retrocore-folder-" + Guid.NewGuid().ToString("N"));
            string folder = Path.Combine(home, "Shown");
            Directory.CreateDirectory(folder);
            try
            {
                Amiga1200Machine machine = Machine("3.1");
                machine.FolderChangesHome = Path.Combine(home, "Saves");
                Assert.That(machine.Storage.MountFile("folder", 0, folder, false), Is.True);
                machine.Reset();
                Amiga500WorkbenchTests.InsertDisk(machine, Workbench31);
                Amiga500WorkbenchTests.RunUntilTheDrivesRest(machine, 120);
                OsTestReport.Current!.SaveScreen(machine.Display, "the folder beside the floppy");
                Assert.That(Amiga500WorkbenchTests.OtherDots(machine, Amiga500WorkbenchTests.s_restOfWindow), Is.Zero, "no command window, requester or Guru");

                // The card's register with the volume's node: struct DosList has the next node at 0 and the process at 8.
                uint volume = machine.Bus.ReadMemory32(machine.Expansion.AddressOf(0) + Folders.FolderDriveRom.VolumeRegister);
                Assert.That(machine.Bus.ReadMemory32(volume + 8), Is.Not.Zero, "the handler runs");
                Assert.That(machine.Bus.ReadMemory32(volume), Is.Not.Zero, "the volume is in the list of AmigaDOS");
                machine.Storage.Unmount("folder", 0);
                machine.Reset();
            }
            finally
            {
                Directory.Delete(home, true);
            }
        }

        private static void Wait(Amiga1200Machine machine, double seconds) => TestRom.RunClocks(machine, (long)(seconds * machine.CpuClockHz));
    }
}
