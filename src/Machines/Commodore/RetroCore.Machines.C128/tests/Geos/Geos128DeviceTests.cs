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
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Printing;
using RetroCore.Devices.IEC;
using RetroCore.Testing;

namespace RetroCore.Machines.C128.Tests.Geos
{
    /// <summary>
    /// GEOS 128 with the devices around the machine: the 1351 mouse, writing to the disk, the
    /// RAM expansion, the 40/80 switch, a second disk, the printer. Every test boots GEOS from a
    /// copy of the real disk set, works it by hand (mouse and keys) and writes a report with
    /// pictures. What each test found is written down in GEOS128.md.
    /// </summary>
    [TestFixture]
    public sealed class Geos128DeviceTests
    {
        // ── Constants ──

        // Convert files in Machines/C128/Disks/GEOS128-extras (not on the GEOS 128 disks).
        private const string GeoRamBootFile = "GR71128.CVT";
        private const string GeoRamConfigureFile = "CONGR128.CVT";
        private const string CmdHdConfigureFile = "CONHD128.CVT";

        // Where the RAM 1571 box of drive B is, dots from the top of the 80-column screen, in
        // the standard 128 CONFIGURE and in 128 CONFIGURE_r. Read off each program's own
        // picture (2026-12-26): the first has its five rows of drive B at about 29, 43, 57,
        // 71 and 85, the second at about 28, 40, 52, 64 and 76. A click at 86 in CONFIGURE_r
        // lands below the last box and changes nothing (seen: driveType of drive B stayed 0).
        private const int StandardConfigureRamDiskBoxY = 86;
        private const int GeoRamConfigureRamDiskBoxY = 77;

        // Where the item quit is in the file menu, dots from the top. The standard 128
        // CONFIGURE has two items, save configuration and quit, quit at 34. 128 CONFIGURE_r
        // has three: save configuration, CONFIGURE info (at 34; it opens a box with the
        // program's name and makers) and quit at 48. Read off the picture of the open menu
        // of each program (2026-12-26; the tests keep that picture as "file menu").
        private const int StandardConfigureQuitItemY = 34;
        private const int GeoRamConfigureQuitItemY = 48;

        internal const string WhyExplicit = "Long: boots GEOS 128 from the real disk set in a real-ROM drive and works it with the mouse. Needs the C128 and drive ROMs and the GEOS 128 disks in the data folder.";

        private const string JoystickDriver = "128 JOYSTICK";
        private const string MouseDriver = "128 COMM 1351";

        // The geoWrite tests: the document's name as GEOS stores it (typed unshifted), the
        // line typed into it, and the class name geoWrite gives its documents (read from the
        // document ReadMe128 on the applications disk).
        private const string Document = "test";
        private const string TypedText = "hello from retrocore";
        private const string WriteImageClass = "Write Image V2.1";

        // GEOS curDrive: the device number of the drive in use (GEOS source, inc/geossym.inc).
        private const uint GeosCurDrive = 0x8489;

        // ramExpSize: the RAM expansion's size in 64 KB blocks; driveType of drive B (one byte
        // per drive A to D from $848E; bit 7 = RAM disk, low bits 2 = 1571). GEOS source,
        // inc/geossym.inc.
        private const uint GeosRamExpSize = 0x88C3;
        private const uint GeosDriveTypeB = 0x848F;
        private const byte GeosRam1571 = 0x82;

        // sysRAMFlg: what GEOS uses the RAM expansion for (GEOS source, inc/kernal.inc).
        private const uint GeosSysRamFlg = 0x88C4;

        // The inside of the deskTop's disk window on the 80-column screen, in GEOS screen
        // dots: the line with the file count and the file icons below it (from the pictures
        // of 2026-12-26: the window spans x 18 to 526 and y 28 to 142).
        private const int DriveWindowLeft = 20;
        private const int DriveWindowTop = 30;
        private const int DriveWindowWidth = 500;
        private const int DriveWindowHeight = 108;

        // ── Tests ──

        /// <summary>
        /// The 1351 mouse works GEOS: on a disk copy where the mouse driver <c>128 COMM 1351</c>
        /// stands before <c>128 JOYSTICK</c> in the directory, the mouse in control port 1 moves
        /// the pointer to a chosen place, a click selects a file icon, and a click on the word
        /// <c>geos</c> opens the menu.
        /// </summary>
        /// <remarks>
        /// The disk copy is changed before the boot: the two driver files change places in the
        /// directory (<see cref="Geos128Disk.SwapDirectoryEntries"/>), which is what "select
        /// input" does on a real machine ("Moves a selected input device ... to the default
        /// position", GEOS 2.0 manual addendum, Appendix B).
        /// </remarks>
        [Test]
        [Explicit(WhyExplicit)]
        public void Geos128_Mouse1351_MovesThePointer_SelectsAnIcon_OpensTheGeosMenu_80Columns()
        {
            Geos128BenchOptions options = new Geos128BenchOptions();
            options.Columns = 80;
            options.PrepareDisk = MouseDriverFirst;
            using Geos128Bench bench = new Geos128Bench(options);
            try
            {
                BootToDeskTop(bench);
                OsTestReport? report = OsTestReport.Current;

                // 1. Move: from where the boot leaves the pointer to the middle of the grey
                // area under the disk window.
                const int toX = 320;
                const int toY = 170;
                int fromX = bench.PointerX;
                int fromY = bench.PointerY;
                uint oldPlaceBefore = bench.PartChecksum(fromX, fromY, 16, 16);
                uint newPlaceBefore = bench.PartChecksum(toX, toY, 16, 16);
                bool arrived = bench.MovePointerTo(toX, toY);
                bench.RunTicks(Geos128Bench.TicksPerSecond / 2);
                uint oldPlaceAfter = bench.PartChecksum(fromX, fromY, 16, 16);
                uint newPlaceAfter = bench.PartChecksum(toX, toY, 16, 16);
                string? moved = bench.Shot("mouse moved", "mouse moved until GEOS's pointer position was (" + toX + "," + toY + ")",
                    arrived ? "pointer there" : "pointer NOT there");
                report?.Measure("GEOS pointer position after the mouse movement", "(" + toX + "," + toY + ")",
                    "(" + bench.PointerX.ToString(CultureInfo.InvariantCulture) + "," + bench.PointerY.ToString(CultureInfo.InvariantCulture) + "), was ("
                    + fromX.ToString(CultureInfo.InvariantCulture) + "," + fromY.ToString(CultureInfo.InvariantCulture) + ") after the boot", arrived);
                report?.Measure("picture where the pointer was", "changed (the pointer shape is gone)", Change(oldPlaceBefore, oldPlaceAfter), oldPlaceAfter != oldPlaceBefore);
                report?.Measure("picture where the pointer is now", "changed (the pointer shape is drawn)", Change(newPlaceBefore, newPlaceAfter), newPlaceAfter != newPlaceBefore);
                Assert.That(arrived, Is.True, "the mouse did not bring GEOS's pointer to (" + toX + "," + toY + "): it is at ("
                    + bench.PointerX + "," + bench.PointerY + "). With the joystick driver loaded the mouse moves nothing. Picture: " + moved);
                Assert.That(oldPlaceAfter, Is.Not.EqualTo(oldPlaceBefore), "the picture at the pointer's old place did not change. Picture: " + moved);
                Assert.That(newPlaceAfter, Is.Not.EqualTo(newPlaceBefore), "no pointer shape was drawn at the new place. Picture: " + moved);

                // 2. Click on the icon of 128 DESKTOP: the line under the window title counts
                // the selected files ("0 selected" on the boot picture).
                uint selectedBefore = bench.PartChecksum(120, 28, 110, 12);
                Assert.That(bench.MovePointerTo(440, 56), Is.True, "the pointer did not reach the 128 DESKTOP icon");
                bench.MouseClick();
                bench.RunTicks(Geos128Bench.TicksPerSecond);
                uint selectedAfter = bench.PartChecksum(120, 28, 110, 12);
                string? clicked = bench.Shot("icon clicked", "left button clicked on the icon of 128 DESKTOP at (440,56)",
                    selectedAfter != selectedBefore ? "the count of selected files changed" : "the count of selected files did not change");
                report?.Measure("the text '0 selected' after the click on an icon", "changed", Change(selectedBefore, selectedAfter), selectedAfter != selectedBefore);
                Assert.That(selectedAfter, Is.Not.EqualTo(selectedBefore), "the click on the icon selected nothing. Picture: " + clicked);

                // 3. Click on the word geos: the menu drops down under it.
                uint underGeosBefore = bench.PartChecksum(0, 14, 96, 86);
                Assert.That(bench.MovePointerTo(16, 6), Is.True, "the pointer did not reach the word geos");
                bench.MouseClick();
                bench.RunTicks(Geos128Bench.TicksPerSecond);
                uint underGeosAfter = bench.PartChecksum(0, 14, 96, 86);
                string? menu = bench.Shot("geos menu", "left button clicked on the word geos at (16,6)",
                    underGeosAfter != underGeosBefore ? "the picture under 'geos' changed" : "the picture under 'geos' did not change");
                report?.Measure("picture under the word geos after the click", "changed (the menu)", Change(underGeosBefore, underGeosAfter), underGeosAfter != underGeosBefore);
                Assert.That(underGeosAfter, Is.Not.EqualTo(underGeosBefore), "the click on geos opened no menu. Picture: " + menu);
                report?.Measure("drive switched to writing during the whole run", "0 times", bench.DriveWriteSwitches.ToString(CultureInfo.InvariantCulture) + " times", bench.DriveWriteSwitches == 0);
            }
            finally
            {
                bench.WriteSamplesToReport();
            }
        }

