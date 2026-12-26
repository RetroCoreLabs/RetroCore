//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Paths;
using NUnit.Framework;
using RetroCore.Testing;
using RetroCore.Chips.Cirrus;
using RetroCore.Devices.Isa;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Run by name: Windows 95 on the 486 CS4031 board with the Cirrus Logic CL-GD5428 card
    /// (card <c>gd5428</c> in slot 5) changes its display to Windows 95's own Cirrus driver
    /// through the Display settings, restarts, and runs in a bigger mode of the card; once with
    /// the card's 1 MB and once with 2 MB.
    /// </summary>
    /// <remarks>
    /// <para>The machine is driven only through its keyboard (<see cref="GuestDesktopDriver"/>).
    /// A copy of the installed disk is booted, so the kept image is never written. Frames go to
    /// <see cref="OutputFolder"/>.</para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class PcAtWin95CirrusTests
    {
        // ── Fields ──

        private PcAt486Cs4031Machine _machine = null!;

        // ── Constants ──

        // The documentation pictures' folder under docs/images.
        private const string DocsFolder = "windows-95/cirrus";

        // ── Delegates ──

        // The steps of one run after the Cirrus driver is in and Windows runs on it at 640 x 480.
        private delegate void RunSteps(GuestDesktopDriver keys, CirrusGd5428 chip, int label640);

        // ── Properties ──

        /// <summary>
        /// Gets the folder the frames of a run go to (in the temp folder).
        /// </summary>
        public static string OutputFolder => Path.Combine(Path.GetTempPath(), "retrocore-win95-cirrus");

        // ── Public methods ──

        /// <summary>
        /// Lets go of the machine of the run.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            _machine?.Dispose();
        }

        /// <summary>
        /// The 1 MB card: changes the display to the Cirrus driver and runs at 800 x 600 and
        /// 1024 x 768 in 256 colours, 800 x 600 in High Color (16 bit) and 640 x 480 in True
        /// Color (24 bit).
        /// </summary>
        [Test]
        [Explicit("OS run of many minutes; needs unittest-windows-95-ami486.img in the PC/AT HardDisks folder, windows-95-oem-a-000-27722.iso in its CD folder, and the Cirrus BIOS SVGA141.ROM")]
        public void Windows95_InstallsTheCirrusDriver_AndRunsInBiggerModes()
        {
            RunOnACopy(new[] { "--isa2=empty", "--isa5=gd5428", "--cdrom=true" }, true, OneMegabyteSteps);
        }

        /// <summary>
        /// The 2 MB card (card setting <c>memory=2M</c>) with Cirrus's BIOS 1.21, which finds the
        /// second megabyte (BIOS 1.41 does not look for it, see
        /// <see cref="PcAtCirrusCardTests.CirrusBios141_OnTheTwoMegabyteCard_SaysOneMegabyte"/>):
        /// the Cirrus driver then offers the modes that need more than 1 MB, and Windows runs in
        /// them.
        /// </summary>
        [Test]
        [Explicit("OS run of many minutes; needs unittest-windows-95-ami486.img in the PC/AT HardDisks folder, windows-95-oem-a-000-27722.iso in its CD folder, and the Cirrus BIOS 5428.bin")]
        public void Windows95_TwoMegabyteCard_RunsInTheModesOverOneMegabyte()
        {
            string bios = Path.Combine(RetroCorePaths.GetMachineRomsRoot(typeof(PcAt386Machine)), "Cirrus-CL-GD5428-86Box-roms", CirrusGd5428Card.BiosFile121);
            Assert.That(File.Exists(bios), Is.True, "missing " + bios);
            RunOnACopy(new[] { "--isa2=empty", "--isa5=gd5428,memory=2M", "--cdrom=true", "--rom:gd5428.bios=" + bios }, false, TwoMegabyteSteps);
        }

        // ── Private methods ──

        // Boots a copy of the installed disk with the given machine arguments, installs the
        // Cirrus driver, restarts on it at 640 x 480 x 256 and runs the steps.
        private void RunOnACopy(string[] args, bool docsPictures, RunSteps steps)
        {
            string media = RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine));
            string disk = Path.Combine(media, "HardDisks", "unittest-windows-95-ami486.img");
            string cd = Path.Combine(media, "CD", "windows-95-oem-a-000-27722.iso");
            Assert.That(File.Exists(disk), Is.True, "missing " + disk);
            Assert.That(File.Exists(cd), Is.True, "missing " + cd);

            string folder = OutputFolder;
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
            Directory.CreateDirectory(folder);

            _machine = AmiCs4031Setup.PreparedBoard("1.44", disk);
            _machine.ConfigureFromArgs(args);
            Assert.That(_machine.CardSetupProblems(), Is.Empty);
            Assert.That(_machine.Video, Is.SameAs(_machine.CirrusChip), "the Cirrus chip is the screen");
            TestContext.Progress.WriteLine("the card carries " + (_machine.CirrusChip.InstalledMemoryBytes / 1024) + " KB of display memory");

            string copy = Path.Combine(Path.GetTempPath(), "retrocore-win95-cirrus-" + Guid.NewGuid().ToString("N") + ".img");
            File.Copy(disk, copy);
            OsTestReport.Current?.Media("disk image (the run used a temp copy)", disk);
            File.SetAttributes(copy, FileAttributes.Normal);
            GuestDesktopDriver keys = new GuestDesktopDriver(_machine, folder, null);
            bool passed = false;
            try
            {
                Assert.That(_machine.MountHardDiskFile(0, copy), Is.True);
                Assert.That(_machine.MountFile("cdrom", 0, cd, true), Is.True, "the Windows 95 CD in the CD-ROM drive");

                CirrusGd5428 chip = _machine.CirrusChip;
                int label640 = InstallTheCirrusDriver(keys, chip, docsPictures);
                steps(keys, chip, label640);
                passed = true;
            }
            finally
            {
                _machine.UnmountHardDisk(0);
                if (passed)
                {
                    try { File.Delete(copy); } catch (IOException) { }
                }
                else
                {
                    try { File.Move(copy, Path.Combine(folder, "disk.img"), true); } catch (IOException) { }
                }
            }
        }

        // From the start: the Display settings change the display type to "Cirrus Logic", the
        // restart comes up through the Cirrus driver at 640 x 480 x 256. Gives back the white
        // pixels of the Recycle Bin's label there.
        private int InstallTheCirrusDriver(GuestDesktopDriver keys, CirrusGd5428 chip, bool docsPictures)
        {
            _machine.Reset();
            keys.Settle(150, 400, 10);
            keys.Shot("desktop");
            TestContext.Progress.WriteLine("chip shows " + chip.Capabilities.VideoMode);
            keys.Key(HostKey.Escape);
            keys.Settle(4, 40);
            keys.Shot("desktop-clear");

            // Start, Run: the Display control panel on its Settings page.
            keys.CtrlKey(HostKey.Escape);
            keys.Settle(4, 40);
            keys.Type("r");
            keys.Settle(6, 60);
            keys.Type("control desk.cpl,,3\r");
            keys.Settle(20, 200);
            keys.Shot("display-settings");
            keys.Alt('t');
            keys.Settle(10, 100);
            keys.Shot("change-display-type");
            keys.MouseHome();
            keys.MouseTo(398, 119);
            keys.Settle(2, 20);
            keys.Shot("pointer-on-change");
            keys.Click();
            keys.Settle(30, 600);
            keys.Shot("select-device");
            keys.Alt('a');
            keys.Settle(30, 600);
            keys.Shot("all-devices");
            keys.Type("cirrus");
            keys.Settle(10, 100);
            keys.Shot("cirrus-maker");
            keys.Key(HostKey.Tab);
            keys.Key(HostKey.Home);
            keys.Settle(4, 40);
            keys.Shot("cirrus-logic");
            keys.Key(HostKey.Return);
            keys.Settle(300, 600, 10);
            keys.Shot("adapter-changed");
            keys.Key(HostKey.Return);
            keys.Settle(10, 100);
            keys.Shot("closed");
            keys.Key(HostKey.Return);
            keys.Settle(10, 200);
            keys.Shot("restart-question");
            keys.Key(HostKey.Return);
            // The restart: Windows comes up with the Cirrus driver in the card's packed
            // 256-colour 640 x 480 mode (measured 2026-11-19, after the pattern-row fix in
            // the chip's BitBLT engine).
            keys.Settle(300, 1500, 10);
            keys.Shot("restarted");
            TestContext.Progress.WriteLine("chip shows " + chip.Capabilities.VideoMode);
            Assert.That(chip.IsGraphicsMode, Is.True, "the card is in a graphics mode");
            Assert.That(chip.Capabilities.Width, Is.EqualTo(640), "the picture's width after the restart");
            Assert.That(chip.Capabilities.ColorDepth, Is.EqualTo(8), "256 colours after the restart");
            RetroCore.Machines.Sun4m.Tests.FrameProof.AssertShowsSomething(chip, "windows95-cirrus-640x480", 0.10);

            if (docsPictures)
            {
                GuestDesktopDriver.DocsPicture(_machine, DocsFolder, "05-cirrus-640x480x256");
            }

            // The Welcome window closed: the bare desktop.
            keys.Key(HostKey.Escape);
            keys.Settle(4, 40);
            int label640 = RecycleBinLabelWhite(chip);
            TestContext.Progress.WriteLine("Recycle Bin label: " + label640 + " white pixels");
            Assert.That(label640, Is.GreaterThan(50), "the Recycle Bin's label is drawn");
            return label640;
        }

        // The 1 MB card after the driver is in: 800 x 600 and 1024 x 768 in 256 colours, High
        // Color at 800 x 600, True Color at 640 x 480.
        private void OneMegabyteSteps(GuestDesktopDriver keys, CirrusGd5428 chip, int label640)
        {
            // The Display settings again, to pick bigger desktops. Until 2026-11-19 opening
            // them ended on "A fatal exception 0E has occurred at 0137:BFF9A07C": the CPU's
            // RET imm16 added to SP alone on a 32-bit stack (fixed in the x86 CPU).
            OpenDisplaySettings(keys);
            Assert.That(chip.IsGraphicsMode, Is.True, "the Display settings open (a text screen here is Windows' fatal exception screen)");
            keys.Alt('c');
            keys.AltKey(HostKey.Down);
            keys.Settle(4, 40);
            keys.Shot("palette-list");
            GuestDesktopDriver.DocsPicture(_machine, DocsFolder, "06-colour-palettes");
            keys.Key(HostKey.Escape);
            keys.Settle(4, 40);

            // 800 x 600 and 1024 x 768 in 256 colours: the desktop area slider, no restart.
            // The Recycle Bin's label has as many white pixels as at 640 x 480: until
            // 2026-11-19 the chip took the pixel mask SR2 in the wrong order and lost the
            // right-hand columns of letters in this mode ("Fecycle Bir").
            ResizeDesktop(keys, 1);
            AssertMode(chip, 800, 600, 8);
            Assert.That(RecycleBinLabelWhite(chip), Is.EqualTo(label640), "the Recycle Bin's label at 800 x 600");
            GuestDesktopDriver.DocsPicture(_machine, DocsFolder, "07-cirrus-800x600x256");
            OpenDisplaySettings(keys);
            ResizeDesktop(keys, 2);
            AssertMode(chip, 1024, 768, 8);
            Assert.That(RecycleBinLabelWhite(chip), Is.EqualTo(label640), "the Recycle Bin's label at 1024 x 768");
            GuestDesktopDriver.DocsPicture(_machine, DocsFolder, "08-cirrus-1024x768x256");

            // High Color (16 bit) at 800 x 600: 937 500 bytes, inside the card's 1 MB. A new
            // colour depth needs a restart.
            OpenDisplaySettings(keys);
            ChangeColoursAndRestart(keys, 2, 1, "high-colour-800");
            AssertMode(chip, 800, 600, 16);
            GuestDesktopDriver.DocsPicture(_machine, DocsFolder, "09-cirrus-800x600x16bit");

            // True Color (24 bit) at 640 x 480: 921 600 bytes, inside the 1 MB.
            OpenDisplaySettings(keys);
            ChangeColoursAndRestart(keys, 3, 0, "true-colour-640");
            AssertMode(chip, 640, 480, 24);
            // The Welcome window comes back after the restart; its edge is in the label's columns.
            keys.Key(HostKey.Escape);
            keys.Settle(4, 40);
            Assert.That(RecycleBinLabelWhite(chip), Is.EqualTo(label640), "the Recycle Bin's label in True Color");
            GuestDesktopDriver.DocsPicture(_machine, DocsFolder, "10-cirrus-640x480x24bit");
        }

        // The 2 MB card after the driver is in: the colour list and the desktop area slider as
        // the driver offers them with 2 MB, then High Color at 1024 x 768 and True Color at
        // 800 x 600, the two modes over 1 MB.
        private void TwoMegabyteSteps(GuestDesktopDriver keys, CirrusGd5428 chip, int label640)
        {
            OpenDisplaySettings(keys);
            keys.Alt('c');
            keys.AltKey(HostKey.Down);
            keys.Settle(4, 40);
            keys.Shot("palette-list-2mb");
            GuestDesktopDriver.DocsPicture(_machine, DocsFolder, "11-2mb-colour-palettes");
            keys.Key(HostKey.Escape);
            keys.Settle(4, 40);
            keys.Alt('d');
            keys.Key(HostKey.End);
            keys.Settle(4, 40);
            keys.Shot("slider-largest-2mb");
            GuestDesktopDriver.DocsPicture(_machine, DocsFolder, "12-2mb-desktop-area-largest");
            keys.Key(HostKey.Escape);
            keys.Settle(10, 100);

            // High Color (16 bit) at 1024 x 768: 1 572 864 bytes, only in 2 MB.
            OpenDisplaySettings(keys);
            ChangeColoursAndRestart(keys, 2, 2, "high-colour-1024", true);
            AssertMode(chip, 1024, 768, 16);
            GuestDesktopDriver.DocsPicture(_machine, DocsFolder, "13-2mb-1024x768x16bit");
            // The Welcome window that opens after the restart takes the keys: closed first.
            keys.Key(HostKey.Escape);
            keys.Settle(4, 40);

            // 256 colours at 1280 x 1024: 1 310 720 bytes, only in 2 MB (interlaced on this
            // chip, data book page 1). True Color stops at 640 x 480 on the 5428 (same page), so
            // the driver lists no 24-bit mode above it, measured with 2 MB.
            OpenDisplaySettings(keys);
            ChangeColoursAndRestart(keys, 1, 3, "256-colours-1280", true);
            AssertMode(chip, 1280, 1024, 8);
            GuestDesktopDriver.DocsPicture(_machine, DocsFolder, "14-2mb-1280x1024x256");
        }

        // Start, Run: the Display control panel on its Settings page.
        private static void OpenDisplaySettings(GuestDesktopDriver keys)
        {
            keys.CtrlKey(HostKey.Escape);
            keys.Settle(4, 40);
            keys.Type("r");
            keys.Settle(6, 60);
            keys.Type("control desk.cpl,,3\r");
            keys.Settle(20, 200);
            keys.Shot("settings");
        }

        // On the open Settings page: the colour list to an entry (0 = 16 colours, 1 = 256,
        // 2 = High Color, 3 = True Color) and the desktop area slider to a step, OK, and Yes to
        // "You must restart your computer before the new settings will take effect"; then the
        // restart. A new colour depth alone brings no monitor question; a new desktop size with it
        // first asks "Do you want to specify a monitor now?" (measured with 2 MB), answered No.
        private static void ChangeColoursAndRestart(GuestDesktopDriver keys, int colours, int step, string name, bool monitorQuestion = false)
        {
            if (monitorQuestion)
            {
                // The colour list only holds the depths that fit at the slider's size (True
                // Color is not listed while it stands at 1024 x 768 on 2 MB): the size first.
                keys.Alt('d');
                keys.Key(HostKey.Home);
                keys.Repeat(HostKey.Right, step);
            }
            keys.Alt('c');
            keys.Key(HostKey.Home);
            keys.Repeat(HostKey.Down, colours);
            keys.Alt('d');
            keys.Key(HostKey.Home);
            keys.Repeat(HostKey.Right, step);
            keys.Settle(4, 40);
            keys.Shot(name);
            keys.Key(HostKey.Return);
            keys.Settle(10, 200);
            if (monitorQuestion)
            {
                keys.Shot(name + "-monitor-question");
                keys.Alt('n');
                keys.Settle(10, 200);
            }
            keys.Shot(name + "-restart-question");
            keys.Alt('y');
            keys.Settle(300, 1500, 10);
            keys.Shot(name + "-restarted");
        }

        // On the open Settings page: the desktop area slider to a step (0 = 640 x 480, 1 = 800
        // x 600, 2 = 1024 x 768), OK, No to "specify a monitor now?", OK to the resize notice,
        // and Yes to "keep this setting?" (its default button is No).
        private static void ResizeDesktop(GuestDesktopDriver keys, int step)
        {
            keys.Alt('d');
            keys.Key(HostKey.Home);
            keys.Repeat(HostKey.Right, step);
            keys.Settle(4, 40);
            keys.Shot("slider-" + step);
            keys.Key(HostKey.Return);
            keys.Settle(10, 200);
            keys.Shot("monitor-question");
            keys.Alt('n');
            keys.Settle(10, 200);
            keys.Shot("resize-notice");
            keys.Key(HostKey.Return);
            keys.Settle(30, 300);
            keys.Shot("keep-question");
            keys.Alt('y');
            keys.Settle(10, 100);
            keys.Shot("kept-" + step);
        }

        // White pixels of the Recycle Bin's label under its icon (columns 0-79, lines 185-199):
        // the desktop's icons and labels stay at the same place in every desktop size.
        private static int RecycleBinLabelWhite(CirrusGd5428 chip)
        {
            uint[] frame = chip.GetDisplayBuffer()!;
            int width = chip.Capabilities.Width;
            int white = 0;
            for (int y = 185; y < 200; y++)
            {
                for (int x = 0; x < 80; x++)
                {
                    if ((frame[y * width + x] & 0x00FF_FFFFu) == 0x00FF_FFFFu)
                    {
                        white++;
                    }
                }
            }
            return white;
        }

        // The chip shows the picture size and colour depth given, and the picture is not blank:
        // at least 4 % of it differs from the background (the bare desktop at 800 x 600 is
        // 5.7 %, measured 2026-11-19, most of it one teal).
        private static void AssertMode(CirrusGd5428 chip, int width, int height, int depth)
        {
            TestContext.Progress.WriteLine("chip shows " + chip.Capabilities.VideoMode);
            Assert.That(chip.IsGraphicsMode, Is.True, "the card is in a graphics mode");
            Assert.That(chip.Capabilities.Width, Is.EqualTo(width), "the picture's width");
            Assert.That(chip.Capabilities.Height, Is.EqualTo(height), "the picture's height");
            Assert.That(chip.Capabilities.ColorDepth, Is.EqualTo(depth), "the colour depth");
            RetroCore.Machines.Sun4m.Tests.FrameProof.AssertShowsSomething(chip, "windows95-cirrus-" + width + "x" + height + "x" + depth, 0.04);
        }
    }
}
