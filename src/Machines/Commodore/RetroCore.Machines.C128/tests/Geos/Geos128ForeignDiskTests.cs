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

        // ── Private methods ──

        // A bench on 80 columns with the mouse, and the checked disk's copy in a real-ROM 1581
        // as drive B. The copy is made beside the boot disk copy, where the bench looks for it.
        private static Geos128BenchOptions Options(string source)
        {
            Geos128BenchOptions options = new Geos128BenchOptions();
            options.Columns = 80;
            options.SecondDiskFile = Image;
            options.SecondDriveKind = IecDeviceFactory.KindLle1581;
            options.PrepareDisk = bootDiskCopy =>
            {
                Geos128DeviceTests.MouseDriverFirst(bootDiskCopy);
                string copy = Path.Combine(Path.GetDirectoryName(bootDiskCopy)!, Image);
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