        /// <summary>
        /// The first write GEOS makes to its disk, and proof that it is in the image file:
        /// with the joystick driver the disk comes with, "select input" (Commodore key + I)
        /// is told to use <c>128 COMM 1351</c>; GEOS moves that file to the first place among
        /// the input drivers in the directory. A second machine started from the same disk
        /// copy then has the mouse driver running without being told: the mouse moves the
        /// pointer.
        /// </summary>
        [Test]
        [Explicit(WhyExplicit)]
        public void Geos128_SelectInput_WritesTheChoiceToDisk_AndTheNextBootUsesTheMouse()
        {
            string folder;
            Geos128BenchOptions first = new Geos128BenchOptions();
            first.Columns = 80;
            first.KeepFolder = true;

            // No mouse in the first machine: its user has a joystick only (control port 1).
            first.MachineArgs = new[] { "--mouse=none" };
            using (Geos128Bench bench = new Geos128Bench(first))
            {
                folder = bench.TempFolder;
                try
                {
                    BootToDeskTop(bench);
                    OsTestReport? report = OsTestReport.Current;
                    string disk = BootDisk(bench);
                    int joystickPlace = Geos128Disk.PlaceOf(disk, JoystickDriver);
                    int mousePlace = Geos128Disk.PlaceOf(disk, MouseDriver);
                    Assert.That(joystickPlace, Is.LessThan(mousePlace), "the disk copy starts with the joystick driver before the mouse driver");
                    int writesAfterBoot = bench.DriveWriteSwitches;

                    // Commodore key + I: "select input" (GEOS manual, "Step 3: Activate Your Mouse").
                    uint boxBefore = bench.PartChecksum(140, 36, 380, 100);
                    bench.PressWith(HostKey.Tab, HostKey.I);
                    bool box = bench.WaitForPartChange(140, 36, 380, 100, boxBefore, 10 * Geos128Bench.TicksPerSecond);
                    bench.RunTicks(Geos128Bench.TicksPerSecond);
                    string? boxPicture = bench.Shot("select input box", "Commodore key + I", box ? "a box opened" : "no box opened");
                    Assert.That(box, Is.True, "Commodore key + I opened no box. Picture: " + boxPicture);

                    // The second name in the list is 128 COMM 1351 (looked at on the picture of
                    // the run of 2026-12-26; the directory check below fails if it is not).
                    Assert.That(bench.JoystickPointerTo(200, 60), Is.True, "the joystick did not bring the pointer onto the second name");
                    uint listBefore = bench.PartChecksum(150, 40, 232, 40);
                    bench.JoystickClick();
                    bench.RunTicks(Geos128Bench.TicksPerSecond);
                    uint listAfter = bench.PartChecksum(150, 40, 232, 40);
                    string? picked = bench.Shot("driver picked", "joystick button on the second name of the list",
                        listAfter != listBefore ? "the list changed (another name is marked)" : "the list did not change");
                    Assert.That(listAfter, Is.Not.EqualTo(listBefore), "the click on the second name marked nothing. Picture: " + picked);

                    Assert.That(bench.JoystickPointerTo(432, 114), Is.True, "the joystick did not bring the pointer onto OK");
                    bench.JoystickClick();
                    bool rest = bench.RunToRest(90 * Geos128Bench.TicksPerSecond);
                    string? afterOk = bench.Shot("after OK", "joystick button on OK", rest ? "at rest" : "still busy after 90 s");

                    // What the drive did.
                    int writes = bench.DriveWriteSwitches - writesAfterBoot;
                    report?.Measure("drive switched its head to writing after OK", "at least once", writes.ToString(CultureInfo.InvariantCulture) + " times, first at "
                        + (bench.FirstWriteTicks / (double)Geos128Bench.TicksPerSecond).ToString("F2", CultureInfo.InvariantCulture) + " s with the drive's processor at $"
                        + bench.FirstWriteDrivePc.ToString("X4", CultureInfo.InvariantCulture), writes > 0);
                    report?.Measure("drive switched to writing during the boot", "0 times", writesAfterBoot.ToString(CultureInfo.InvariantCulture) + " times", writesAfterBoot == 0);

                    // What is in the image file now.
                    List<string> changed = Geos128Disk.ChangedSectors(disk, Path.Combine(Geos128Bench.DiskSetFolder(), Geos128Bench.SystemDisk));
                    report?.Note("Sectors of the image file that differ from the original disk after \"select input\": " + (changed.Count == 0 ? "none" : string.Join(", ", changed)));
                    report?.Note("Directory order in the image file after \"select input\": " + string.Join(", ", Geos128Disk.DirectoryNames(disk)));
                    int mousePlaceAfter = Geos128Disk.PlaceOf(disk, MouseDriver);
                    int joystickPlaceAfter = Geos128Disk.PlaceOf(disk, JoystickDriver);
                    bool movedOnDisk = mousePlaceAfter == joystickPlace && joystickPlaceAfter == mousePlace;
                    report?.Measure("places of the two drivers in the directory of the image file",
                        MouseDriver + " at " + joystickPlace.ToString(CultureInfo.InvariantCulture) + ", " + JoystickDriver + " at " + mousePlace.ToString(CultureInfo.InvariantCulture) + " (they change places)",
                        MouseDriver + " at " + mousePlaceAfter.ToString(CultureInfo.InvariantCulture) + ", " + JoystickDriver + " at " + joystickPlaceAfter.ToString(CultureInfo.InvariantCulture), movedOnDisk);
                    Assert.That(writes, Is.GreaterThan(0), "the drive never switched to writing after OK. Picture: " + afterOk);
                    Assert.That(movedOnDisk, Is.True, "the image file does not have the mouse driver in the joystick driver's place. Directory: "
                        + string.Join(", ", Geos128Disk.DirectoryNames(disk)));
                }
                catch
                {
                    DeleteFolder(folder);
                    throw;
                }
                finally
                {
                    bench.WriteSamplesToReport();
                }
            }

            // The second machine: same disk copies, a mouse in control port 1 (the default).
            Geos128BenchOptions second = new Geos128BenchOptions();
            second.Columns = 80;
            second.UseFolder = folder;
            second.FileTag = "second-";
            using (Geos128Bench bench = new Geos128Bench(second))
            {
                try
                {
                    BootToDeskTop(bench);
                }
                finally
                {
                    bench.WriteSamplesToReport();
                }
                const int toX = 320;
                const int toY = 170;
                bool arrived = bench.MovePointerTo(toX, toY);
                bench.RunTicks(Geos128Bench.TicksPerSecond / 2);
                string? moved = bench.Shot("second machine mouse moved", "second machine, same disk copy: mouse moved towards (" + toX + "," + toY + ")",
                    arrived ? "pointer there" : "pointer NOT there");
                OsTestReport.Current?.Measure("second machine: GEOS pointer position after the mouse movement", "(" + toX + "," + toY + ")",
                    "(" + bench.PointerX.ToString(CultureInfo.InvariantCulture) + "," + bench.PointerY.ToString(CultureInfo.InvariantCulture) + ")", arrived);
                Assert.That(arrived, Is.True, "after the restart from the same disk copy the mouse does not move the pointer: the 1351 driver is not the one GEOS loaded. Picture: " + moved);
            }
        }

        /// <summary>
        /// "switch 40/80" in the geos menu, both ways: from the 80-column (VDC) screen to the
        /// 40-column (VIC) screen and back, each time checked by the deskTop picture on the
        /// screen switched to, and by the mouse still moving the pointer there.
        /// </summary>
        [Test]
        [Explicit(WhyExplicit)]
        public void Geos128_Switch4080_GoesToThe40ColumnScreenAndBack()
        {
            Geos128BenchOptions options = new Geos128BenchOptions();
            options.Columns = 80;
            options.PrepareDisk = MouseDriverFirst;
            using Geos128Bench bench = new Geos128Bench(options);
            try
            {
                BootToDeskTop(bench);
                OsTestReport? report = OsTestReport.Current;

                // 80 -> 40. The menu item "switch 40/80" is the first of the geos menu.
                Assert.That(bench.MovePointerTo(16, 6), Is.True, "the pointer did not reach the word geos");
                bench.MouseClick();
                bench.RunTicks(Geos128Bench.TicksPerSecond);
                Assert.That(bench.MovePointerTo(40, 20), Is.True, "the pointer did not reach the menu item switch 40/80");
                bench.MouseClick();
                bench.RunToRest(90 * Geos128Bench.TicksPerSecond);
                bench.Columns = 40;

                // The pointer rests on the menu bar after the switch; the deskTop check needs
                // the bar free, and moving it is the proof that the mouse works on this screen.
                bool moved40 = bench.MovePointerTo(160, 170);
                bench.RunTicks(Geos128Bench.TicksPerSecond / 2);
                Geos128DeskTopCheck on40 = Geos128DeskTopCheck.On40(bench);
                string? picture40 = bench.Shot("switched to 40", "click on switch 40/80 (80-column screen)", on40.Passed ? "deskTop on the 40-column screen" : "NOT the deskTop on the 40-column screen");
                report?.Measure("deskTop picture on the 40-column screen after the switch", Geos128DeskTopCheck.Expected, on40.Found, on40.Passed);
                report?.Measure("mouse moves the pointer on the 40-column screen", "(160,170)",
                    "(" + bench.PointerX.ToString(CultureInfo.InvariantCulture) + "," + bench.PointerY.ToString(CultureInfo.InvariantCulture) + ")", moved40);
                Assert.That(on40.Passed, Is.True, "after switch 40/80 the 40-column screen does not show the deskTop. Found: " + on40.Found + ". Picture: " + picture40);
                Assert.That(moved40, Is.True, "the mouse does not move the pointer on the 40-column screen. Picture: " + picture40);

                // 40 -> 80, the same menu item on the 40-column screen.
                Assert.That(bench.MovePointerTo(8, 6), Is.True, "the pointer did not reach the word geos on the 40-column screen");
                bench.MouseClick();
                bench.RunTicks(Geos128Bench.TicksPerSecond);
                bench.Shot("geos menu on 40", "click on geos (40-column screen)", "see picture");
                Assert.That(bench.MovePointerTo(24, 20), Is.True, "the pointer did not reach the menu item switch 40/80 on the 40-column screen");
                bench.MouseClick();
                bench.RunToRest(90 * Geos128Bench.TicksPerSecond);
                bench.Columns = 80;
                bool moved80 = bench.MovePointerTo(320, 170);
                bench.RunTicks(Geos128Bench.TicksPerSecond / 2);
                Geos128DeskTopCheck on80 = Geos128DeskTopCheck.On80(bench);
                string? picture80 = bench.Shot("switched back to 80", "click on switch 40/80 (40-column screen)", on80.Passed ? "deskTop on the 80-column screen" : "NOT the deskTop on the 80-column screen");
                report?.Measure("deskTop picture on the 80-column screen after switching back", Geos128DeskTopCheck.Expected, on80.Found, on80.Passed);
                report?.Measure("mouse moves the pointer on the 80-column screen again", "(320,170)",
                    "(" + bench.PointerX.ToString(CultureInfo.InvariantCulture) + "," + bench.PointerY.ToString(CultureInfo.InvariantCulture) + ")", moved80);
                Assert.That(on80.Passed, Is.True, "after switching back the 80-column screen does not show the deskTop. Found: " + on80.Found + ". Picture: " + picture80);
                Assert.That(moved80, Is.True, "the mouse does not move the pointer on the 80-column screen after switching back. Picture: " + picture80);
            }
            finally
            {
                bench.WriteSamplesToReport();
            }
        }

