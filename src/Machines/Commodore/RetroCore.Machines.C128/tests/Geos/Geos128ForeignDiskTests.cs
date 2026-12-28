//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using NUnit.Framework;
using RetroCore.Machines.Base;
using RetroCore.Devices.IEC;
using RetroCore.Testing;

namespace RetroCore.Machines.C128.Tests.Geos
{
    /// <summary>
    /// A <c>.d81</c> disk that another program wrote GEOS files onto (not GEOS itself), as
    /// drive B on a real-ROM 1581: GEOS opens it, and a desk accessory (one chain of blocks)
    /// and an application (VLIR, several records) start from it.
    /// </summary>
    /// <remarks>
    /// The disk image is not in the repository and not in the data folder: the test takes its
    /// full path from the environment variable <c>RETROCORE_GEOS_CHECK_D81</c>, copies the
    /// file into the bench's temporary folder and mounts the copy. Written for the check of
    /// 2026-12-26 on a disk made with the RetroIO library that held the 16 files of the GEOS
    /// 128 boot disk in the same order and carried no GEOS mark in its header; the icon
    /// places below are those of that order (128 CONFIGURE third, preference mgr seventh).
    /// </remarks>
    [TestFixture]
    public sealed class Geos128ForeignDiskTests
    {
        // ── Constants ──

        private const string DiskVariable = "RETROCORE_GEOS_CHECK_D81";
        private const string Image = "check.d81";
        private const string FolderVariable = "RETROCORE_GEOS_DISK_FOLDER";

        // Byte 3 of block 18/0 is $80 on a disk the 1571 formatted on both sides: 17 tracks of 21 blocks come before.
        private const int TwoSidedFlagOffset = (17 * 21 * 256) + 3;

        // GEOS's kind of drive B (driveType + 1, $848F; GEOS source, inc/const.inc): 1 = 1541, 2 = 1571, 3 = 1581.
        private const ushort GeosDriveTypeB = 0x848F;

        // GEOS's number of the drive in use (curDrive, $8489 in the GEOS 128 source).
        private const ushort GeosCurDrive = 0x8489;

        // ── Tests ──

        /// <summary>
        /// Opens the disk in the deskTop (a disk without GEOS's mark makes GEOS ask whether to
        /// convert it; YES is clicked and that is said in the report), starts <c>preference mgr</c> from it, then in a second machine
        /// on the same disk copy starts <c>128 CONFIGURE</c> from it.
        /// </summary>
        [Test]
        [Explicit(Geos128DeviceTests.WhyExplicit)]
        public void Geos128_DiskWrittenByAnotherProgram_On1581DriveB_Opens_AndItsProgramsStart()
        {
            string? source = Environment.GetEnvironmentVariable(DiskVariable);
            Assert.That(source, Is.Not.Null.And.Not.Empty, "set the environment variable " + DiskVariable + " to the full path of the .d81 file to check");
            Assert.That(File.Exists(source), Is.True, "the file named by " + DiskVariable + " is not there: " + source);

            string folder;
            Geos128BenchOptions first = Options(source!);
            first.KeepFolder = true;
            using (Geos128Bench bench = new Geos128Bench(first))
            {
                folder = bench.TempFolder;
                try
                {
                    Geos128DeviceTests.BootToDeskTop(bench);
                    OsTestReport? report = OsTestReport.Current;
                    string disk = Path.Combine(bench.TempFolder, Image);
                    List<string> names = Geos128Disk.D81DirectoryNames(disk);
                    bool marked = Geos128Disk.D81IsGeosDisk(disk);
                    report?.Note("The disk before GEOS saw it: " + names.Count.ToString(CultureInfo.InvariantCulture) + " files (" + string.Join(", ", names) + "); GEOS's mark in the header: " + (marked ? "there" : "not there") + ".");

                    OpenTheDisk(bench, "first machine", disk);
                    bool markedAfter = Geos128Disk.D81IsGeosDisk(disk);
                    report?.Note("GEOS's mark in the header of the disk copy after the deskTop opened it (read from the file while the drive may still hold blocks): " + (markedAfter ? "there" : "not there") + ".");

                    // preference mgr: seventh file, third icon of the second row.
                    Geos128ApplicationTests.Open(bench, "preference mgr from the checked disk", Geos128ApplicationTests.IconColumn3, Geos128ApplicationTests.IconRow2, 40);
                }
                finally
                {
                    bench.WriteSamplesToReport();
                }
            }

            Geos128BenchOptions second = Options(source!);
            second.UseFolder = folder;
            second.FileTag = "second-";
            using (Geos128Bench bench = new Geos128Bench(second))
            {
                try
                {
                    Geos128DeviceTests.BootToDeskTop(bench);
                    string disk = Path.Combine(bench.TempFolder, Image);
                    bool marked = Geos128Disk.D81IsGeosDisk(disk);
                    OsTestReport.Current?.Measure("second machine: GEOS's mark in the header of the disk copy, read afresh", "there (the first machine converted it)", marked ? "there" : "not there", marked);
                    OpenTheDisk(bench, "second machine", disk);

                    // 128 CONFIGURE: third file, third icon of the first row.
                    Geos128ApplicationTests.Open(bench, "128 CONFIGURE from the checked disk", Geos128ApplicationTests.IconColumn3, Geos128ApplicationTests.IconRow1, 60);
                }
                finally
                {
                    bench.WriteSamplesToReport();
                    try
                    {
                        Directory.Delete(folder, recursive: true);
                    }
                    catch (IOException)
                    {
                    }
                }
            }
        }

