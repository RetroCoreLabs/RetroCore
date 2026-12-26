//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.Media.DiskFiles;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// MS-DOS itself reads files that <see cref="DiskImageFiles"/> wrote onto the FAT16 partition
    /// of a hard-disk image: a file in the root folder and one in a new folder two levels down.
    /// This is the proof that the file system the host code writes is one DOS accepts, not only
    /// one the host code reads back.
    /// </summary>
    /// <remarks>
    /// The disk is a copy of HardDisks/unittest-msdos-6.22-ami486.img (the disk of the MS-DOS 6.22 page,
    /// one bootable FAT16 partition, type 06h, from sector 17), made with
    /// <see cref="DiskImageFiles.CopyWithFiles"/> in the temp folder; the kept image is never
    /// written. It boots on the AMI CS4031 486 board from C:.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class PcAtHardDiskFilesDosTests
    {
        /// <summary>
        /// DOS boots from the copy, TYPE shows the text of the root file, and DIR lists the file
        /// in the new folder with its size.
        /// </summary>
        [Test]
        [Explicit("DOS boot of up to 400 million instructions; needs unittest-msdos-6.22-ami486.img in the PC/AT HardDisks folder")]
        public void MsDos622_ReadsFilesWrittenOntoItsHardDisk()
        {
            string image = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks", "unittest-msdos-6.22-ami486.img");
            Assert.That(File.Exists(image), Is.True, "This test needs the MS-DOS 6.22 hard disk at " + image);
            byte[] note = Encoding.ASCII.GetBytes("WRITTEN BY THE HOST ONTO PARTITION 0\r\n");
            byte[] data = new byte[12345];
            for (int i = 0; i < data.Length; i++)
            {
                data[i] = (byte)(i * 31 + 7);
            }

            string copy = Path.Combine(Path.GetTempPath(), "retrocore-dosfiles-" + Guid.NewGuid().ToString("N") + ".img");
            PcAt486Cs4031Machine machine = AmiCs4031Setup.PreparedBoard("1.44", image);
            try
            {
                DiskImageFiles.CopyWithFiles(image, copy, 0, new[]
                {
                    new DiskImageFileToAdd("\\HOSTNOTE.TXT", note),
                    new DiskImageFileToAdd("\\RCTEST\\DEEP\\DATA.BIN", data),
                });
                File.SetAttributes(copy, FileAttributes.Normal);
                Assert.That(machine.MountHardDiskFile(0, copy), Is.True, "mount the copy as C:");
                machine.Reset();
                string screen = AmiCs4031Setup.RunUntil(machine, "C:\\>", 400);
                Assert.That(screen, Does.Contain("C:\\>"), "DOS prompt. Screen:\n" + screen);

                Type(machine, "TYPE HOSTNOTE.TXT\r");
                screen = AmiCs4031Setup.RunUntil(machine, "ONTO PARTITION 0", 40);
                TestContext.Out.WriteLine("after TYPE:\n" + screen);
                Assert.That(screen, Does.Contain("WRITTEN BY THE HOST ONTO PARTITION 0"), "TYPE shows the file. Screen:\n" + screen);

                Type(machine, "CLS\r");
                AmiCs4031Setup.RunUntil(machine, "C:\\>", 20);
                Type(machine, "DIR \\RCTEST\\DEEP\r");
                screen = AmiCs4031Setup.RunUntil(machine, "bytes free", 40);
                TestContext.Out.WriteLine("after DIR:\n" + screen);
                string line = AmiCs4031Setup.LineWith(screen, "DATA");
                Assert.That(line, Does.Contain("BIN"), "DIR lists DATA.BIN. Screen:\n" + screen);
                Assert.That(line, Does.Contain("12,345"), "with its size. Screen:\n" + screen);
                Assert.That(screen, Does.Not.Contain("File not found"), "Screen:\n" + screen);
            }
            finally
            {
                machine.UnmountHardDisk(0);
                try { File.Delete(copy); } catch (IOException) { }
            }
        }

        // Types the text one character at a time, giving DOS time for each key.
        private static void Type(PcAt486Cs4031Machine machine, string text)
        {
            IInputMachine input = machine;
            for (int i = 0; i < text.Length; i++)
            {
                input.TextInput(text[i]);
                machine.Run(200_000);
            }
        }
    }
}