        /// <summary>
        /// The preference manager (geos menu) writes its file: a click on SAVE makes the new
        /// file <c>Preferences</c> on the boot disk copy, and a second machine started from the
        /// same copy shows one file more on the deskTop.
        /// </summary>
        [Test]
        [Explicit(WhyExplicit)]
        public void Geos128_PreferenceManager_Save_WritesItsFile_AndItIsThereAfterARestart()
        {
            const string preferencesFile = "Preferences";
            string folder;
            uint filesLineFirstBoot;
            Geos128BenchOptions first = new Geos128BenchOptions();
            first.Columns = 80;
            first.KeepFolder = true;
            first.PrepareDisk = MouseDriverFirst;
            using (Geos128Bench bench = new Geos128Bench(first))
            {
                folder = bench.TempFolder;
                try
                {
                    BootToDeskTop(bench);
                    OsTestReport? report = OsTestReport.Current;
                    string disk = BootDisk(bench);
                    Assert.That(Geos128Disk.PlaceOf(disk, preferencesFile), Is.EqualTo(-1), "the disk copy starts without a file " + preferencesFile);

                    // The line under the window title: "16 files, 0 selected ...". Its left part.
                    filesLineFirstBoot = bench.PartChecksum(20, 28, 96, 12);
                    int writesBefore = bench.DriveWriteSwitches;

                    // geos menu, sixth item: preference mgr (a desk accessory loaded from the disk).
                    Assert.That(bench.MovePointerTo(16, 6), Is.True, "the pointer did not reach the word geos");
                    bench.MouseClick();
                    bench.RunTicks(Geos128Bench.TicksPerSecond);
                    Assert.That(bench.MovePointerTo(40, 88), Is.True, "the pointer did not reach the menu item preference mgr");
                    uint windowBefore = bench.PartChecksum(240, 28, 240, 90);
                    bench.MouseClick();
                    bench.WaitForQuietBus(3 * Geos128Bench.TicksPerSecond, 90 * Geos128Bench.TicksPerSecond);
                    uint windowAfter = bench.PartChecksum(240, 28, 240, 90);
                    string? open = bench.Shot("preference manager", "click on preference mgr in the geos menu", windowAfter != windowBefore ? "a window opened" : "no window opened");
                    Assert.That(windowAfter, Is.Not.EqualTo(windowBefore), "the preference manager did not open. Picture: " + open);

                    // SAVE is the third of the boxes at the right of the window (picture of 2026-12-26).
                    Assert.That(bench.MovePointerTo(432, 56), Is.True, "the pointer did not reach the SAVE box");
                    bench.MouseClick();
                    bench.WaitForQuietBus(3 * Geos128Bench.TicksPerSecond, 90 * Geos128Bench.TicksPerSecond);
                    int writes = bench.DriveWriteSwitches - writesBefore;
                    string? saved = bench.Shot("saved", "click on SAVE", "drive switched to writing " + writes.ToString(CultureInfo.InvariantCulture) + " times");
                    List<string> names = Geos128Disk.DirectoryNames(disk);
                    bool inFile = names.IndexOf(preferencesFile) >= 0;
                    report?.Measure("drive switched its head to writing after SAVE", "at least once", writes.ToString(CultureInfo.InvariantCulture) + " times", writes > 0);
                    report?.Measure("file " + preferencesFile + " in the directory of the image file", "there", inFile ? "there, place " + names.IndexOf(preferencesFile).ToString(CultureInfo.InvariantCulture) : "not there", inFile);
                    report?.Note("Sectors of the image file that differ from the original disk after SAVE (the driver swap of the test set-up changes 18/1 and 18/9): "
                        + string.Join(", ", Geos128Disk.ChangedSectors(disk, Path.Combine(Geos128Bench.DiskSetFolder(), Geos128Bench.SystemDisk))));
                    Assert.That(writes, Is.GreaterThan(0), "the drive never switched to writing after SAVE. Picture: " + saved);
                    Assert.That(inFile, Is.True, "no file " + preferencesFile + " in the image file after SAVE. Directory: " + string.Join(", ", names));

                    // EXIT, the first box: back to the deskTop.
                    byte coloursBefore = bench.VdcRegisterValue(26);
                    Assert.That(bench.MovePointerTo(432, 36), Is.True, "the pointer did not reach the EXIT box");
                    bench.MouseClick();
                    bench.RunToRest(60 * Geos128Bench.TicksPerSecond);
                    bench.Shot("after exit", "click on EXIT", "VDC register 26 (colours) $" + bench.VdcRegisterValue(26).ToString("X2", CultureInfo.InvariantCulture)
                        + ", was $" + coloursBefore.ToString("X2", CultureInfo.InvariantCulture) + " before EXIT");
                }
                catch
                {
                    DeleteFolder(folder);
                    throw;
                }
                finally
                {
                    bench.WriteSamplesToReport();
                }
            }

            Geos128BenchOptions second = new Geos128BenchOptions();
            second.Columns = 80;
            second.UseFolder = folder;
            second.FileTag = "second-";
            using (Geos128Bench bench = new Geos128Bench(second))
            {
                try
                {
                    BootToDeskTop(bench);
                }
                finally
                {
                    bench.WriteSamplesToReport();
                }
                uint filesLineSecondBoot = bench.PartChecksum(20, 28, 96, 12);
                string? picture = bench.Shot("second machine deskTop", "second machine, same disk copy", "VDC register 26 (colours) $"
                    + bench.VdcRegisterValue(26).ToString("X2", CultureInfo.InvariantCulture));
                OsTestReport.Current?.Measure("second machine: the text with the number of files", "not as on the first boot (one file more)",
                    Change(filesLineFirstBoot, filesLineSecondBoot), filesLineSecondBoot != filesLineFirstBoot);
                Assert.That(filesLineSecondBoot, Is.Not.EqualTo(filesLineFirstBoot), "the second machine shows the same number of files as the first boot. Picture: " + picture);
            }
        }

        /// <summary>
        /// GEOS finds the 1750 RAM expansion and makes a RAM disk in it: with
        /// <c>--expansion=reu1750</c> the program <c>128 CONFIGURE</c>, opened by a double
        /// click, shows "RAM expansion: 512K"; a click on <c>RAM 1571</c> in the box of drive B
        /// makes drive B a RAM disk; <c>save configuration</c> writes the choice to the boot
        /// disk; after <c>quit</c> the deskTop shows drive B and opens it. A second machine
        /// started from the same disk copy has the RAM disk as drive B without being told.
        /// </summary>
        /// <remarks>
        /// Read from GEOS's own memory, not from the picture: <c>ramExpSize</c> ($88C3, the
        /// size in 64 KB blocks), <c>driveType</c> ($848E, one byte per drive A to D; bit 7
        /// = RAM disk, low bits 2 = 1571) and <c>curDrive</c> ($8489). Names and addresses
        /// are from the GEOS source (<c>inc/geossym.inc</c>). The pictures are for the eye.
        /// The places clicked are from the pictures of 2026-12-26.
        /// </remarks>
        [Test]
        [Explicit(WhyExplicit)]
        public void Geos128_Configure_WithReu1750_MakesARamDisk_AndItIsThereAfterARestart()
        {
            ConfigureMakesARamDisk("reu1750", "a 1750", MouseDriverFirst, StandardConfigureRamDiskBoxY, StandardConfigureQuitItemY);
        }

        /// <summary>
        /// The RAM disk steps of the 1750 test on a C128 as it starts, with no drive taken off
        /// or added: one drive on device 8, nothing on 9 to 11.
        /// </summary>
        /// <remarks>
        /// This test was written on 2026-12-26 when a new C128 still had a plain drive without
        /// a processor on each of the numbers 8 to 11, and it failed then (twice, after 5 m
        /// 46 s: "after quit the mouse does not move the pointer"): GEOS sent its drive code to
        /// device 10 and waited for ever (the cause is in the bench, at the drives). Since a
        /// new C128 has one drive it runs the same steps as
        /// <see cref="Geos128_Configure_WithReu1750_MakesARamDisk_AndItIsThereAfterARestart"/>;
        /// it stays under its own name so that a change of the start drives shows here. The
        /// bench checks the drive list of the new machine before it attaches anything.
        /// </remarks>
        [Test]
        [Explicit(WhyExplicit)]
        public void Geos128_Configure_WithReu1750_AndTheDrivesAMachineStartsWith_MakesARamDisk()
        {
            ConfigureMakesARamDisk("reu1750", "a 1750", MouseDriverFirst, StandardConfigureRamDiskBoxY, StandardConfigureQuitItemY);
        }

        // The steps of the two RAM disk tests: boot with the expansion, GEOS reports 512 KB,
        // CONFIGURE makes drive B a RAM 1571 and saves that, the deskTop opens drive B, and a
        // second machine from the same disk copy has the RAM disk without being told.
        private static void ConfigureMakesARamDisk(string expansion, string what, Geos128DiskChange prepareDisk, int ramDiskBoxY, int quitItemY)
        {
            string[] reu = { "--expansion=" + expansion };
            string folder;
            Geos128BenchOptions first = new Geos128BenchOptions();
            first.Columns = 80;
            first.KeepFolder = true;
            first.PrepareDisk = prepareDisk;
            first.MachineArgs = reu;
            using (Geos128Bench bench = new Geos128Bench(first))
            {
                folder = bench.TempFolder;
                try
                {
                    BootToDeskTop(bench);
                    MakeRamDiskAsDriveB(bench, what, ramDiskBoxY, quitItemY);
                    OpenDriveB(bench, "first machine");
                }
                catch
                {
                    DeleteFolder(folder);
                    throw;
                }
                finally
                {
                    bench.WriteSamplesToReport();
                }
            }

            // A second machine with the same expansion from the same disk copy: CONFIGURE runs by
            // itself at the boot and makes the RAM disk again from what it saved.
            Geos128BenchOptions second = new Geos128BenchOptions();
            second.Columns = 80;
            second.UseFolder = folder;
            second.FileTag = "second-";
            second.MachineArgs = reu;
            using (Geos128Bench bench = new Geos128Bench(second))
            {
                try
                {
                    BootToDeskTop(bench);
                    byte typeB = bench.Machine.Peek(GeosDriveTypeB);
                    OsTestReport.Current?.Measure("second machine: GEOS driveType of drive B ($848F) after the boot", "$82 (RAM disk, 1571)", "$" + typeB.ToString("X2", CultureInfo.InvariantCulture), typeB == GeosRam1571);
                    Assert.That(typeB, Is.EqualTo(GeosRam1571), "second machine: drive B is not a RAM 1571 after the boot from the disk with the saved configuration");
                    OpenDriveB(bench, "second machine");
                }
                finally
                {
                    bench.WriteSamplesToReport();
                }
            }
        }