        /// <summary>
        /// A disk that another program made as a GEOS disk, as drive B: GEOS opens it, a file is copied
        /// onto it from the boot disk, and a second machine opens it again. The pictures show whether
        /// GEOS asked to convert it.
        /// </summary>
        /// <remarks>
        /// The disk is taken from the folder that <c>RETROCORE_GEOS_DISK_FOLDER</c> names and never written:
        /// the test works on a copy. The copy as it was at the end goes into the folder <c>after</c> there.
        /// </remarks>
        /// <param name="file">
        /// The name of the image file.
        /// </param>
        /// <param name="kind">
        /// The drive for it.
        /// </param>
        /// <param name="geosType">
        /// GEOS's number of that kind of drive.
        /// </param>
        [TestCase("geos-d64.d64", IecDeviceFactory.KindLle1541, 1)]
        [TestCase("geos-d71.d71", IecDeviceFactory.KindLle1571, 2)]
        [TestCase("geos-d81.d81", IecDeviceFactory.KindLle1581, 3)]
        [Explicit(Geos128DeviceTests.WhyExplicit)]
        public void Geos128_GeosDiskMadeByAnotherProgram_AsDriveB_TakesAFile_AndItIsThereAfterARestart(string file, string kind, int geosType)
        {
            string source = Path.Combine(RequireFolder(), file);
            Assert.That(File.Exists(source), Is.True, "the disk is not there: " + source);

            string folder;
            string copied;
            Geos128BenchOptions first = Options(source, file, kind);
            first.KeepFolder = true;
            using (Geos128Bench bench = new Geos128Bench(first))
            {
                folder = bench.TempFolder;
                try
                {
                    Geos128DeviceTests.BootToDeskTop(bench);
                    RequireDriveType(bench, geosType);
                    string disk = Path.Combine(folder, file);
                    Geos128DeviceTests.OpenDriveB(bench, "first machine");
                    bool untouched = File.ReadAllBytes(disk).AsSpan().SequenceEqual(File.ReadAllBytes(source));
                    OsTestReport.Current?.Note("The disk copy after the deskTop opened it: " + (untouched ? "as before." : "changed."));

                    copied = Geos128Disk.DirectoryNames(Path.Combine(folder, first.DiskFile))[4];
                    Geos128DeviceTests.CopyAFileFromDriveAToDriveB(bench, copied);
                    Geos128DeviceTests.OpenDriveB(bench, "first machine after the copy");
                }
                finally
                {
                    bench.WriteSamplesToReport();
                }
            }

            string after = Path.Combine(folder, file);
            List<string> names = kind == IecDeviceFactory.KindLle1581 ? Geos128Disk.D81DirectoryNames(after) : Geos128Disk.DirectoryNames(after);
            OsTestReport.Current?.Measure("the disk copy read afresh: directory", copied, string.Join(", ", names), names.Contains(copied));
            Keep(after);
            Assert.That(names, Does.Contain(copied), "the copied file is not in the directory");

            Geos128BenchOptions second = Options(source, file, kind);
            second.UseFolder = folder;
            second.FileTag = "second-";
            using (Geos128Bench bench = new Geos128Bench(second))
            {
                try
                {
                    Geos128DeviceTests.BootToDeskTop(bench);
                    Geos128DeviceTests.OpenDriveB(bench, "second machine");
                }
                finally
                {
                    bench.WriteSamplesToReport();
                }
            }
            Geos128DeviceTests.DeleteFolder(folder);
        }

