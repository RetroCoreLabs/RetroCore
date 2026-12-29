//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Chips.Commodore.Denise;
using RetroCore.Testing;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// Starts Workbench from a floppy and saves what is on the screen.
    /// </summary>
    /// <remarks>
    /// Needs the ROM files as <see cref="Amiga500KickstartPictureTests"/> does, and the disks in the folder
    /// named by <c>AMIGA_TEST_DISKS</c>. The disks are only read; the machine works on a copy in memory.
    /// </remarks>
    [TestFixture]
    [Explicit("Starts Workbench from a real disk, for minutes of emulated time.")]
    public class Amiga500WorkbenchTests
    {
        private const long ClocksPerSecond = 7_093_790;

        // Where the pictures of the disks stand on each Workbench, and the empty rest, where a command window,
        // a requester or a Guru would be. Measured on the saved pictures. Left, top, right, bottom.
        internal static readonly int[] s_iconsRight = { 590, 62, 692, 172 };
        internal static readonly int[] s_restLeft = { 56, 62, 560, 560 };
        internal static readonly int[] s_iconsInWindow = { 58, 82, 180, 292 };
        internal static readonly int[] s_restOfWindow = { 190, 82, 672, 526 };

        private static readonly TestCaseData[] s_starts =
        {
            Start("1.3", 512, s_iconsRight, s_restLeft, "", Workbench13),
            Start("1.2", 512, s_iconsRight, s_restLeft, "", "amiga-workbench/workbench-1.2-r33.56-a500-disk1of2-workbench.adf"),
            Start("1.1", 512, s_iconsRight, s_restLeft, "", "amiga-workbench/workbench-1.1-r31.334-de-disk1of2-workbench.adf"),
            Start("1.0", 512, s_iconsRight, s_restLeft, "", "amiga-workbench/workbench-1.0.adf"),
            // At its first start this disk asks whether to choose a keyboard: Startup-Sequence calls PickMap.
            Start("2.04", 1536, s_iconsInWindow, s_restOfWindow, "0\r", "amiga-workbench/workbench-2.04-r37.67-disk1of4-workbench.adf"),
            Start("3.1", 1536, s_iconsInWindow, s_restOfWindow, "", "amiga-workbench/workbench-3.1-r40.42-m10-disk2of6-workbench.adf"),
            // The FAQ of AmigaOS 3.1.4: icon.library and workbench.library are no longer in the ROM and are on
            // the Install3.1.4 disk.
            Start("3.1.4", 1536, s_iconsInWindow, s_restOfWindow, "", Workbench314, "amigaos-3.1.4/Install3_1_4.adf"),
        };

        private const string Workbench13 = "amiga-workbench/workbench-1.3-r34.20-a500-a2000-gb-disk1of2-workbench.adf";
        private const string Workbench314 = "amigaos-3.1.4/Workbench3_1_4.adf";

        private static TestCaseData Start(string kickstart, int slowRam, int[] icons, int[] rest, string answer, params string[] disks)
            => new TestCaseData(kickstart, slowRam, icons, rest, answer, disks).SetName("Workbench_" + kickstart.Replace('.', '_') + "_Starts");

        /// <summary>
        /// The start ends with only the pictures of the disks on an empty Workbench.
        /// </summary>
        [TestCaseSource(nameof(s_starts))]
        public void WorkbenchStarts(string kickstart, int slowRam, int[] icons, int[] rest, string answer, string[] disks)
        {
            Amiga500Machine machine = new Amiga500Machine(slowRam, Amiga500KickstartPictureTests.Kickstart(kickstart));
            if (disks.Length > 1) machine.ConfigureFromArgs(new[] { "--" + AmigaMachineBase.FloppyDrivesOption + "=" + disks.Length });
            for (int i = 0; i < disks.Length; i++) InsertDisk(machine, disks[i], i);
            RunUntilTheDrivesRest(machine, 240);
            if (answer.Length > 0)
            {
                for (int i = 0; i < answer.Length; i++) machine.TextInput(answer[i]);
                RunUntilTheDrivesRest(machine, 240);
            }
            Assert.That(OtherDots(machine, icons), Is.GreaterThan(1000), "pictures of the disks");
            Assert.That(OtherDots(machine, rest), Is.Zero, "no command window, requester or Guru");
        }

        /// <summary>
        /// A file made by a typed command is on the disk image: AmigaDOS writes whole tracks through Paula.
        /// </summary>
        [Test]
        public void Workbench_1_3_WritesAFile()
        {
            const string text = "RetroCore wrote this";
            Amiga500Machine machine = new Amiga500Machine(512, Amiga500KickstartPictureTests.Kickstart("1.3"));
            MemoryStream disk = InsertDisk(machine, Workbench13);
            // Ctrl-D twice a second stops the start-up script, and its window takes commands.
            for (int i = 0; i < 80; i++)
            {
                TestRom.RunClocks(machine, ClocksPerSecond / 2);
                if (i < 20) continue;
                machine.PressKey(0x63);
                machine.SendKeyCode(0x22);
                TestRom.RunClocks(machine, ClocksPerSecond / 15);
                machine.ReleaseKey(0x63);
            }
            string command = "echo >df0:written \"" + text + "\"\r";
            for (int i = 0; i < command.Length; i++) machine.TextInput(command[i]);
            // AmigaDOS writes its last blocks some seconds after the command.
            TestRom.RunClocks(machine, 25 * ClocksPerSecond);
            OsTestReport.Current!.SaveScreen(machine.Display, "after the command");

            byte[] image = disk.ToArray();
            string copy = Path.Combine(OsTestReport.Current!.EnsureScreenshotFolder(), "written.adf");
            File.WriteAllBytes(copy, image);
            TestContext.Out.WriteLine("Picture: disk " + copy);
            Assert.That(image.AsSpan().IndexOf(System.Text.Encoding.ASCII.GetBytes(text)), Is.GreaterThan(0));
        }

        /// <summary>
        /// The disk alone is not enough on an Amiga 500: the system asks for the disk with icon.library.
        /// </summary>
        /// <remarks>
        /// icon.library is not on the Workbench3.1.4 disk and, as the FAQ of AmigaOS 3.1.4 says, not in the ROM.
        /// </remarks>
        [Test]
        public void Workbench_3_1_4_Alone_AsksForAnotherDisk()
        {
            Amiga500Machine machine = new Amiga500Machine(1536, Amiga500KickstartPictureTests.Kickstart("3.1.4"));
            InsertDisk(machine, Workbench314);
            RunUntilTheDrivesRest(machine, 240);
            Assert.That(OtherDots(machine, new[] { 56, 62, 380, 160 }), Is.GreaterThan(5000), "the requester");
            Assert.That(OtherDots(machine, new[] { 56, 170, 692, 526 }), Is.Zero, "no Workbench window below it");
        }

        // Dots in an area that differ from its last dot, which is background on these screens.
        internal static int OtherDots(AmigaMachineBase machine, int[] area)
        {
            uint[] picture = machine.Display.GetDisplayBuffer()!;
            int width = Denise8362.PictureWidth;
            uint background = picture[((area[3] - 1) * width) + area[2] - 1];
            int dots = 0;
            for (int y = area[1]; y < area[3]; y++)
            {
                for (int x = area[0]; x < area[2]; x++)
                {
                    if (picture[(y * width) + x] != background) dots++;
                }
            }
            return dots;
        }

        // The motor stops some seconds after the last read, so eight quiet seconds is the end of the start.
        internal static void RunUntilTheDrivesRest(AmigaMachineBase machine, int seconds)
        {
            bool used = false;
            int quiet = 0;
            int second = 0;
            int lastChange = 0;
            uint[] before = new uint[Denise8362.PictureWidth * Denise8362.PictureHeight];
            while (second < seconds && quiet < 8)
            {
                TestRom.RunClocks(machine, (long)machine.CpuClockHz);
                second++;
                bool on = false;
                string heads = "";
                for (int i = 0; i < machine.Floppy.DriveCount; i++)
                {
                    on |= machine.Floppy.Drive(i).MotorOn;
                    heads += ", DF" + i + (machine.Floppy.Drive(i).MotorOn ? " turns, cylinder " : " stands, cylinder ") + machine.Floppy.Drive(i).Cylinder;
                }
                TestContext.Out.WriteLine(second + " s: PC " + machine.Processor.State.PC.ToString("X6") + heads);
                used |= on;
                quiet = used && !on ? quiet + 1 : 0;
                uint[] picture = machine.Display.GetDisplayBuffer()!;
                if (!picture.AsSpan(0, before.Length).SequenceEqual(before)) lastChange = second;
                Array.Copy(picture, before, before.Length);
                if (second % 5 == 0) OsTestReport.Current!.SaveScreen(machine.Display, "second " + second);
            }
            string? file = OsTestReport.Current!.SaveScreen(machine.Display, "at rest after " + second + " seconds");
            TestContext.Out.WriteLine("Picture: " + file);
            TestContext.Out.WriteLine("Picture: the last change of the screen was in second " + lastChange);
            Assert.That(quiet, Is.EqualTo(8), "the drives never came to rest");
        }

        /// <summary>
        /// Puts a copy of a disk in a drive; the file itself is only read.
        /// </summary>
        internal static MemoryStream InsertDisk(AmigaMachineBase machine, string disk, int drive = 0)
        {
            string path = DiskPath(disk);
            MemoryStream copy = new MemoryStream(File.ReadAllBytes(path));
            Assert.That(machine.Storage.Mount(AmigaMachineBase.FloppySlot, drive, copy, Path.GetFileName(path), false), Is.True);
            OsTestReport.Current?.Media("DF" + drive, path);
            return copy;
        }

        internal static string DiskPath(string disk)
        {
            string? folder = Environment.GetEnvironmentVariable("AMIGA_TEST_DISKS");
            if (string.IsNullOrEmpty(folder)) Assert.Fail("AMIGA_TEST_DISKS must name the folder with amiga-workbench and amigaos-3.1.4.");
            return Path.Combine(folder!, disk);
        }
    }
}