        /// <summary>
        /// The machine's <c>expansion-file</c> option with GEOS: on a C128 with a 1750 whose
        /// memory is kept in a file, CONFIGURE makes a RAM disk as drive B and a file is copied
        /// onto it from the boot disk. The machine is closed. A new machine with the same file
        /// and the same boot disk copy is started with GEOS's own <c>128 RBOOT</c> (the program
        /// on the boot disk that starts GEOS again from the RAM expansion) and shows the RAM
        /// disk with the copied file on it.
        /// </summary>
        /// <remarks>
        /// <para>Measured: the memory file does not exist while the first machine runs and is
        /// 512 KB after it closes; the file holds the copied file's name (a GEOS directory
        /// entry carries the name as plain bytes); the window of drive B in the second machine
        /// has the same shape checksum as the window after the copy in the first machine, and
        /// that differs from the window of the empty RAM disk. The pictures are for the eye.</para>
        /// <para>Why <c>128 RBOOT</c> and not <c>RUN"GEOS128"</c>: at a boot from disk the
        /// standard <c>128 CONFIGURE</c> makes the RAM disk empty. Its routine for "drive
        /// becomes a RAM 1571" (record 0, $07B7) calls the routine at $098A whenever the drive
        /// was not a RAM 1571 before, and $098A writes a new header to sector 18/0 and an empty
        /// directory block to 18/1; no test for a RAM disk already there comes before it (read
        /// from the program file on the GEOS 128 system disk, 2026-12-26). Measured the same
        /// day: with <c>RUN"GEOS128"</c> in the second machine the window of drive B was the
        /// empty RAM disk's, though the memory file held the copied file's name.</para>
        /// <para><c>128 RBOOT</c> is a program file with load address $1C00 and no BASIC line
        /// (read from the disk image), so it is started with BASIC 7.0's <c>BOOT</c>. It
        /// fetches 128 bytes from the expansion at $00BC40 to $C000 and jumps there (read
        /// from the program). They are only there when "RAM Reboot" is on in CONFIGURE, which
        /// it is not at the start: measured 2026-12-26, with the box empty the expansion held
        /// zero bytes at $BC40 and <c>128 RBOOT</c> ended in BASIC's monitor. So the test
        /// turns the box on before it saves the configuration.</para>
        /// </remarks>
        [Test]
        [Explicit(WhyExplicit)]
        public void Geos128_ExpansionFile_ARamDiskWithACopiedFile_IsThereInANewMachine()
        {
            const string memoryFile = "ramdisk.reu";
            string[] reu = { "--expansion=reu1750" };
            string folder;
            string copied;
            uint emptyWindow;
            uint windowWithFile;
            Geos128BenchOptions first = new Geos128BenchOptions();
            first.Columns = 80;
            first.KeepFolder = true;
            first.PrepareDisk = MouseDriverFirst;
            first.MachineArgs = reu;
            first.ExpansionFileName = memoryFile;
            // The kept folder is deleted on a failure only AFTER the machine has closed: the
            // machine writes the memory file into it when it closes.
            bool firstDone = false;
            Geos128Bench firstBench = new Geos128Bench(first);
            folder = firstBench.TempFolder;
            try
            {
                Geos128Bench bench = firstBench;
                try
                {
                    BootToDeskTop(bench);
                    MakeRamDiskAsDriveB(bench, "a 1750 kept in a file", StandardConfigureRamDiskBoxY, StandardConfigureQuitItemY, ramReboot: true);

                    OpenDriveB(bench, "first machine, empty RAM disk");
                    emptyWindow = bench.PartChecksum(DriveWindowLeft, DriveWindowTop, DriveWindowWidth, DriveWindowHeight);

                    copied = Geos128Disk.DirectoryNames(BootDisk(bench))[4];
                    CopyAFileFromDriveAToDriveB(bench, copied);
                    OpenDriveB(bench, "first machine, after the copy");
                    windowWithFile = bench.PartChecksum(DriveWindowLeft, DriveWindowTop, DriveWindowWidth, DriveWindowHeight);
                    OsTestReport.Current?.Measure("first machine: the window of drive B after the copy differs from the empty RAM disk's", "differs",
                        Change(emptyWindow, windowWithFile), windowWithFile != emptyWindow);
                    Assert.That(windowWithFile, Is.Not.EqualTo(emptyWindow), "the window of drive B looks the same after the copy as before it: no file arrived on the RAM disk");
                    Assert.That(File.Exists(Path.Combine(folder, memoryFile)), Is.False, "the memory file is written when the machine closes, not before");
                    firstDone = true;
                }
                finally
                {
                    bench.WriteSamplesToReport();
                }
            }
            finally
            {
                firstBench.Dispose();
                if (!firstDone)
                {
                    DeleteFolder(folder);
                }
            }

            // The first machine is closed: its 1750 is in the file now.
            string kept = Path.Combine(folder, memoryFile);
            bool written = File.Exists(kept);
            long length = written ? new FileInfo(kept).Length : -1;
            bool nameInFile = written && Contains(File.ReadAllBytes(kept), System.Text.Encoding.ASCII.GetBytes(copied));
            OsTestReport.Current?.Measure("memory file after the first machine closed", "524288 bytes", length.ToString(CultureInfo.InvariantCulture) + " bytes", length == 524288);
            OsTestReport.Current?.Measure("memory file holds the name of the copied file (" + copied + ")", "yes", nameInFile ? "yes" : "no", nameInFile);
            if (length != 524288 || !nameInFile)
            {
                DeleteFolder(folder);
            }
            Assert.That(length, Is.EqualTo(524288), "closing the machine did not write the 1750's memory to the file");
            Assert.That(nameInFile, Is.True, "the memory file does not hold the name of the copied file");

            // A new machine with the same file and the same boot disk copy, started from the
            // RAM expansion by GEOS's own 128 RBOOT.
            Geos128BenchOptions second = new Geos128BenchOptions();
            second.Columns = 80;
            second.UseFolder = folder;
            second.FileTag = "second-";
            second.MachineArgs = reu;
            second.ExpansionFileName = memoryFile;
            second.Command = "BOOT\"128 RBOOT\"";
            using (Geos128Bench bench = new Geos128Bench(second))
            {
                try
                {
                    BootToDeskTop(bench);
                    byte typeB = bench.Machine.Peek(GeosDriveTypeB);
                    OsTestReport.Current?.Measure("second machine: GEOS driveType of drive B ($848F) after the boot", "$82 (RAM disk, 1571)", "$" + typeB.ToString("X2", CultureInfo.InvariantCulture), typeB == GeosRam1571);
                    Assert.That(typeB, Is.EqualTo(GeosRam1571), "second machine: drive B is not a RAM 1571 after the boot");

                    OpenDriveB(bench, "second machine");
                    uint window = bench.PartChecksum(DriveWindowLeft, DriveWindowTop, DriveWindowWidth, DriveWindowHeight);
                    string found = window == windowWithFile ? "the same as after the copy" : window == emptyWindow ? "the empty RAM disk" : "something else";
                    OsTestReport.Current?.Measure("second machine: the window of drive B", "the same as after the copy in the first machine", found, window == windowWithFile);
                    Assert.That(window, Is.EqualTo(windowWithFile), "second machine: the window of drive B shows " + found + ", not the RAM disk with the copied file");
                }
                finally
                {
                    bench.WriteSamplesToReport();
                }
            }
        }

        // On the deskTop of a machine with a 512 KB RAM expansion: GEOS reports 512 KB, 128
        // CONFIGURE is started, drive B is made a RAM 1571, the configuration is saved to the
        // boot disk copy, and file > quit brings the deskTop back. Fails the test at the first
        // step that does not do so. With ramReboot the standard CONFIGURE's RAM Reboot choice
        // is turned on too, before the save: GEOS then keeps what 128 RBOOT needs in the
        // expansion (the choice is off at the start; picture of 2026-12-26).
        private static void MakeRamDiskAsDriveB(Geos128Bench bench, string what, int ramDiskBoxY, int quitItemY, bool ramReboot = false)
        {
            OsTestReport? report = OsTestReport.Current;

            byte blocks = bench.Machine.Peek(GeosRamExpSize);
            report?.Measure("GEOS ramExpSize ($88C3) after the boot with " + what, "8 (8 x 64 KB = 512 KB)", blocks.ToString(CultureInfo.InvariantCulture), blocks == 8);
            Assert.That(blocks, Is.EqualTo(8), "GEOS did not find a 512 KB RAM expansion at boot");

            // The icon of 128 CONFIGURE is the third of the first row.
            Assert.That(bench.MovePointerTo(316, 56), Is.True, "the pointer did not reach the icon of 128 CONFIGURE");
            uint before = bench.PartChecksum(360, 100, 270, 90);
            bench.MouseDoubleClick();
            bench.RunTicks(45 * Geos128Bench.TicksPerSecond);
            uint after = bench.PartChecksum(360, 100, 270, 90);
            string? opened = bench.Shot("configure", "double click on 128 CONFIGURE", after != before ? "the picture changed" : "the picture did NOT change");
            Assert.That(after, Is.Not.EqualTo(before), "128 CONFIGURE did not open. Picture: " + opened);
            Assert.That(bench.Machine.Peek(GeosDriveTypeB), Is.EqualTo(0), "drive B starts as no drive");

            // "RAM 1571" is the fifth box of drive B; how far down it is differs
            // between the two CONFIGURE programs (ramDiskBoxY).
            Assert.That(bench.MovePointerTo(590, ramDiskBoxY), Is.True, "the pointer did not reach the RAM 1571 box of drive B");
            bench.MouseClick();
            bench.RunTicks(20 * Geos128Bench.TicksPerSecond);
            byte typeB = bench.Machine.Peek(GeosDriveTypeB);
            string? picked = bench.Shot("RAM 1571 for drive B", "click on RAM 1571 in the box of drive B", "driveType of drive B $" + typeB.ToString("X2", CultureInfo.InvariantCulture));
            report?.Measure("GEOS driveType of drive B ($848F) after the click", "$82 (RAM disk, 1571)", "$" + typeB.ToString("X2", CultureInfo.InvariantCulture), typeB == GeosRam1571);
            Assert.That(typeB, Is.EqualTo(GeosRam1571), "drive B did not become a RAM 1571. Picture: " + picked);

            if (ramReboot)
            {
                // GEOS keeps "RAM Reboot" in bit 5 of sysRAMFlg ($88C4): the kernal's start
                // from the expansion tests bit 5 of its copy (GEOS source,
                // kernal/header/header.s, _BootGEOS), and CONFIGURE stores the reboot code in
                // the expansion only when bit 5 is set (its code at $0D7E).
                //
                // The box that flips bit 5 is the LOWER of the two boxes, the one drawn beside
                // the words "DMA for MoveData", not the one beside "RAM Reboot". Read from
                // the standard 128 CONFIGURE on the GEOS 128 boot disk (its second record,
                // loaded at $11B6): the box table there has box 1 at lines 133-143 and box 2
                // at lines 161-171, the click routine at $164F flips bit 7 for box 1 and bit 5
                // for box 2, and the words "RAM Reboot" are written at line 141. Measured
                // too, 2026-12-26: a click on the upper box changed sysRAMFlg from $50 to $D0.
                // Whether a real C128 shows the same crossing: not measured.
                Assert.That(bench.MovePointerTo(590, 166), Is.True, "the pointer did not reach the box that turns RAM Reboot on");
                bench.MouseClick();
                bench.RunTicks(20 * Geos128Bench.TicksPerSecond);
                byte flags = bench.Machine.Peek(GeosSysRamFlg);
                string? box = bench.Shot("RAM Reboot", "click on the lower box under RAM expansion", "sysRAMFlg $" + flags.ToString("X2", CultureInfo.InvariantCulture));
                report?.Measure("GEOS sysRAMFlg ($88C4) bit 5 after the click on RAM Reboot", "set", "$" + flags.ToString("X2", CultureInfo.InvariantCulture), (flags & 0x20) != 0);
                Assert.That(flags & 0x20, Is.Not.EqualTo(0), "RAM Reboot did not come on. sysRAMFlg $" + flags.ToString("X2", CultureInfo.InvariantCulture) + ". Picture: " + box);
            }

            // file > save configuration (first item): CONFIGURE writes its own file.
            int writesBefore = bench.DriveWriteSwitches;
            Assert.That(bench.MovePointerTo(16, 6), Is.True, "the pointer did not reach the word file");
            bench.MouseClick();
            bench.RunTicks(2 * Geos128Bench.TicksPerSecond);
            Assert.That(bench.MovePointerTo(40, 20), Is.True, "the pointer did not reach the menu item save configuration");
            bench.MouseClick();
            bench.RunTicks(30 * Geos128Bench.TicksPerSecond);
            int writes = bench.DriveWriteSwitches - writesBefore;
            report?.Measure("drive switched its head to writing after save configuration", "at least once", writes.ToString(CultureInfo.InvariantCulture) + " times", writes > 0);
            report?.Note("Sectors of the boot disk copy that differ from the original after save configuration (the driver swap of the test set-up changes 18/1 and 18/9): "
                + string.Join(", ", Geos128Disk.ChangedSectors(BootDisk(bench), Path.Combine(Geos128Bench.DiskSetFolder(), Geos128Bench.SystemDisk))));
            Assert.That(writes, Is.GreaterThan(0), "save configuration wrote nothing to the boot disk copy");

            // file > quit: back to the deskTop, which now has drive B. Which item of
            // the menu quit is differs between the two CONFIGURE programs (quitItemY);
            // the picture of the open menu is kept to show it.
            Assert.That(bench.MovePointerTo(16, 6), Is.True, "the pointer did not reach the word file");
            bench.MouseClick();
            bench.RunTicks(2 * Geos128Bench.TicksPerSecond);
            bench.Shot("file menu", "click on the word file", "the menu of this CONFIGURE program");
            Assert.That(bench.MovePointerTo(40, quitItemY), Is.True, "the pointer did not reach the menu item quit");
            bench.MouseClick();
            bench.RunTicks(40 * Geos128Bench.TicksPerSecond);

            // GEOS leaves the pointer on the menu bar, which the deskTop check reads:
            // move it off first (that it moves also shows GEOS is running).
            Assert.That(bench.MovePointerTo(320, 170), Is.True, "after quit the mouse does not move the pointer");
            bench.RunTicks(Geos128Bench.TicksPerSecond / 2);
            Geos128DeskTopCheck back = Geos128DeskTopCheck.On80(bench);
            string? quit = bench.Shot("after quit", "file > quit", back.Passed ? "deskTop" : "NOT the deskTop: " + back.Found);
            Assert.That(back.Passed, Is.True, "after quit the screen does not show the deskTop. Found: " + back.Found + ". Picture: " + quit);
        }