        /// <summary>
        /// GEOS itself makes a GEOS disk of a 1571 disk that the drive's ROM formatted. The image goes into
        /// the folder <c>after</c> of <c>RETROCORE_GEOS_DISK_FOLDER</c>, to compare other programs' disks with.
        /// </summary>
        [Test]
        [Explicit(Geos128DeviceTests.WhyExplicit)]
        public void Geos128_ConvertsA1571Disk_AsDriveB()
        {
            const string file = "converted.d71";
            const int twoSidedBytes = 349696;
            string results = RequireFolder();
            string blank = Path.Combine(results, "unformatted.d71");
            File.WriteAllBytes(blank, new byte[twoSidedBytes]);

            Geos128BenchOptions options = Options(blank, file, IecDeviceFactory.KindLle1571);
            using Geos128Bench bench = new Geos128Bench(options);
            string disk = Path.Combine(bench.TempFolder, file);
            try
            {
                Assert.That(bench.WaitForText("READY.", 20 * Geos128Bench.TicksPerSecond), Is.True, "no READY.");
                // Without burst lines the drive starts as a 1541 and would format one side only.
                const string twoSided = "OPEN15,9,15,\"U0>M1\":CLOSE15\r";
                for (int i = 0; i < twoSided.Length; i++)
                {
                    ((IMatrixKeyboardMachine)bench.Machine).QueueChar(twoSided[i]);
                }
                bench.RunTicks(10 * Geos128Bench.TicksPerSecond);
                bench.Type("HEADER\"SECOND\",I02,D0,U9\r");
                bench.RunTicks(3 * Geos128Bench.TicksPerSecond);
                bench.Type("Y\r");
                bench.RunTicks(150 * Geos128Bench.TicksPerSecond);
                bench.Shot("formatted", "HEADER on device 9, then Y", string.Join(" / ", bench.ReadTextScreen()).Trim());
                byte[] formatted = File.ReadAllBytes(disk);
                Assert.That(formatted[TwoSidedFlagOffset], Is.EqualTo(0x80), "the drive did not format both sides");

                Geos128DeviceTests.BootToDeskTop(bench);
                RequireDriveType(bench, 2);
                Geos128ApplicationTests.Click(bench, 584, 74, 40);
                bench.Shot("convert question", "click on the drive B icon", "see picture");
                Geos128ApplicationTests.Click(bench, 190, 110, 60);
                bench.Shot("converted", "click on YES", "see picture");
                bench.WaitForQuietBus(5 * Geos128Bench.TicksPerSecond, 60 * Geos128Bench.TicksPerSecond);
                Keep(disk);
            }
            finally
            {
                bench.WriteSamplesToReport();
            }
        }

        // ── Private methods ──

        private static string RequireFolder()
        {
            string? folder = Environment.GetEnvironmentVariable(FolderVariable);
            Assert.That(folder, Is.Not.Null.And.Not.Empty, "set the environment variable " + FolderVariable + " to the full path of a folder with the disks to check: geos-d64.d64, geos-d71.d71 and geos-d81.d81. The disks as GEOS leaves them go into its folder after");
            return folder!;
        }

        private static void Keep(string disk)
        {
            string folder = Path.Combine(RequireFolder(), "after");
            Directory.CreateDirectory(folder);
            File.Copy(disk, Path.Combine(folder, Path.GetFileName(disk)), overwrite: true);
        }

        private static void RequireDriveType(Geos128Bench bench, int expected)
        {
            int type = bench.Machine.Peek(GeosDriveTypeB);
            OsTestReport.Current?.Measure("GEOS driveType of drive B ($848F)", expected.ToString(CultureInfo.InvariantCulture), type.ToString(CultureInfo.InvariantCulture), type == expected);
            Assert.That(type, Is.EqualTo(expected), "GEOS took drive B for another kind of drive");
        }

        // A bench on 80 columns with the mouse, and the checked disk's copy in a real-ROM drive
        // as drive B. The copy is made beside the boot disk copy, where the bench looks for it.
        private static Geos128BenchOptions Options(string source, string image = Image, string kind = IecDeviceFactory.KindLle1581)
        {
            Geos128BenchOptions options = new Geos128BenchOptions();
            options.Columns = 80;
            options.SecondDiskFile = image;
            options.SecondDriveKind = kind;
            options.PrepareDisk = bootDiskCopy =>
            {
                Geos128DeviceTests.MouseDriverFirst(bootDiskCopy);
                string copy = Path.Combine(Path.GetDirectoryName(bootDiskCopy)!, image);
                if (!File.Exists(copy))
                {
                    File.Copy(source, copy);
                }
            };
            return options;
        }

        // Clicks the drive B icon. A disk without GEOS's mark in its header makes GEOS ask
        // "This is a NON-GEOS disk Convert it?" (seen 2026-12-26; GEOS's curDrive is 9 already
        // while the question is up, so it does not tell). Whether the question is there is
        // taken from the screen: the part where the box lies differs from the deskTop with
        // drive B's window. With the question up, YES is clicked. Both are written in the
        // report. Fails unless GEOS ends on drive B with its menu bar back.
        private static void OpenTheDisk(Geos128Bench bench, string who, string disk)
        {
            OsTestReport? report = OsTestReport.Current;
            bool marked = Geos128Disk.D81IsGeosDisk(disk);
            Geos128ApplicationTests.Click(bench, 584, 74, 40);
            string? picture = bench.Shot(who + " after the click on drive B", "click on the drive B icon", marked ? "the disk carries GEOS's mark" : "the disk carries no GEOS mark: a convert question is expected");
            report?.Note(who + ": the disk's header " + (marked ? "carries GEOS's mark; no convert question is expected" : "carries no GEOS mark; GEOS asks whether to convert it (see the picture), YES is clicked") + ".");
            if (!marked)
            {
                // YES is the left box of the convert question (place as in the 1581 test).
                Geos128ApplicationTests.Click(bench, 190, 110, 60);
                picture = bench.Shot(who + " after YES", "click on YES", "see picture");
            }
            byte drive = bench.Machine.Peek(GeosCurDrive);
            report?.Measure(who + ": GEOS curDrive after opening drive B", "9", drive.ToString(CultureInfo.InvariantCulture), drive == 9);
            Assert.That(drive, Is.EqualTo(9), who + ": GEOS is not on drive B. Picture: " + picture);
        }
    }
}
