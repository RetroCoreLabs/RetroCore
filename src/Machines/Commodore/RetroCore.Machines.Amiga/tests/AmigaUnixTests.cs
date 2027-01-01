//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using RetroCore.Abstractions.Input;
using RetroCore.Testing;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// Amiga Unix from the ready-made disks of amigaux.org, and Commodore's own Unix from its floppies.
    /// </summary>
    /// <remarks>
    /// AMIGA_UNIX_DISKS names the folder with the unpacked .img files, AMIGA_TEST_DISKS the folder that holds
    /// <c>amiga-unix</c> with Commodore's floppies. The disks are opened as snapshots or copied to memory, so the
    /// files stay as they are.
    /// <para>
    /// A disk with Commodore's Unix is made by installing that version from its two floppies and its tape on
    /// an empty disk of 300 MB at SCSI address 6, answering the questions of its first start with the
    /// password <c>amiga1</c> for the system accounts, and shutting it down with <c>shutdown -y -g0 -i0</c>.
    /// The disk named 2.1p2a is the 2.1 disk after Commodore's patch disk: <c>sh /dev/dsk/fd0</c>,
    /// <c>shutdown -y -g0 -iS</c>, <c>/var/patch/apply</c> with the new kernel, <c>shutdown -y -g0 -i6</c>.
    /// </para>
    /// </remarks>
    [TestFixture]
    [Explicit("Starts Unix from a real disk, for minutes of emulated time.")]
    public class AmigaUnixTests
    {
        private const string IdeDisk = "amix-1.1.6-k30-ide-2g.img";
        private const string Boot11 = "amiga-unix/1.1/amix-1.1-boot.adf";
        private const string Root11 = "amiga-unix/1.1/amix-1.1-root.adf";

        private const string RootPassword = "amiga1";
        private const int FloppyBytes = 901_120;

        private static readonly TestCaseData[] s_installed =
        {
            new TestCaseData("amix-2.01-a3000-scsi.img").SetName("Amiga3000_Unix201_StartsFromItsDisk"),
            new TestCaseData("amix-2.03-a3000-scsi.img").SetName("Amiga3000_Unix203_StartsFromItsDisk"),
            new TestCaseData("amix-2.1-a3000-scsi.img").SetName("Amiga3000_Unix21_StartsFromItsDisk"),
            new TestCaseData("amix-2.1p2a-a3000-scsi.img").SetName("Amiga3000_Unix21WithPatchDisk_StartsFromItsDisk"),
        };

        // What a command typed in the Unix shell writes to the first block of the hard disk. Found there, it
        // proves that the system started, read the keyboard, ran a program and wrote to the disk.
        private const string Marker = "RETROCORE-UNIX";

        // Commodore's Unix is installed on the disk at SCSI address 6.
        private const int UnixDisk = 6;

        // The hard disk Unix finds there: empty, and larger than the 78 MB its install script asks for.
        private const int HardDiskBytes = 80 << 20;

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

        /// <summary>
        /// Commodore's Unix 1.1 starts from its two floppies on the Amiga 3000, and a command typed in its shell
        /// writes to the hard disk.
        /// </summary>
        /// <remarks>
        /// No tape of version 1.1 is known, so this version cannot be installed. CTRL-C ends its install script
        /// with a shell: the script on the floppy sets that up itself (<c>trap ... exec /bin/sh -i</c>).
        /// </remarks>
        [Test]
        public void Amiga3000_Unix11_StartsFromItsFloppies()
        {
            Amiga3000Machine machine = new Amiga3000Machine(Amiga500KickstartPictureTests.Kickstart("2.04", typeof(Amiga3000Machine)));
            machine.ConfigureFromArgs(new[] { "--cpu=68030", "--fpu=68882", "--fastram=16384" });
            Assert.That(machine.Storage.Mount("scsi", UnixDisk, new MemoryStream(new byte[HardDiskBytes]), "unix.hdf", readOnly: false), Is.True);
            Amiga500WorkbenchTests.InsertDisk(machine, Boot11);

            // Measured: "Insert ROOT filesystem floppy and press RETURN." is on the screen after 48 seconds.
            RunSeconds(machine, 60);
            OsTestReport.Current!.SaveScreen(machine.Display, "the boot floppy asks for the root floppy");
            Assert.That(machine.Storage.Unmount(AmigaMachineBase.FloppySlot, 0), Is.True);
            Amiga500WorkbenchTests.InsertDisk(machine, Root11);
            RunSeconds(machine, 2);
            machine.TextInput('\r');

            // Measured: the kernel is up and the install script lists the hard disks about 100 seconds later.
            RunSeconds(machine, 130);
            OsTestReport.Current!.SaveScreen(machine.Display, "the install script");
            PressControlC(machine);
            RunSeconds(machine, 10);
            OsTestReport.Current!.SaveScreen(machine.Display, "the shell after CTRL-C");
            Type(machine, "echo " + Marker + " > /dev/dsk/c6d0s0; sync\r");

            bool isWritten = WaitForMarker(machine, 60);
            OsTestReport.Current!.SaveScreen(machine.Display, "after the command");
            Assert.That(isWritten, Is.True, "the command typed in the Unix shell never wrote its text to the hard disk");
        }

        /// <summary>
        /// Commodore's Unix, installed from its tape, starts from its hard disk on the Amiga 3000: root logs in,
        /// and a command typed in the shell writes to a floppy.
        /// </summary>
        /// <param name="image">
        /// The file with the installed disk, in the folder AMIGA_UNIX_DISKS names.
        /// </param>
        [TestCaseSource(nameof(s_installed))]
        public void Amiga3000_StartsCommodoreUnixFromItsDisk(string image)
        {
            Amiga3000Machine machine = new Amiga3000Machine(Amiga500KickstartPictureTests.Kickstart("2.04", typeof(Amiga3000Machine)));
            machine.ConfigureFromArgs(new[] { "--cpu=68030", "--fpu=68882", "--fastram=16384" });
            string path = DiskPath(image);
            Assert.That(machine.Storage.MountFile("scsi", UnixDisk, path, readOnly: true), Is.True);
            Assert.That(machine.StorageManager.MountSnapshot("scsi", UnixDisk, path), Is.True);

            // The floppy goes in when the system is up, so that Kickstart has only the hard disk to start from.
            byte[] floppy = new byte[FloppyBytes];
            bool isIn = false, isWritten = false;

            // Unix waits for a name when its screen stands still. It also stands still for a while during the
            // start, and keys typed then are thrown away when the login program opens the keyboard, so the
            // keys are typed again after each rest until the text is on the floppy.
            for (int attempt = 1; attempt <= 4 && !isWritten; attempt++)
            {
                Assert.That(RunUntilTheScreenRests(machine, 10, 400), Is.True, "the screen never came to rest");
                OsTestReport.Current!.SaveScreen(machine.Display, "at rest, attempt " + attempt);
                if (!isIn)
                {
                    Assert.That(machine.Storage.Mount(AmigaMachineBase.FloppySlot, 0, new MemoryStream(floppy), "empty.adf", false), Is.True);
                    isIn = true;
                    RunSeconds(machine, 3);
                }
                Type(machine, "root\r");
                RunSeconds(machine, 4);
                Type(machine, RootPassword + "\r");
                RunSeconds(machine, 15);
                Type(machine, "echo " + Marker + " > /dev/dsk/fd0; sync\r");
                isWritten = WaitForMarker(machine, floppy, 40);
            }
            OsTestReport.Current!.SaveScreen(machine.Display, "after the command");
            Assert.That(isWritten, Is.True, "the command typed in the Unix shell never wrote its text to the floppy");
        }

        // Runs until the screen has been the same for this many seconds in a row. False when the time is up first.
        private static bool RunUntilTheScreenRests(AmigaMachineBase machine, int restSeconds, int seconds)
        {
            uint[] before = Array.Empty<uint>();
            int same = 0;
            for (int second = 0; second < seconds; second++)
            {
                RunSeconds(machine, 1);
                uint[] now = machine.Display.GetDisplayBuffer()!;
                same = now.AsSpan().SequenceEqual(before) ? same + 1 : 0;
                if (same >= restSeconds) return true;
                before = (uint[])now.Clone();
            }
            return false;
        }

        // Runs a second at a time until the floppy begins with the marker, or the time is up.
        private static bool WaitForMarker(AmigaMachineBase machine, byte[] floppy, int seconds)
        {
            byte[] marker = Encoding.ASCII.GetBytes(Marker);
            for (int second = 0; second <= seconds; second++)
            {
                if (floppy.AsSpan(0, marker.Length).SequenceEqual(marker)) return true;
                if (second < seconds) RunSeconds(machine, 1);
            }
            return false;
        }

        private static void RunSeconds(AmigaMachineBase machine, int seconds)
        {
            TestRom.RunClocks(machine, seconds * (long)machine.CpuClockHz);
        }

        private static void Type(AmigaMachineBase machine, string text)
        {
            for (int i = 0; i < text.Length; i++) machine.TextInput(text[i]);
        }

        // CTRL and C as two real keys, each held for a quarter of a second.
        private static void PressControlC(AmigaMachineBase machine)
        {
            long quarter = (long)machine.CpuClockHz / 4;
            machine.KeyDown(HostKey.LeftCtrl);
            TestRom.RunClocks(machine, quarter);
            machine.KeyDown(HostKey.C);
            TestRom.RunClocks(machine, quarter);
            machine.KeyUp(HostKey.C);
            TestRom.RunClocks(machine, quarter);
            machine.KeyUp(HostKey.LeftCtrl);
        }

        // Runs a second at a time until the first block of the disk begins with the marker, or the time is up.
        // The machine works on its own copy of the disk, so the block is read back from the machine.
        private static bool WaitForMarker(AmigaMachineBase machine, int seconds)
        {
            byte[] marker = Encoding.ASCII.GetBytes(Marker);
            for (int second = 0; second <= seconds; second++)
            {
                byte[] first = machine.StorageManager.ReadBlock("scsi", UnixDisk, 0, marker.Length);
                if (first.AsSpan().SequenceEqual(marker)) return true;
                if (second < seconds) RunSeconds(machine, 1);
            }
            return false;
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