        /// <summary>
        /// GEOS on a geoRAM, with a RAM disk in it: the boot disk copy gets the
        /// <c>GEOBOOT128</c> made for a geoRAM with a 1571 and the <c>128 CONFIGURE_r</c> made
        /// for a geoRAM, in place of the standard two, and the machine has
        /// <c>--expansion=georam512</c>. Then the same steps as with the 1750
        /// (<see cref="Geos128_Configure_WithReu1750_MakesARamDisk_AndItIsThereAfterARestart"/>):
        /// GEOS reports 512 KB, CONFIGURE makes drive B a RAM 1571 and saves that, the deskTop
        /// opens drive B, and a second machine from the same disk copy has the RAM disk again.
        /// </summary>
        /// <remarks>
        /// The two files are not on the GEOS 128 disks: they are the convert files
        /// <c>GR71128.CVT</c> and <c>CONGR128.CVT</c> in <c>Machines/C128/Disks/GEOS128-extras</c>
        /// under a data folder (a missing file fails the test with the standard text), put on
        /// the disk copy by <see cref="GeosConvertFile"/>. What each file is comes from the
        /// page they were listed on, not from a check of ours. The CONFIGURE_r screen has the
        /// same four boxes as the standard CONFIGURE, but its rows stand closer together (12
        /// dots apart, not 14), so the RAM 1571 box of drive B is 10 dots higher; both places
        /// are read off the pictures of 2026-12-26 (<see cref="GeoRamConfigureRamDiskBoxY"/>).
        /// </remarks>
        [Test]
        [Explicit(WhyExplicit)]
        public void Geos128_Configure_WithGeoRam512_MakesARamDisk_AndItIsThereAfterARestart()
        {
            ConfigureMakesARamDisk("georam512", "a 512 KB geoRAM", GeoRamBootDisk, GeoRamConfigureRamDiskBoxY, GeoRamConfigureQuitItemY);
        }

        /// <summary>
        /// GEOS with a CMD HD: a hard disk made usable with the CMD utilities disk (system and
        /// two partitions, the 1581 one the default) is attached, its SWAP 9 button makes it
        /// device 9, and GEOS boots from the 1571 with a 1750 and the <c>128 CONFIGURE</c> that
        /// knows the CMD HD in place of the standard one. Checked so far: the deskTop comes up
        /// and that CONFIGURE opens; the picture shows what it offers for drive B.
        /// </summary>
        /// <remarks>
        /// The CONFIGURE file is the convert file <c>CONHD128.CVT</c> in
        /// <c>Machines/C128/Disks/GEOS128-extras</c> under a data folder (a missing file fails
        /// the test with the standard text). What it is comes from the page it was listed on.
        /// GEOS drives A to D are the device numbers 8 to 11 (GEOS source, inc/const.inc), so
        /// the hard disk has to answer as 9; SWAP 9 is manual section 3.
        /// </remarks>
        [Test]
        [Explicit(WhyExplicit)]
        public void Geos128_CmdHd_AsDevice9_ConfigureWithCmdHdSupportOpens()
        {
            string folder = Path.Combine(Path.GetTempPath(), "rc-geos-hd-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                string hdFile = MakeGeosHardDisk(folder);

                Geos128BenchOptions options = new Geos128BenchOptions();
                options.Columns = 80;
                options.PrepareDisk = CmdHdBootDisk;
                options.MachineArgs = new[] { "--expansion=reu1750" };
                options.HardDiskFile = hdFile;
                using Geos128Bench bench = new Geos128Bench(options);
                try
                {
                    StartHardDiskAsDevice9(bench);
                    BootToDeskTop(bench);

                    // The icon of 128 CONFIGURE is the third of the first row.
                    Assert.That(bench.MovePointerTo(316, 56), Is.True, "the pointer did not reach the icon of 128 CONFIGURE");
                    uint before = bench.PartChecksum(360, 100, 270, 90);
                    bench.MouseDoubleClick();
                    bench.RunTicks(45 * Geos128Bench.TicksPerSecond);
                    uint after = bench.PartChecksum(360, 100, 270, 90);
                    string? opened = bench.Shot("configure", "double click on 128 CONFIGURE (the one with CMD HD support)", after != before ? "the picture changed" : "the picture did NOT change");
                    Assert.That(after, Is.Not.EqualTo(before), "128 CONFIGURE did not open. Picture: " + opened);
                }
                finally
                {
                    bench.WriteSamplesToReport();
                }
            }
            finally
            {
                DeleteFolder(folder);
            }
        }

        /// <summary>
        /// GEOS reads and writes the 1581 partition of a CMD HD as drive B: with the hard disk
        /// as device 9 (set up as in <see cref="Geos128_CmdHd_AsDevice9_ConfigureWithCmdHdSupportOpens"/>)
        /// the deskTop converts the partition to a GEOS disk and a file is copied onto it from
        /// the boot disk. The partition, read afresh out of the hard disk file, then carries
        /// GEOS's mark and the file, and a second machine with the same disks opens drive B.
        /// </summary>
        /// <remarks>
        /// The steps on the deskTop are <see cref="ConvertDriveBAndCopyAFile"/>, the same as
        /// with a 1581 drive. How the partition is found in the hard disk file:
        /// <see cref="CopyOut1581Partition"/>.
        /// </remarks>
        [Test]
        [Explicit(WhyExplicit)]
        public void Geos128_CmdHd_AsDevice9_DriveB_ConvertsThePartition_CopiesAFile_AndItIsThereAfterARestart()
        {
            string folder = Path.Combine(Path.GetTempPath(), "rc-geos-hd-" + Guid.NewGuid().ToString("N"));
            string? diskFolder = null;
            Directory.CreateDirectory(folder);
            try
            {
                string hdFile = MakeGeosHardDisk(folder);
                string copied;
                Geos128BenchOptions first = new Geos128BenchOptions();
                first.Columns = 80;
                first.KeepFolder = true;
                first.PrepareDisk = CmdHdBootDisk;
                first.MachineArgs = new[] { "--expansion=reu1750" };
                first.HardDiskFile = hdFile;
                using (Geos128Bench bench = new Geos128Bench(first))
                {
                    diskFolder = bench.TempFolder;
                    try
                    {
                        StartHardDiskAsDevice9(bench);
                        BootToDeskTop(bench);
                        copied = ConvertDriveBAndCopyAFile(bench);
                    }
                    finally
                    {
                        bench.WriteSamplesToReport();
                    }
                }

                // The first machine is gone. Read the partition afresh out of the hard disk file.
                string d81 = Path.Combine(folder, "partition.d81");
                bool found = CopyOut1581Partition(hdFile, d81);
                OsTestReport.Current?.Measure("the 1581 partition is found in the hard disk file by its header sector", "yes", found ? "yes" : "no", found);
                Assert.That(found, Is.True, "no header sector of the partition " + C128CmdHdBench.Emulation1581Name + " in the hard disk file");
                List<string> names = Geos128Disk.D81DirectoryNames(d81);
                bool geosDisk = Geos128Disk.D81IsGeosDisk(d81);
                OsTestReport.Current?.Measure("the partition read afresh: GEOS's mark in the header", "there", geosDisk ? "there" : "not there", geosDisk);
                OsTestReport.Current?.Measure("the partition read afresh: directory", copied, string.Join(", ", names), names.Contains(copied));
                Assert.That(geosDisk, Is.True, "the partition does not carry GEOS's mark after the convert");
                Assert.That(names, Does.Contain(copied), "the copied file is not in the directory of the partition");

                // A second machine with the same disks opens drive B without a question.
                Geos128BenchOptions second = new Geos128BenchOptions();
                second.Columns = 80;
                second.UseFolder = diskFolder;
                second.FileTag = "second-";
                second.MachineArgs = new[] { "--expansion=reu1750" };
                second.HardDiskFile = hdFile;
                using (Geos128Bench bench = new Geos128Bench(second))
                {
                    try
                    {
                        StartHardDiskAsDevice9(bench);
                        BootToDeskTop(bench);
                        OpenDriveB(bench, "second machine");
                    }
                    finally
                    {
                        bench.WriteSamplesToReport();
                    }
                }
            }
            finally
            {
                DeleteFolder(folder);
                if (diskFolder != null)
                {
                    DeleteFolder(diskFolder);
                }
            }
        }

