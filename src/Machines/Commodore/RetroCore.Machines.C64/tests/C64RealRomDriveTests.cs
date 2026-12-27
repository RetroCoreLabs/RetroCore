//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Machines;
using RetroCore.Devices.IEC;
using RetroCore.Devices.IEC.Lle;
using RetroCore.Devices.IEC.Tests;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// The C64 with disk drives that run their own ROM on their own processor, used from the keyboard.
    /// </summary>
    [TestFixture]
    public sealed class C64RealRomDriveTests
    {
        private const int Slice = 10_000;

        // Three minutes of C64 time: far more than any command here takes.
        private const long CommandLimit = 180L * 985_248;

        private string _folder = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "c64drive_" + Path.GetRandomFileName());
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            Directory.Delete(_folder, true);
        }

        /// <summary>
        /// The directory is listed, a program is saved, loaded again and is in the image file. The
        /// fast LOAD is on, as it is from the start: it must leave these drives to the serial bus.
        /// </summary>
        /// <param name="kind">
        /// The drive.
        /// </param>
        /// <param name="blocksFree">
        /// Free blocks on the disk with its one file, as the drive's ROM counts them.
        /// </param>
        [TestCase(IecDeviceFactory.KindLle1541, 663)]
        [TestCase(IecDeviceFactory.KindLle1571, 663)]
        [TestCase(IecDeviceFactory.KindLle1581, 3159)]
        public void DirectorySaveAndLoad(string kind, int blocksFree)
        {
            RequireRom(kind);
            string image = MakeDisk(kind);
            using C64Machine c64 = C64TestSupport.BuildBootMachine();
            c64.Cpu.TurboMode = true;

            // The built-in drive has a disk with a file of the same name: it must not be the one that answers.
            byte[] wrong = { 0x01, 0x08, 0x00, 0x00 };
            File.WriteAllBytes(Path.Combine(_folder, "ROUNDTRIP.PRG"), wrong);
            Assert.That(c64.MountDrive(_folder), Is.True);
            Assert.That(((IIecBusMachine)c64).AttachIecDevice(8, kind), Is.True, "the drive is attached");
            Assert.That(c64.MountDrive(image), Is.True, "the disk is in the drive");
            WaitFor(c64, "READY.");

            Command(c64, "LOAD\"$\",8");
            string listing = Command(c64, "LIST");
            Assert.That(listing, Does.Contain("\"ON DISK\""));
            Assert.That(listing, Does.Contain(blocksFree + " BLOCKS FREE."));

            Command(c64, "NEW");
            Type(c64, "10 REM MADE HERE\r");
            Assert.That(Command(c64, "SAVE\"ROUNDTRIP\",8"), Does.Not.Contain("ERROR"));
            Command(c64, "NEW");
            Assert.That(Command(c64, "LOAD\"ROUNDTRIP\",8"), Does.Not.Contain("ERROR"));
            Assert.That(Command(c64, "LIST"), Does.Contain("10 REM MADE HERE"));

            // Taking the drive away lets it finish its writes; the file is read afresh.
            Assert.That(((IIecBusMachine)c64).DetachIecDevice(8), Is.True);
            Assert.That(c64.RealRomDrive(0), Is.Null);
            byte[] bytes = File.ReadAllBytes(image);
            byte[]? saved = kind == IecDeviceFactory.KindLle1581
                ? new D81DiskImage(bytes).ReadFile("ROUNDTRIP")
                : new CbmDiskImage(bytes).ReadFile("ROUNDTRIP");
            Assert.That(saved, Is.Not.Null, "the file is in the image");
            Assert.That(Encoding.ASCII.GetString(saved!), Does.Contain("MADE HERE"));
        }

        // The drive ROMs are not in the repository; without them the test fails and names the folder.
        private static void RequireRom(string kind)
        {
            if (kind == IecDeviceFactory.KindLle1541)
                TestRoms.DriveRomBytes(Lle1541Drive.DriveDisplayName, Lle1541Drive.DriveFolderName, Lle1541Drive.RomFileNames, Lle1541Drive.RomImageSize);
            else if (kind == IecDeviceFactory.KindLle1571)
                TestRoms.DriveRomBytes(Lle1571Drive.DriveDisplayName, Lle1571Drive.DriveFolderName, Lle1571Drive.RomFileNames, Lle1571Drive.RomImageSize);
            else
                TestRoms.DriveRomBytes(Lle1581Drive.DriveDisplayName, Lle1581Drive.DriveFolderName, Lle1581Drive.RomFileNames, Lle1581Drive.RomImageSize);
        }

        private string MakeDisk(string kind)
        {
            byte[] file = { 0x01, 0x08, 0x00, 0x00 };
            bool is1581 = kind == IecDeviceFactory.KindLle1581;
            string path = Path.Combine(_folder, is1581 ? "test.d81" : "test.d64");
            byte[] image = is1581 ? D81PhysicalDisk.NewFormattedImage("RETROCORE", "RC") : BlankCbmDisk.Build35();
            File.WriteAllBytes(path, image);
            bool written = is1581 ? new D81DiskImage(image).WriteFile("ON DISK", file) : new CbmDiskImage(image, path).WriteFile("ON DISK", file);
            Assert.That(written, Is.True);
            File.WriteAllBytes(path, image);
            return path;
        }

        // Clears the screen, gives the command and returns the screen when BASIC is READY again.
        private static string Command(C64Machine c64, string command)
        {
            Type(c64, "\u0093" + command + "\r");
            // An old READY. is gone once the typed line is there.
            WaitFor(c64, command);
            return WaitFor(c64, "READY.");
        }

        private static void Type(C64Machine c64, string text)
        {
            for (int i = 0; i < text.Length; i++) ((IMatrixKeyboardMachine)c64).QueueChar(text[i]);
        }

        private static string WaitFor(C64Machine c64, string text)
        {
            long limit = c64.DeviceScheduler!.CurrentTick + CommandLimit;
            while (true)
            {
                string screen = ScreenText(c64);
                if (screen.Contains(text, StringComparison.Ordinal)) return screen;
                Assert.That(c64.DeviceScheduler!.CurrentTick, Is.LessThan(limit), "no " + text + " on the screen:\n" + screen);
                c64.Run(Slice);
            }
        }

        private static string ScreenText(C64Machine c64)
        {
            StringBuilder text = new StringBuilder(1025);
            for (int i = 0; i < 1000; i++)
            {
                int code = c64.Peek((uint)(0x0400 + i)) & 0x7F;
                text.Append((char)(code < 0x20 ? code + 0x40 : code));
                if (i % 40 == 39) text.Append('\n');
            }
            return text.ToString();
        }
    }
}
