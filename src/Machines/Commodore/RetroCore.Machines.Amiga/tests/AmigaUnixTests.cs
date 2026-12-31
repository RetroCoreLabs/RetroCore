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
    /// Amiga Unix from the ready-made disks of amigaux.org. AMIGA_UNIX_DISKS names the folder with the unpacked .img files.
    /// </summary>
    /// <remarks>
    /// The disks are opened as snapshots, so the files stay as they are.
    /// </remarks>
    [TestFixture]
    [Explicit("Starts Unix from a real disk, for minutes of emulated time.")]
    public class AmigaUnixTests
    {
        private const string IdeDisk = "amix-1.1.6-k30-ide-2g.img";

        /// <summary>
        /// The disk for the IDE port on the Amiga 4000 with a full 68030 and a 68882.
        /// </summary>
        [TestCase("3.1", 16384, 300)]
        public void Amiga4000_StartsFromTheIdeDisk(string kickstart, int kilobytes, int seconds)
        {
            Amiga4000Machine machine = new Amiga4000Machine(Amiga500KickstartPictureTests.Kickstart(kickstart, typeof(Amiga4000Machine)));
            machine.ConfigureFromArgs(new[] { "--cpu=68030", "--fpu=68882", "--fastram=" + kilobytes });
            string path = DiskPath(IdeDisk);
            Assert.That(machine.Storage.MountFile("ide", 0, path, readOnly: true), Is.True);
            Assert.That(machine.StorageManager.MountSnapshot("ide0", 0, path), Is.True);
            Watch(machine, seconds);
        }

        // Saves the screen each time it has changed and then stood still for a second.
        private static void Watch(AmigaMachineBase machine, int seconds)
        {
            uint[] before = Array.Empty<uint>();
            bool isSaved = true;
            for (int second = 1; second <= seconds; second++)
            {
                TestRom.RunClocks(machine, (long)machine.CpuClockHz);
                uint[] now = machine.Display.GetDisplayBuffer()!;
                bool isSame = now.AsSpan().SequenceEqual(before);
                if (!isSame) isSaved = false;
                else if (!isSaved)
                {
                    OsTestReport.Current!.SaveScreen(machine.Display, "after " + second + " seconds");
                    isSaved = true;
                }
                before = (uint[])now.Clone();
                if (second % 10 == 0) TestContext.Out.WriteLine($"{second} s: PC {machine.Processor.State.PC:X8} SR supervisor {machine.Processor.State.SupervisorFlag}, stop {machine.Processor.State.StopFlag}");
            }
            OsTestReport.Current!.SaveScreen(machine.Display, "at the end");
        }

        private static string DiskPath(string file)
        {
            string? folder = Environment.GetEnvironmentVariable("AMIGA_UNIX_DISKS");
            if (string.IsNullOrEmpty(folder)) Assert.Fail("AMIGA_UNIX_DISKS must name the folder with the unpacked disks of amigaux.org.");
            return Path.Combine(folder!, file);
        }
    }
}