        /// <summary>
        /// An application from a second disk, and a document saved: with the applications disk
        /// in a second real-ROM 1571 (drive B, device 9) the deskTop opens that disk, a double
        /// click starts <c>GEOWRITE 128</c>, a new document is made and typed into, and
        /// <c>quit</c> saves it. The image file, read afresh, then holds the document with the
        /// typed text, and a second machine started from the same disk copies shows it.
        /// </summary>
        /// <remarks>
        /// The places clicked are from the pictures of 2026-12-26: the drive B icon, the icon
        /// of GEOWRITE 128 (first of the disk), the Create box of geoWrite's first dialog, the
        /// word <c>file</c> and its item <c>quit</c> (seventh).
        /// </remarks>
        [Test]
        [Explicit(WhyExplicit)]
        public void Geos128_GeoWrite_FromDriveB_NewDocument_IsOnTheDiskAfterARestart()
        {
            string folder;
            Geos128BenchOptions first = new Geos128BenchOptions();
            first.Columns = 80;
            first.KeepFolder = true;
            first.PrepareDisk = MouseDriverFirst;
            first.SecondDiskFile = Geos128Bench.ApplicationsDisk;
            using (Geos128Bench bench = new Geos128Bench(first))
            {
                folder = bench.TempFolder;
                try
                {
                    BootToDeskTop(bench);
                    OsTestReport? report = OsTestReport.Current;
                    string disk = Path.Combine(bench.TempFolder, Geos128Bench.ApplicationsDisk);

                    string? text = StartGeoWriteWithANewDocument(bench, disk);

                    // file > quit saves the document.
                    Assert.That(Geos128Disk.FirstRecordHolds(disk, Document, TypedText), Is.False, "the typed text is not on the disk before the document is saved");
                    Assert.That(bench.MovePointerTo(48, 6), Is.True, "the pointer did not reach the word file");
                    bench.MouseClick();
                    bench.RunTicks(2 * Geos128Bench.TicksPerSecond);
                    Assert.That(bench.MovePointerTo(48, 105), Is.True, "the pointer did not reach the menu item quit");
                    bench.MouseClick();
                    bench.RunTicks(60 * Geos128Bench.TicksPerSecond);
                    Geos128DeskTopCheck back = Geos128DeskTopCheck.On80(bench);
                    string? quit = bench.Shot("after quit", "file > quit", back.Passed ? "deskTop" : "NOT the deskTop: " + back.Found);

                    bool onDisk = Geos128Disk.FirstRecordHolds(disk, Document, TypedText);
                    report?.Measure("the typed text in the first record of '" + Document + "' in the image file", "there", onDisk ? "there" : "not there", onDisk);
                    report?.Note("Directory of the applications disk copy after quit: " + string.Join(", ", Geos128Disk.DirectoryNames(disk)));
                    Assert.That(onDisk, Is.True, "the typed text is not in the document on the disk copy after quit. Pictures: " + text + ", " + quit);
                }
                catch
                {
                    DeleteFolder(folder);
                    throw;
                }
                finally
                {
                    bench.WriteSamplesToReport();
                }
            }

            // A second machine from the same disk copies: the deskTop shows the document.
            Geos128BenchOptions second = new Geos128BenchOptions();
            second.Columns = 80;
            second.UseFolder = folder;
            second.FileTag = "second-";
            second.SecondDiskFile = Geos128Bench.ApplicationsDisk;
            using (Geos128Bench bench = new Geos128Bench(second))
            {
                try
                {
                    BootToDeskTop(bench);
                    string disk = Path.Combine(bench.TempFolder, Geos128Bench.ApplicationsDisk);
                    Assert.That(bench.MovePointerTo(584, 74), Is.True, "second machine: the pointer did not reach the drive B icon");
                    bench.MouseClick();
                    bench.RunTicks(40 * Geos128Bench.TicksPerSecond);

                    // The document is the 13th file and a page of the disk window shows eight:
                    // a click on the turned-up corner at the lower left of the window turns the
                    // page. The picture is for the eye; the proof is the image file below.
                    bench.Shot("second machine drive B", "second machine: click on drive B", "see picture");
                    if (bench.MovePointerTo(40, 126))
                    {
                        bench.MouseClick();
                        bench.RunTicks(10 * Geos128Bench.TicksPerSecond);
                    }
                    bench.Shot("second machine drive B next page", "second machine: click on the page corner", "see picture: is the document icon there");
                    Assert.That(Geos128Disk.FirstRecordHolds(disk, Document, TypedText), Is.True, "second machine: the document with the text is in the image file");
                }
                finally
                {
                    bench.WriteSamplesToReport();
                }
            }
        }

        /// <summary>
        /// Printing: geoWrite 128 prints a one-line document on the MPS-803 on device 4
        /// (<c>file</c>, <c>print</c>, OK). The printer then holds a page with bit image rows
        /// (GEOS prints pictures of the text, not characters); the page is saved as a PDF next
        /// to the pictures for the eye.
        /// </summary>
        /// <remarks>
        /// GEOS uses the printer driver <c>MPS-803</c>, the first printer driver on the boot
        /// disk. What is asserted is that data reached the printer and made a page with bit
        /// image rows; whether the page looks right is for the eye (the PDF).
        /// </remarks>
        [Test]
        [Explicit(WhyExplicit)]
        public void Geos128_GeoWrite_PrintsTheDocument_OnTheMps803()
        {
            Geos128BenchOptions options = new Geos128BenchOptions();
            options.Columns = 80;
            options.PrepareDisk = MouseDriverFirst;
            options.SecondDiskFile = Geos128Bench.ApplicationsDisk;
            options.Printer = true;
            using Geos128Bench bench = new Geos128Bench(options);
            try
            {
                BootToDeskTop(bench);
                OsTestReport? report = OsTestReport.Current;
                StartGeoWriteWithANewDocument(bench, Path.Combine(bench.TempFolder, Geos128Bench.ApplicationsDisk));
                PortPrinter? printer = bench.PrinterDevice;
                Assert.That(printer, Is.Not.Null, "the machine has no printer on device 4");
                Assert.That(printer!.JobCount, Is.EqualTo(0), "nothing was printed before the print command");
                PrinterByteRecorder sent = new PrinterByteRecorder();
                printer.AddOutput(sent);

                // file > print (sixth item) opens the Print box; OK starts the print.
                Assert.That(bench.MovePointerTo(48, 6), Is.True, "the pointer did not reach the word file");
                bench.MouseClick();
                bench.RunTicks(2 * Geos128Bench.TicksPerSecond);
                Assert.That(bench.MovePointerTo(48, 91), Is.True, "the pointer did not reach the menu item print");
                bench.MouseClick();
                bench.RunTicks(25 * Geos128Bench.TicksPerSecond);
                bench.Shot("print box", "file > print", "see picture");
                Assert.That(bench.MovePointerTo(222, 120), Is.True, "the pointer did not reach the OK box");
                bench.MouseClick();
                bench.RunTicks(30 * Geos128Bench.TicksPerSecond);
                bench.Shot("after printing", "click on OK", "see picture");

                // End the print job (a real printer has no such moment; the model keeps the
                // page open until told), then read what it holds.
                printer.Flush();
                List<PrinterPage> pages = new List<PrinterPage>();
                printer.CopyPages(pages);
                byte[] pdf = printer.ToPdf();
                string pdfPath = Path.Combine(bench.PictureFolder, "printed-page.pdf");
                File.WriteAllBytes(pdfPath, pdf);
                bool hasImageRows = System.Text.Encoding.ASCII.GetString(pdf).Contains("/Subtype /Image");
                report?.Measure("print jobs the printer got", "at least 1", printer.JobCount.ToString(CultureInfo.InvariantCulture), printer.JobCount > 0);
                report?.Measure("the printed page holds bit image rows", "yes", hasImageRows ? "yes" : "no", hasImageRows);
                report?.Note("The printed page as PDF: " + pdfPath);
                Assert.That(printer.JobCount, Is.GreaterThan(0), "no print job reached the MPS-803");
                Assert.That(hasImageRows, Is.True, "the printed page holds no bit image rows. PDF: " + pdfPath);

                // GEOS prints a page as strips 7 dots high, and the MPS-803 moves the paper
                // 7 dots after each (user's guide p.49), so the top of every strip is a whole
                // number of 7-dot steps below the first one: no white between two strips that
                // follow each other. Each sheet starts again at its own top.
                report?.Note("Bytes sent to the printer: " + sent.Summary());
                bool stripsMeet = true;
                System.Text.StringBuilder tops = new System.Text.StringBuilder();
                for (int p = 0; p < pages.Count; p++)
                {
                    double firstTop = -1;
                    for (int i = 0; i < pages[p].Items.Count; i++)
                    {
                        PrinterPageItem item = pages[p].Items[i];
                        if (item.Kind != PrinterPageItemKind.BitImage)
                        {
                            continue;
                        }
                        if (firstTop < 0)
                        {
                            firstTop = item.Y;
                        }
                        tops.Append(item.Y.ToString("0.##", CultureInfo.InvariantCulture)).Append(' ');   // points from the sheet's top
                        double steps = (item.Y - firstTop) / CommodoreMpsPrinter.BitImageLineFeed;
                        if (Math.Abs(steps - Math.Round(steps)) > 0.001)
                        {
                            stripsMeet = false;
                        }
                    }
                }
                report?.Measure("tops of the strips are 7-dot steps apart", "yes", stripsMeet ? "yes" : "no (" + tops.ToString().Trim() + ")", stripsMeet);
                Assert.That(stripsMeet, Is.True, "strips of the printed page are not 7-dot steps apart; tops in points: " + tops + "; bytes sent: " + sent.Summary());
            }
            finally
            {
                bench.WriteSamplesToReport();
            }
        }

        /// <summary>
        /// A real-ROM 1581 as drive B (device 9) with an empty <c>.d81</c>: GEOS finds the
        /// drive at the boot, offers to convert the disk, converts it, and copies a file from
        /// the boot disk onto it. The image file, read afresh, then is a GEOS disk holding the
        /// file, and a second machine started from the same disk copies opens it.
        /// </summary>
        /// <remarks>
        /// The steps on the deskTop are <see cref="ConvertDriveBAndCopyAFile"/>.
        /// </remarks>
        [Test]
        [Explicit(WhyExplicit)]
        public void Geos128_Drive1581_AsDriveB_ConvertsTheDisk_CopiesAFile_AndItIsThereAfterARestart()
        {
            const string image = "blank.d81";
            string folder;
            string copied = string.Empty;
            Geos128BenchOptions first = new Geos128BenchOptions();
            first.Columns = 80;
            first.KeepFolder = true;
            first.PrepareDisk = MouseDriverFirst;
            first.SecondDiskFile = image;
            first.SecondDriveKind = IecDeviceFactory.KindLle1581;
            using (Geos128Bench bench = new Geos128Bench(first))
            {
                folder = bench.TempFolder;
                try
                {
                    BootToDeskTop(bench);
                    string disk = Path.Combine(bench.TempFolder, image);
                    Assert.That(Geos128Disk.D81IsGeosDisk(disk), Is.False, "the new .d81 starts as a plain CBM disk");
                    Assert.That(Geos128Disk.D81DirectoryNames(disk).Count, Is.EqualTo(0), "the new .d81 starts empty");

                    copied = ConvertDriveBAndCopyAFile(bench);
                }
                catch
                {
                    DeleteFolder(folder);
                    throw;
                }
                finally
                {
                    bench.WriteSamplesToReport();
                }
            }

            // The first machine is gone (its 1581 was given the time to write what its ROM
            // held, C128Machine.Dispose). Read the image file afresh.
            string d81 = Path.Combine(folder, image);
            List<string> names = Geos128Disk.D81DirectoryNames(d81);
            bool geosDisk = Geos128Disk.D81IsGeosDisk(d81);
            OsTestReport.Current?.Measure("the .d81 read afresh: GEOS's mark in the header", "there", geosDisk ? "there" : "not there", geosDisk);
            OsTestReport.Current?.Measure("the .d81 read afresh: directory", copied, string.Join(", ", names), names.Contains(copied));
            if (!geosDisk || !names.Contains(copied))
            {
                DeleteFolder(folder);
            }
            Assert.That(geosDisk, Is.True, "the .d81 does not carry GEOS's mark after the convert");
            Assert.That(names, Does.Contain(copied), "the copied file is not in the directory of the .d81");

            // A second machine from the same disk copies opens drive B without a question.
            Geos128BenchOptions second = new Geos128BenchOptions();
            second.Columns = 80;
            second.UseFolder = folder;
            second.FileTag = "second-";
            second.SecondDiskFile = image;
            second.SecondDriveKind = IecDeviceFactory.KindLle1581;
            using (Geos128Bench bench = new Geos128Bench(second))
            {
                try
                {
                    BootToDeskTop(bench);
                    OpenDriveB(bench, "second machine");
                }
                finally
                {
                    bench.WriteSamplesToReport();
                }
            }
        }

        /// <summary>
        /// GEOS on a VDC with 64 KB of video RAM (<c>--vdc-ram=64</c>): the boot reaches the
        /// deskTop on the 80-column screen as with 16 KB, and <c>pad color mgr</c> from the
        /// geos menu answers with a question box (on these disks it says it runs in 40-column
        /// mode only, so it sets no colours on the VDC; see the picture).
        /// </summary>
        [Test]
        [Explicit(WhyExplicit)]
        public void Geos128_Vdc64K_BootsToTheDeskTop_AndPadColorManagerAnswers()
        {
            Geos128BenchOptions options = new Geos128BenchOptions();
            options.Columns = 80;
            options.PrepareDisk = MouseDriverFirst;
            options.MachineArgs = new[] { "--vdc-ram=64" };
            using Geos128Bench bench = new Geos128Bench(options);
            try
            {
                BootToDeskTop(bench);

                // geos menu, seventh item: pad color mgr.
                Assert.That(bench.MovePointerTo(16, 6), Is.True, "the pointer did not reach the word geos");
                bench.MouseClick();
                bench.RunTicks(Geos128Bench.TicksPerSecond);
                Assert.That(bench.MovePointerTo(40, 102), Is.True, "the pointer did not reach the menu item pad color mgr");
                uint before = bench.PartChecksum(130, 30, 380, 100);
                bench.MouseClick();
                bench.RunTicks(30 * Geos128Bench.TicksPerSecond);
                uint after = bench.PartChecksum(130, 30, 380, 100);
                string? box = bench.Shot("pad color mgr", "click on pad color mgr in the geos menu", after != before ? "a box opened" : "no box opened");
                OsTestReport.Current?.Measure("VDC registers 25 / 26 / 28 with 64 KB", "(recorded)",
                    "$" + bench.VdcRegisterValue(25).ToString("X2", CultureInfo.InvariantCulture) + " / $" + bench.VdcRegisterValue(26).ToString("X2", CultureInfo.InvariantCulture)
                    + " / $" + bench.VdcRegisterValue(28).ToString("X2", CultureInfo.InvariantCulture), true);
                Assert.That(after, Is.Not.EqualTo(before), "pad color mgr did not answer. Picture: " + box);
            }
            finally
            {
                bench.WriteSamplesToReport();
            }
        }

        /// <summary>
        /// GEOS on a VDC that shows chip version 2 in its status port (<c>--vdc-version=2</c>;
        /// a new C128 shows 1): the boot reaches the deskTop on the 80-column screen, the mouse
        /// moves the pointer, and the geos menu opens.
        /// </summary>
        /// <remarks>
        /// GEOS reads the version bits when it sets a colour mode and then sets bits 0-2 of the
        /// value it writes to VDC register 25 (GEOS source, <c>kernal/c128/vdc.s</c> lines 56 to
        /// 63). What register 25 holds on the deskTop is written to the report, not checked:
        /// with version 0 the 64 KB test recorded $87 there too.
        /// </remarks>
        [Test]
        [Explicit(WhyExplicit)]
        public void Geos128_VdcVersion2_BootsToTheDeskTop_AndTheGeosMenuOpens()
        {
            const uint vdcStatus = 0xD600;
            Geos128BenchOptions options = new Geos128BenchOptions();
            options.Columns = 80;
            options.PrepareDisk = MouseDriverFirst;
            options.MachineArgs = new[] { "--vdc-version=2" };
            using Geos128Bench bench = new Geos128Bench(options);
            try
            {
                BootToDeskTop(bench);
                OsTestReport? report = OsTestReport.Current;

                int version = bench.Machine.Peek(vdcStatus) & 0x07;
                report?.Measure("VDC status port ($D600) bits 0-2 on the deskTop", "2", version.ToString(CultureInfo.InvariantCulture), version == 2);
                report?.Measure("VDC registers 25 / 26 / 28 with version 2", "(recorded)",
                    "$" + bench.VdcRegisterValue(25).ToString("X2", CultureInfo.InvariantCulture) + " / $" + bench.VdcRegisterValue(26).ToString("X2", CultureInfo.InvariantCulture)
                    + " / $" + bench.VdcRegisterValue(28).ToString("X2", CultureInfo.InvariantCulture), true);
                Assert.That(version, Is.EqualTo(2), "the machine's VDC does not show version 2");

                // The geos menu: a click on the word geos opens it over the top left of the window.
                Assert.That(bench.MovePointerTo(16, 6), Is.True, "the pointer did not reach the word geos");
                uint before = bench.PartChecksum(0, 14, 120, 110);
                bench.MouseClick();
                bench.RunTicks(2 * Geos128Bench.TicksPerSecond);
                uint after = bench.PartChecksum(0, 14, 120, 110);
                string? menu = bench.Shot("geos menu", "click on the word geos", after != before ? "the picture changed" : "the picture did NOT change");
                Assert.That(after, Is.Not.EqualTo(before), "the geos menu did not open. Picture: " + menu);
            }
            finally
            {
                bench.WriteSamplesToReport();
            }
        }

        // ── Private methods ──

        // Opens drive B (the applications disk in the second drive), starts GEOWRITE 128 by a
        // double click, makes the new document "test" and types one line into it. Fails the
        // test where a step does not show its effect. Gives the picture with the typed line.
        // The places clicked are from the pictures of 2026-12-26: the drive B icon, the icon
        // of GEOWRITE 128 (first of the disk) and the Create box of geoWrite's first dialog.
        private static string? StartGeoWriteWithANewDocument(Geos128Bench bench, string disk)
        {
            Assert.That(Geos128Disk.PlaceOf(disk, Document), Is.EqualTo(-1), "the applications disk copy starts without a file " + Document);
            Assert.That(Geos128Disk.GeosClassOf(disk, "GEOWRITE 128"), Is.EqualTo("geoWrite    V2.1"), "the class name reader finds geoWrite on the disk copy");

            OpenDriveB(bench, "applications disk");

            // Start geoWrite: double click on the first icon.
            Assert.That(bench.MovePointerTo(104, 56), Is.True, "the pointer did not reach the icon of GEOWRITE 128");
            uint menuBefore = bench.PartChecksum(0, 0, 260, 12);
            bench.MouseDoubleClick();
            bench.RunTicks(35 * Geos128Bench.TicksPerSecond);
            uint menuAfter = bench.PartChecksum(0, 0, 260, 12);
            string? started = bench.Shot("geoWrite started", "double click on GEOWRITE 128", menuAfter != menuBefore ? "another menu bar" : "the deskTop's menu bar still");
            Assert.That(menuAfter, Is.Not.EqualTo(menuBefore), "geoWrite did not start: the menu bar is still the deskTop's. Picture: " + started);

            // "Create new document", then the name and RETURN.
            Assert.That(bench.MovePointerTo(200, 63), Is.True, "the pointer did not reach the Create box");
            bench.MouseClick();
            bench.RunTicks(8 * Geos128Bench.TicksPerSecond);
            bench.Shot("name asked", "click on Create", "see picture");
            bench.Type("TEST");
            bench.Press(HostKey.Return);
            bench.RunTicks(40 * Geos128Bench.TicksPerSecond);
            Assert.That(Geos128Disk.GeosClassOf(disk, Document), Is.EqualTo(WriteImageClass), "geoWrite did not make the document file on the disk copy");

            // One line of text. The keys are typed unshifted, so GEOS shows small letters.
            bench.Type("HELLO FROM RETROCORE");
            bench.RunTicks(3 * Geos128Bench.TicksPerSecond);
            return bench.Shot("typed", "typed a line into the document", "see picture");
        }

        // With a 1581 (or a 1581 partition) that is no GEOS disk yet as drive B: a click on the
        // drive B icon, YES to the convert question, then the fifth file of the boot disk (the
        // first icon of the second row) is copied from drive A to drive B
        // (CopyAFileFromDriveAToDriveB). Returns its name.
        // driveType of drive B ($848F) is 3 for a 1581 (GEOS source, inc/const.inc: DRV_1581).
        private static string ConvertDriveBAndCopyAFile(Geos128Bench bench)
        {
            const byte drive1581 = 3;
            OsTestReport? report = OsTestReport.Current;
            string copied = Geos128Disk.DirectoryNames(BootDisk(bench))[4];

            byte typeB = bench.Machine.Peek(GeosDriveTypeB);
            report?.Measure("GEOS driveType of drive B ($848F) after the boot", "3 (1581)", typeB.ToString(CultureInfo.InvariantCulture), typeB == drive1581);
            Assert.That(typeB, Is.EqualTo(drive1581), "GEOS did not find a 1581 as drive B at the boot");

            // A click on drive B: GEOS reads the disk and asks whether to convert it.
            Assert.That(bench.MovePointerTo(584, 74), Is.True, "the pointer did not reach the drive B icon");
            bench.MouseClick();
            bench.RunTicks(40 * Geos128Bench.TicksPerSecond);
            bench.Shot("convert question", "click on the drive B icon", "see picture");

            // YES is the left box of the question.
            Assert.That(bench.MovePointerTo(190, 110), Is.True, "the pointer did not reach the YES box");
            bench.MouseClick();
            bench.RunTicks(40 * Geos128Bench.TicksPerSecond);
            byte drive = bench.Machine.Peek(GeosCurDrive);
            string? converted = bench.Shot("converted", "click on YES", "GEOS curDrive " + drive.ToString(CultureInfo.InvariantCulture));
            Assert.That(drive, Is.EqualTo(9), "GEOS is not on drive B after the convert. Picture: " + converted);

            CopyAFileFromDriveAToDriveB(bench, copied);
            return copied;
        }

        // On the deskTop with drive B's disk a GEOS disk: goes to drive A, picks up the fifth
        // file of the boot disk (the first icon of the second row; the caller gives its name
        // for the report) and drops it on the drive B icon. A click selects the icon, a second
        // click picks it up, a click on the other drive's icon drops it (as tried 2026-12-26;
        // the manual's wording was not checked).
        internal static void CopyAFileFromDriveAToDriveB(Geos128Bench bench, string copied)
        {
            Assert.That(bench.MovePointerTo(584, 36), Is.True, "the pointer did not reach the drive A icon");
            bench.MouseClick();
            bench.RunTicks(30 * Geos128Bench.TicksPerSecond);
            Assert.That(bench.MovePointerTo(104, 95), Is.True, "the pointer did not reach the file icon");
            bench.MouseClick();
            bench.RunTicks(2 * Geos128Bench.TicksPerSecond);
            bench.Shot("file selected", "click on the icon of " + copied, "see picture");
            bench.MouseClick();
            bench.RunTicks(2 * Geos128Bench.TicksPerSecond);
            Assert.That(bench.MovePointerTo(584, 74), Is.True, "the pointer did not reach the drive B icon with the file");
            bench.MouseClick();
            bench.RunTicks(60 * Geos128Bench.TicksPerSecond);
            bench.Shot("file dropped on drive B", "second click on the icon, then a click on the drive B icon", "see picture");
        }

        // Makes a hard disk file with the CMD system and the two partitions of
        // C128CmdHdBench.InstallAndMakePartitions (the 1581 one the default). Returns its path.
        private static string MakeGeosHardDisk(string folder)
        {
            string hdFile = Path.Combine(folder, "geos.dhd");
            using (C128CmdHdBench maker = new C128CmdHdBench())
            {
                C128CmdHdBench.InstallAndMakePartitions(maker);
                maker.KeepDisk(hdFile);
            }
            return hdFile;
        }

        // Waits until the CMD HD has read its DOS from the disk (it then switches its boot ROM
        // out) and presses SWAP 9, so the hard disk answers as device 9 = GEOS drive B (GEOS
        // source, inc/const.inc; SWAP 9 is section 3 of the CMD HD manual).
        private static void StartHardDiskAsDevice9(Geos128Bench bench)
        {
            const int dosStartSeconds = 60;
            long deadline = bench.Ticks + (dosStartSeconds * Geos128Bench.TicksPerSecond);
            while (bench.CmdHd!.RomSwitchedIn && bench.Ticks < deadline)
            {
                bench.RunTicks(Geos128Bench.TicksPerSecond);
            }
            Assert.That(bench.CmdHd.RomSwitchedIn, Is.False, "the CMD HD did not start its DOS from the disk");
            bench.RunTicks(5 * Geos128Bench.TicksPerSecond);
            C128CmdHdBench.Press(bench.CmdHd, "swap9");
            bench.RunTicks(5 * Geos128Bench.TicksPerSecond);
            OsTestReport.Current?.Note("CMD HD: DOS started from the disk, SWAP 9 pressed.");
        }

        // Copies the 1581 partition named C128CmdHdBench.Emulation1581Name out of a hard disk
        // file into a .d81 file. The partition is found by its own header sector (track 40
        // sector 0: link to 40/3, the letter D, the disk name from byte 4; layout as in
        // Devices/RetroCore.Devices.IEC/src/D81DiskImage.cs), looked for at every 256 bytes:
        // the CMD partition table is not read. Returns false when no such sector is found.
        private static bool CopyOut1581Partition(string hdFile, string d81File)
        {
            const int sector = 256;
            const int headerAt = 39 * 40 * sector;
            const int imageBytes = 80 * 40 * sector;
            byte[] hd = File.ReadAllBytes(hdFile);
            string name = C128CmdHdBench.Emulation1581Name;
            for (int at = headerAt; at + (imageBytes - headerAt) <= hd.Length; at += sector)
            {
                if (hd[at] != 40 || hd[at + 1] != 3 || hd[at + 2] != (byte)'D')
                {
                    continue;
                }
                bool same = true;
                for (int i = 0; i < name.Length && same; i++)
                {
                    same = hd[at + 4 + i] == (byte)name[i];
                }
                if (!same)
                {
                    continue;
                }
                byte[] image = new byte[imageBytes];
                Array.Copy(hd, at - headerAt, image, 0, imageBytes);
                File.WriteAllBytes(d81File, image);
                return true;
            }
            return false;
        }

        // Clicks on the drive B icon of the deskTop and fails the test unless GEOS then works
        // on device 9 and the window title changed. Saves a picture.
        internal static void OpenDriveB(Geos128Bench bench, string who)
        {
            Assert.That(bench.MovePointerTo(584, 74), Is.True, who + ": the pointer did not reach the drive B icon");
            uint titleBefore = bench.PartChecksum(200, 16, 240, 12);
            bench.MouseClick();
            bench.RunTicks(40 * Geos128Bench.TicksPerSecond);
            uint titleAfter = bench.PartChecksum(200, 16, 240, 12);
            byte drive = bench.Machine.Peek(GeosCurDrive);
            string? opened = bench.Shot(who + " drive B opened", who + ": click on the drive B icon", "GEOS curDrive " + drive.ToString(CultureInfo.InvariantCulture));
            OsTestReport.Current?.Measure(who + ": GEOS curDrive ($8489) after the click on drive B", "9", drive.ToString(CultureInfo.InvariantCulture), drive == 9);
            Assert.That(drive, Is.EqualTo(9), who + ": the deskTop did not go to drive B. Picture: " + opened);
            Assert.That(titleAfter, Is.Not.EqualTo(titleBefore), who + ": the window title did not change to drive B's disk. Picture: " + opened);
        }

        // Whether the bytes of what are somewhere in data, in one piece.
        private static bool Contains(byte[] data, byte[] what)
        {
            for (int at = 0; at + what.Length <= data.Length; at++)
            {
                int same = 0;
                while (same < what.Length && data[at + same] == what[same])
                {
                    same++;
                }
                if (same == what.Length)
                {
                    return true;
                }
            }
            return false;
        }

        // Deletes a folder of disk copies a bench was told to keep.
        internal static void DeleteFolder(string folder)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
            }
        }

        // Starts GEOS and runs until the machine is at rest; fails the test when the picture is
        // not the deskTop. Writes the directory order of the boot disk copy into the report.
        internal static void BootToDeskTop(Geos128Bench bench)
        {
            OsTestReport? report = OsTestReport.Current;
            report?.Note("Directory order of the boot disk copy before the boot: " + string.Join(", ", Geos128Disk.DirectoryNames(BootDisk(bench))));
            bench.StartGeosFromBasic();
            bool rest = bench.RunSteps(AtRest);
            Geos128DeskTopCheck deskTop = bench.Columns == 80 ? Geos128DeskTopCheck.On80(bench) : Geos128DeskTopCheck.On40(bench);
            string? picture = bench.Shot("deskTop", "boot", deskTop.Passed ? "deskTop" : "NOT the deskTop: " + deskTop.Found);
            Assert.That(deskTop.Passed, Is.True, "the boot did not reach the deskTop" + (rest ? string.Empty : " (deadline)") + ". Found: " + deskTop.Found + ". Picture: " + picture);
        }

        private static string BootDisk(Geos128Bench bench)
        {
            return Path.Combine(bench.TempFolder, Geos128Bench.SystemDisk);
        }

        // Puts the 1351 driver where the joystick driver is in the directory, and the other
        // way round, so the 1351 driver is the first input driver on the disk copy.
        internal static void MouseDriverFirst(string diskCopyPath)
        {
            Geos128Disk.SwapDirectoryEntries(diskCopyPath, JoystickDriver, MouseDriver);
            List<string> names = Geos128Disk.DirectoryNames(diskCopyPath);
            Assert.That(names.IndexOf(MouseDriver), Is.LessThan(names.IndexOf(JoystickDriver)), "the 1351 driver now stands before the joystick driver");
        }

        // The boot disk for a geoRAM: the 1351 driver first, GEOBOOT128 replaced by the one
        // for a geoRAM with a 1571, and the standard 128 CONFIGURE replaced by 128 CONFIGURE_r.
        private static void GeoRamBootDisk(string diskCopyPath)
        {
            MouseDriverFirst(diskCopyPath);
            string extras = TestRoms.InstalledFolder(
                "GEOS 128 boot and CONFIGURE files for geoRAM",
                Path.Combine("Machines", "C128", "Disks", "GEOS128-extras"),
                GeoRamBootFile,
                GeoRamConfigureFile);
            int filesBefore = Geos128Disk.DirectoryNames(diskCopyPath).Count;
            GeosConvertFile.PutOnDiskFile(diskCopyPath, Path.Combine(extras, GeoRamBootFile));
            Assert.That(GeosConvertFile.DeleteFromDiskFile(diskCopyPath, "128 CONFIGURE"), Is.True, "the standard 128 CONFIGURE was on the disk copy");
            GeosConvertFile.PutOnDiskFile(diskCopyPath, Path.Combine(extras, GeoRamConfigureFile));
            List<string> names = Geos128Disk.DirectoryNames(diskCopyPath);
            Assert.That(names.Count, Is.EqualTo(filesBefore), "same number of files as before");
            Assert.That(names.Contains("128 CONFIGURE_r"), Is.True, "128 CONFIGURE_r is on the disk copy");
            Assert.That(names.Contains("128 CONFIGURE"), Is.False, "the standard 128 CONFIGURE is gone");
        }

        // The boot disk for the CMD HD test: the 1351 driver first, and 128 CONFIGURE replaced
        // by the one with CMD HD support (same name, so it takes the same directory place).
        private static void CmdHdBootDisk(string diskCopyPath)
        {
            MouseDriverFirst(diskCopyPath);
            string extras = TestRoms.InstalledFolder(
                "GEOS 128 CONFIGURE with CMD HD support",
                Path.Combine("Machines", "C128", "Disks", "GEOS128-extras"),
                CmdHdConfigureFile);
            List<string> before = Geos128Disk.DirectoryNames(diskCopyPath);
            GeosConvertFile.PutOnDiskFile(diskCopyPath, Path.Combine(extras, CmdHdConfigureFile));
            Assert.That(Geos128Disk.DirectoryNames(diskCopyPath), Is.EqualTo(before), "same files in the same order");
        }

        private static string Change(uint before, uint after)
        {
            return "$" + before.ToString("X8", CultureInfo.InvariantCulture) + " before, $" + after.ToString("X8", CultureInfo.InvariantCulture) + " after";
        }

        private static bool AtRest(Geos128Bench bench)
        {
            return bench.AtRest(3);
        }
    }
}
