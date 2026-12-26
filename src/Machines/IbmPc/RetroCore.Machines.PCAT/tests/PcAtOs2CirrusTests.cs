//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Paths;
using NUnit.Framework;
using RetroCore.Testing;
using RetroCore.Chips.Cirrus;
using RetroCore.Devices.Isa;
using RetroCore.Media.DiskFiles;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Run by name: OS/2 Warp 3 on the 486 CS4031 board with the Cirrus GD5428 card as the
    /// screen installs the Cirrus display driver from the Warp 3 CD through Selective Install
    /// (Primary Display) and, after the restart, runs its desktop in a Cirrus mode at 640 x 480,
    /// then at 800 x 600, 1024 x 768 and 640 x 480 in 65536 colours picked on the Screen page
    /// of the System settings.
    /// </summary>
    /// <remarks>
    /// <para>Selective Install is started from a STARTUP.CMD added to a copy of the installed
    /// disk, as in <see cref="PcAtOs2SoundBlasterTests"/>; the frames of each step go to
    /// <see cref="OutputFolder"/>.</para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class PcAtOs2CirrusTests
    {
        // ── Fields ──

        private PcAt486Cs4031Machine _machine = null!;

        // The port log of the 65536-colour start, or null when it is off.
        private CirrusPortTrace? _trace;

        // ── Constants ──

        // The folder under docs/images for the OS/2 page's pictures.
        private const string DocsFolder = "os2-warp3/cirrus";

        // The line of 1024 x 768 x 65536 in the Screen page's list with 2 MB, counted from the
        // first line (640 x 480 x 256).
        private const int Line1024x768x65536 = 6;

        // The same in the list of IBM's v0.41 driver, which has 640, 800 and 1024 in 256 and in
        // 65536 colours and 640 x 480 in 16 million (seen 2026-11-20; no 1280 x 1024 line).
        private const int Line1024x768x65536Ibm041 = 5;

        // ── Delegates ──

        // The steps of one run after the restart on the Cirrus driver at 640 x 480 x 256.
        private delegate void RunSteps(GuestDesktopDriver keys, CirrusGd5428 chip);

        // ── Properties ──

        /// <summary>
        /// Gets the folder the frames of a run go to: <c>Screenshots/os2-warp3-cirrus</c> in the
        /// PC/AT media folder (beside its <c>Media</c> folder), where they can be looked at.
        /// </summary>
        public static string OutputFolder => Path.Combine(
            Path.GetDirectoryName(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)).TrimEnd('\\', '/'))!,
            "Screenshots", "os2-warp3-cirrus");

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
        /// The 1 MB card: installs the Cirrus display driver and shows the desktop in the Cirrus
        /// modes up to 1 MB.
        /// </summary>
        [Test]
        [Explicit("OS run of many minutes; needs unittest-os2-warp3.img in the PC/AT HardDisks folder and os2-warp3-blue-8200-en.iso in its CD folder")]
        public void Os2Warp3_SelectiveInstallAddsTheCirrusDriver_AndRunsInACirrusMode()
        {
            RunOnACopy(new[] { "--isa2=empty", "--isa5=gd5428", "--cdrom=true" }, true, OneMegabyteSteps);
        }

        /// <summary>
        /// The 2 MB card (card setting <c>memory=2M</c>) with Cirrus's BIOS 1.21, which finds the
        /// second megabyte (BIOS 1.41 does not look for it): the Screen page then lists the modes
        /// over 1 MB, and the desktop runs in them.
        /// </summary>
        [Test]
        [Explicit("OS run of many minutes; needs unittest-os2-warp3.img in the PC/AT HardDisks folder, os2-warp3-blue-8200-en.iso in its CD folder and the Cirrus BIOS 5428.bin")]
        public void Os2Warp3_TwoMegabyteCard_RunsInTheModesOverOneMegabyte()
        {
            string bios = Path.Combine(RetroCorePaths.GetMachineRomsRoot(typeof(PcAt386Machine)), "Cirrus-CL-GD5428-86Box-roms", CirrusGd5428Card.BiosFile121);
            Assert.That(File.Exists(bios), Is.True, "missing " + bios);
            RunOnACopy(new[] { "--isa2=empty", "--isa5=gd5428,memory=2M", "--cdrom=true", "--rom:gd5428.bios=" + bios }, false, TwoMegabyteSteps);
        }

        /// <summary>
        /// The 2 MB card with BIOS 1.21 and IBM's later Cirrus driver for OS/2, version 0.41 (1996,
        /// "Cirrus Logic 5426, 5428, 5430, 5434 (IBM BBS)"), installed the way its
        /// README describes for an unattended install: <c>SETUP C:\CIR041 C: CID</c>, then
        /// <c>DSPINSTL /pd:C:\OS2\INSTALL\CL54XBB.DSC /S:C:\CIR041 /T:C: /res:640x480x256 /u</c>;
        /// after the restart 1024 x 768 x 65536 (its README: 2 MB for that mode) is picked on the
        /// Screen page of System.
        /// </summary>
        /// <remarks>
        /// <para>The driver comes from <c>Downloads/wayback-hobbes/CL_54xx_041/CL_54xx_041.zip</c>
        /// in the PC/AT media folder (SOURCE.txt beside it says where it was found). The test reads
        /// the zip in memory and writes its files into C:\CIR041 on the temp copy of the disk; the
        /// README's unattended install takes any source folder. A diskette was tried first: OS/2's
        /// own floppy driver answered "The A: device is not ready" (BUGS.md).</para>
        /// </remarks>
        [Test]
        [Explicit("OS run of many minutes; needs unittest-os2-warp3.img in the PC/AT HardDisks folder, the Cirrus BIOS 5428.bin and CL_54xx_041.zip in the PC/AT Downloads folder")]
        public void Os2Warp3_TwoMegabyteCard_IbmDriver041_RunsIn1024x768x65536()
        {
            string bios = Path.Combine(RetroCorePaths.GetMachineRomsRoot(typeof(PcAt386Machine)), "Cirrus-CL-GD5428-86Box-roms", CirrusGd5428Card.BiosFile121);
            Assert.That(File.Exists(bios), Is.True, "missing " + bios);
            string mediaRoot = RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine));
            string zip = Path.Combine(Path.GetDirectoryName(mediaRoot.TrimEnd('\\', '/'))!, "Downloads", "wayback-hobbes", "CL_54xx_041", "CL_54xx_041.zip");
            Assert.That(File.Exists(zip), Is.True, "missing " + zip);
            string disk = Path.Combine(mediaRoot, "HardDisks", "unittest-os2-warp3.img");
            Assert.That(File.Exists(disk), Is.True, "missing " + disk);

            string folder = OutputFolder + "-v041";
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
            Directory.CreateDirectory(folder);
            _machine = AmiCs4031Setup.PreparedBoard("1.44", disk);
            _machine.ConfigureFromArgs(new[] { "--isa2=empty", "--isa5=gd5428,memory=2M", "--rom:gd5428.bios=" + bios });
            CirrusGd5428 chip = _machine.CirrusChip!;

            string copy = Path.Combine(Path.GetTempPath(), "retrocore-os2-cirrus041-" + Guid.NewGuid().ToString("N") + ".img");
            OsTestReport.Current?.Media("disk image (the run used a temp copy)", disk);
            OsTestReport.Current?.Media("driver package (its files copied into C:\\CIR041 on the temp copy)", zip);
            System.Collections.Generic.List<DiskImageFileToAdd> files = DriverFiles(zip, "\\CIR041\\");
            // Two stages, one per start, each kept from running again by a marker file.
            files.Add(new DiskImageFileToAdd("\\STARTUP.CMD", Encoding.ASCII.GetBytes(
                "IF EXIST C:\\CL041A EXIT\r\n" +
                "ECHO 1>C:\\CL041A\r\n" +
                "CALL C:\\CIR041\\SETUP.CMD C:\\CIR041 C: CID\r\n" +
                "C:\\OS2\\INSTALL\\DSPINSTL.EXE /pd:C:\\OS2\\INSTALL\\CL54XBB.DSC /S:C:\\CIR041 /T:C: /res:640x480x256 /u\r\n" +
                "EXIT\r\n")));
            DiskImageFiles.CopyWithFiles(disk, copy, 0, files);
            File.SetAttributes(copy, FileAttributes.Normal);
            GuestDesktopDriver keys = new GuestDesktopDriver(_machine, folder, null);
            try
            {
                Assert.That(_machine.MountHardDiskFile(0, copy), Is.True);

                // Stage 1: the files and the driver at 640 x 480 x 256, on the VGA desktop.
                _machine.Reset();
                keys.Settle(400, 1200, 20);
                keys.Shot("desktop");
                for (int chunk = 1; chunk <= 40; chunk++)
                {
                    _machine.Run(50_000_000);
                }
                keys.Shot("stage1-done");
                ShutDownAndRestart(keys, "stage1");
                chip.GetDisplayBuffer();
                TestContext.Progress.WriteLine("after the first install the chip shows " + chip.Capabilities.VideoMode);
                keys.Shot("restarted-640x480x256");
                Assert.That(chip.Capabilities.ColorDepth, Is.EqualTo(8), "256 colours: the v0.41 Cirrus driver, not the VGA one");
                Assert.That(chip.Capabilities.Width, Is.EqualTo(640), "the picture's width");
                RetroCore.Machines.Sun4m.Tests.FrameProof.AssertShowsSomething(chip, "os2-warp3-cirrus041-640x480x256", 0.10);
                GuestDesktopDriver.DocsPicture(_machine, DocsFolder, "20-ibm041-desktop-640x480x256");

                // Stage 2: 1024 x 768 x 65536 picked on the Screen page of System, as its README
                // says (step 11), then a restart: the same steps as the CD driver's 2 MB test.
                keys.Key(HostKey.F3);
                keys.Settle(10, 200, 4);
                TwoMegabyteSteps(keys, chip, Line1024x768x65536Ibm041, "2");
            }
            finally
            {
                _machine.UnmountHardDisk(0);
                try { File.Move(copy, Path.Combine(Path.GetTempPath(), "retrocore-os2-cirrus041-disk.img"), true); } catch (IOException) { }
            }
        }

        // ── Private methods ──

        // Boots a copy of the installed disk with the given machine arguments, installs the
        // Cirrus driver through Selective Install, restarts on it at 640 x 480 x 256 and runs
        // the steps.
        private void RunOnACopy(string[] args, bool docsPictures, RunSteps steps)
        {
            string media = RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine));
            string disk = Path.Combine(media, "HardDisks", "unittest-os2-warp3.img");
            string cd = Path.Combine(media, "CD", "os2-warp3-blue-8200-en.iso");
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
            CirrusGd5428 chip = _machine.CirrusChip!;
            Assert.That(_machine.Video, Is.SameAs(chip), "the Cirrus chip is the screen");

            string copy = Path.Combine(Path.GetTempPath(), "retrocore-os2-cirrus-" + Guid.NewGuid().ToString("N") + ".img");
            File.Copy(disk, copy);
            OsTestReport.Current?.Media("disk image (the run used a temp copy)", disk);
            File.SetAttributes(copy, FileAttributes.Normal);
            PcAtOs2ShutdownDiagnosticTests.AddRootFile(copy, "STARTUP CMD", Encoding.ASCII.GetBytes(
                // Selective Install runs once: the marker file stops it after the restart.
                "IF EXIST C:\\INSTDONE EXIT\r\nECHO DONE>C:\\INSTDONE\r\nSTART /PM C:\\OS2\\INSTALL\\INSTALL.EXE\r\nEXIT\r\n"));
            // The ATAPI filter, as in the Sound Blaster test: the disk's CONFIG.SYS leaves it out.
            PcAtOs2ShutdownDiagnosticTests.ReplaceInRootFile(copy, "CONFIG  SYS", "BASEDEV=IBM1S506.ADD\r\n", "BASEDEV=IBM1S506.ADD\r\nBASEDEV=IBMIDECD.FLT\r\n");
            GuestDesktopDriver keys = new GuestDesktopDriver(_machine, folder, null);
            try
            {
                Assert.That(_machine.MountHardDiskFile(0, copy), Is.True);
                Assert.That(_machine.MountFile("cdrom", 0, cd, true), Is.True, "the Warp 3 CD in the CD-ROM drive");

                _machine.Reset();
                keys.Settle(400, 1200, 20);
                keys.Shot("desktop");
                TestContext.Progress.WriteLine("chip shows " + chip.Capabilities.VideoMode);
                keys.Key(HostKey.F3);
                keys.Settle(10, 200, 4);
                keys.Shot("selective-install");
                keys.MouseHome();
                keys.MouseTo(300, 40);
                keys.Click();
                keys.Settle(4, 40);
                keys.Shot("focused");
                // Primary Display: its icon (352,168).
                keys.MouseTo(Os2CountsX(352), Os2CountsY(168));
                keys.Click();
                keys.Settle(10, 200, 4);
                keys.Shot("primary-display");
                if (docsPictures)
                {
                    GuestDesktopDriver.DocsPicture(_machine, DocsFolder, "01-display-driver-install");
                }
                // Display Driver Install: OS/2 found the chip and has "Cirrus Logic 5426, 5428,
                // 5430, 5434" highlighted. OK.
                keys.Key(HostKey.Return);
                keys.Settle(10, 200, 4);
                keys.Shot("after-driver-ok");
                // Back in System Configuration, Primary Display now names the Cirrus driver; the
                // keyboard is still on its icon, so its OK button (104,446) is clicked.
                keys.MouseTo(Os2CountsX(104), Os2CountsY(446));
                keys.Click();
                keys.Settle(20, 300, 4);
                keys.Shot("setup-and-installation");
                keys.MouseTo(Os2CountsX(323), Os2CountsY(426));
                keys.Click();
                keys.Settle(20, 300, 4);
                keys.Shot("after-install");
                keys.Key(HostKey.Return);
                keys.Settle(20, 300, 4);
                keys.Shot("after-install-enter");
                // Monitor Configuration/Selection Utility: "Install Using Defaults for Monitor
                // Type" is chosen; its OK button (198,358), as the keyboard is not on it.
                keys.Shot("monitor-configuration");
                _machine.Run(400_000_000);
                keys.Shot("monitor-configuration-later");
                keys.MouseTo(Os2CountsX(198), Os2CountsY(358));
                keys.Click();
                keys.Settle(4, 40);
                keys.Key(HostKey.Space);
                keys.Settle(4, 40);
                keys.Shot("monitor-ok-pressed");
                // The files are copied; "OS/2 Setup and Installation is complete" stood on the
                // screen by 500 million instructions (measured 2026-11-19).
                for (int chunk = 1; chunk <= 12; chunk++)
                {
                    _machine.Run(50_000_000);
                }
                keys.Shot("install-complete");
                // Its OK button (222,305): the keyboard is not on this window either.
                keys.MouseTo(Os2CountsX(222), Os2CountsY(305));
                // The box's title bar (300,149): while it keeps its colour the box is still up.
                // On 2026-11-19 (evening) the first click left it standing, the shutdown then
                // never ran and OS2.INI kept the VGA driver; a second click is what a user does.
                uint titleBar = keys.Pixel(300, 149);
                keys.Click();
                keys.Settle(10, 300, 4);
                if (keys.Pixel(300, 149) == titleBar)
                {
                    TestContext.Progress.WriteLine("the completion box is still up after one click: clicking again");
                    keys.Click();
                    keys.Settle(10, 300, 4);
                }
                keys.Shot("complete-ok");
                // Shut down on the LaunchPad (190,439).
                keys.MouseTo(Os2CountsX(190), Os2CountsY(439));
                keys.Click();
                keys.Settle(10, 300, 4);
                // "Are you sure ... shutdown your system?": Enter is OK.
                keys.Shot("shutdown-1");
                keys.Key(HostKey.Return);
                keys.Settle(10, 300, 4);
                // Selective Install, still open: "The installation process is not complete ...
                // otherwise select ok": Enter is OK.
                keys.Shot("shutdown-2");
                keys.Key(HostKey.Return);
                keys.Settle(10, 300, 4);
                keys.Shot("shutdown-3");
                for (int chunk = 1; chunk <= 8; chunk++)
                {
                    _machine.Run(50_000_000);
                }
                keys.Shot("shut-down");
                // The restart: the desktop comes up through the Cirrus driver.
                _machine.Reset();
                keys.Settle(400, 1600, 20);
                keys.Key(HostKey.F3);
                keys.Settle(10, 200, 4);
                chip.GetDisplayBuffer();
                TestContext.Progress.WriteLine("after the restart the chip shows " + chip.Capabilities.VideoMode);
                keys.Shot("restarted");
                // Measured 2026-11-19: OS/2 starts its desktop through the Cirrus driver in the
                // card's packed 640 x 480 256-colour mode (before the install it ran on the card
                // as a plain VGA, 640 x 480 in 16 colours, planar).
                Assert.That(chip.IsGraphicsMode, Is.True, "the card is in a graphics mode");
                Assert.That(chip.Capabilities.Width, Is.EqualTo(640), "the picture's width");
                Assert.That(chip.Capabilities.Height, Is.EqualTo(480), "the picture's height");
                Assert.That(chip.Capabilities.ColorDepth, Is.EqualTo(8), "256 colours: the Cirrus driver, not the VGA one");
                RetroCore.Machines.Sun4m.Tests.FrameProof.AssertShowsSomething(chip, "os2-warp3-cirrus-640x480x256", 0.10);
                if (docsPictures)
                {
                    GuestDesktopDriver.DocsPicture(_machine, DocsFolder, "02-desktop-640x480x256");
                }
                steps(keys, chip);
            }
            finally
            {
                if (_trace != null)
                {
                    _machine.Bus.IOAccessed -= _trace.OnAccess;
                    File.WriteAllText(Path.Combine(folder, "cirrus-ports.txt"), _trace.Text());
                    OsTestReport.Current?.Log(Path.Combine(folder, "cirrus-ports.txt"), "cirrus-ports.txt, written by the test");
                    _trace = null;
                }
                _machine.UnmountHardDisk(0);
                // The disk copy stays in the temp folder for a look after a failed run; the
                // frames are in the PC/AT Screenshots folder.
                try { File.Move(copy, Path.Combine(Path.GetTempPath(), "retrocore-os2-cirrus-disk.img"), true); } catch (IOException) { }
            }
        }

        // The 1 MB card after the restart on the Cirrus driver: 800 x 600 and 1024 x 768 in 256
        // colours, 640 x 480 and 800 x 600 in 65536 colours, each picked on the Screen page and
        // brought in by a restart.
        private void OneMegabyteSteps(GuestDesktopDriver keys, CirrusGd5428 chip)
        {

            // Bigger desktops: System Setup (472,140 in the open OS/2 System folder).
            keys.MouseHome();
            keys.MouseTo(Os2CountsX(472), Os2CountsY(140));
            keys.Click();
            keys.Settle(4, 40);
            keys.Key(HostKey.Return);
            keys.Settle(20, 300, 4);
            keys.Shot("system-setup");
            // System (535,135): its settings notebook opens on the Screen page.
            keys.MouseTo(Os2CountsX(535), Os2CountsY(135));
            keys.Click();
            keys.Settle(4, 40);
            keys.Key(HostKey.Return);
            keys.Settle(20, 300, 4);
            keys.Shot("system-notebook");
            GuestDesktopDriver.DocsPicture(_machine, DocsFolder, "03-screen-resolutions");
            // 800 x 600 x 256 in the list (160,140); the notebook closed with Alt+F4.
            keys.MouseTo(Os2CountsX(160), Os2CountsY(140));
            keys.Click();
            keys.Settle(4, 40);
            keys.Shot("picked-800x600");
            keys.AltKey(HostKey.F4);
            keys.Settle(10, 200, 4);
            keys.Shot("notebook-closed");
            // Shut down on the LaunchPad (190,439) and OK; the new size comes with the restart.
            keys.MouseTo(Os2CountsX(190), Os2CountsY(439));
            keys.Click();
            keys.Settle(10, 300, 4);
            keys.Shot("shutdown-800-1");
            keys.Key(HostKey.Return);
            for (int chunk = 1; chunk <= 8; chunk++)
            {
                _machine.Run(50_000_000);
            }
            keys.Shot("shut-down-800");
            _machine.Reset();
            keys.Settle(400, 1600, 20);
            chip.GetDisplayBuffer();
            TestContext.Progress.WriteLine("after the second restart the chip shows " + chip.Capabilities.VideoMode);
            keys.Shot("restarted-800");
            Assert.That(chip.Capabilities.Width, Is.EqualTo(800), "the picture's width after picking 800 x 600");
            Assert.That(chip.Capabilities.Height, Is.EqualTo(600), "the picture's height");
            Assert.That(chip.Capabilities.ColorDepth, Is.EqualTo(8), "256 colours");
            RetroCore.Machines.Sun4m.Tests.FrameProof.AssertShowsSomething(chip, "os2-warp3-cirrus-800x600x256", 0.04);
            GuestDesktopDriver.DocsPicture(_machine, DocsFolder, "04-desktop-800x600x256");

            // 1024 x 768: System Setup is open again after the restart; System is at
            // (663,172) now. The notebook's list has the keyboard: one line down from
            // 800 x 600 is 1024 x 768 x 256.
            keys.MouseHome();
            keys.MouseTo(Os2CountsX(663), Os2CountsY(172));
            keys.Click();
            keys.Settle(4, 40);
            keys.Key(HostKey.Return);
            keys.Settle(20, 300, 4);
            keys.Shot("system-notebook-800");
            keys.Key(HostKey.Down);
            keys.Settle(4, 40);
            keys.Shot("picked-1024x768");
            keys.AltKey(HostKey.F4);
            keys.Settle(10, 200, 4);
            keys.Shot("notebook-closed-1024");
            // Shut down on the LaunchPad, now at (226,555), and OK.
            keys.MouseTo(Os2CountsX(226), Os2CountsY(555));
            keys.Click();
            keys.Settle(10, 300, 4);
            keys.Shot("shutdown-1024-1");
            keys.Key(HostKey.Return);
            for (int chunk = 1; chunk <= 8; chunk++)
            {
                _machine.Run(50_000_000);
            }
            keys.Shot("shut-down-1024");
            _machine.Reset();
            keys.Settle(400, 1600, 20);
            chip.GetDisplayBuffer();
            TestContext.Progress.WriteLine("after the third restart the chip shows " + chip.Capabilities.VideoMode);
            keys.Shot("restarted-1024");
            Assert.That(chip.Capabilities.Width, Is.EqualTo(1024), "the picture's width after picking 1024 x 768");
            Assert.That(chip.Capabilities.Height, Is.EqualTo(768), "the picture's height");
            Assert.That(chip.Capabilities.ColorDepth, Is.EqualTo(8), "256 colours");
            RetroCore.Machines.Sun4m.Tests.FrameProof.AssertShowsSomething(chip, "os2-warp3-cirrus-1024x768x256", 0.04);
            GuestDesktopDriver.DocsPicture(_machine, DocsFolder, "05-desktop-1024x768x256");

            // 640 x 480 in 65536 colours: System is at (846,225) in the System Setup window
            // at 1024 x 768 (picture 05). The list has the keyboard on 1024 x 768 x 256; one
            // line down is 640 x 480 x 65536 (picture 03).
            keys.MouseHome();
            keys.MouseTo(Os2CountsX(846), Os2CountsY(225));
            keys.Click();
            keys.Settle(4, 40);
            keys.Key(HostKey.Return);
            keys.Settle(20, 300, 4);
            keys.Shot("system-notebook-1024");
            keys.Key(HostKey.Down);
            keys.Settle(4, 40);
            keys.Shot("picked-640x480x65536");
            GuestDesktopDriver.DocsPicture(_machine, DocsFolder, "06-picked-640x480x65536");
            keys.AltKey(HostKey.F4);
            keys.Settle(10, 200, 4);
            keys.Shot("notebook-closed-64k");
            // From here every sequencer / graphics controller access is logged with the
            // instruction that made it, and the code around each BitBLT source address write
            // (GR2C-GR2E): cirrus-ports.txt in the run's folder.
            _trace = new CirrusPortTrace(_machine);
            _machine.Bus.IOAccessed += _trace.OnAccess;
            // Shut down on the LaunchPad, at (281,715) at 1024 x 768, and OK.
            keys.MouseTo(Os2CountsX(281), Os2CountsY(715));
            keys.Click();
            keys.Settle(10, 300, 4);
            keys.Shot("shutdown-64k-1");
            keys.Key(HostKey.Return);
            for (int chunk = 1; chunk <= 8; chunk++)
            {
                _machine.Run(50_000_000);
            }
            keys.Shot("shut-down-64k");
            _machine.Reset();
            keys.Settle(400, 1600, 20);
            chip.GetDisplayBuffer();
            TestContext.Progress.WriteLine("after the fourth restart the chip shows " + chip.Capabilities.VideoMode);
            keys.Shot("restarted-64k");
            Assert.That(chip.Capabilities.Width, Is.EqualTo(640), "the picture's width after picking 640 x 480 x 65536");
            Assert.That(chip.Capabilities.Height, Is.EqualTo(480), "the picture's height");
            Assert.That(chip.Capabilities.ColorDepth, Is.EqualTo(16), "16 bits a pixel");
            Assert.That(chip.Capabilities.VideoMode, Does.Contain("64K colours (5-6-5)"), "the hidden DAC is in 5-6-5, 65536 colours");
            RetroCore.Machines.Sun4m.Tests.FrameProof.AssertShowsSomething(chip, "os2-warp3-cirrus-640x480x65536", 0.10);
            GuestDesktopDriver.DocsPicture(_machine, DocsFolder, "07-desktop-640x480x65536");

            // 800 x 600 in 65536 colours on the 1 MB card (960 000 bytes): System is at
            // (535,135) in the System Setup window at 640 x 480 (picture 07); the list has
            // the keyboard on 640 x 480 x 65536, and the line below it is the next mode.
            keys.MouseHome();
            keys.MouseTo(Os2CountsX(535), Os2CountsY(135));
            keys.Click();
            keys.Settle(4, 40);
            keys.Key(HostKey.Return);
            keys.Settle(20, 300, 4);
            keys.Shot("system-notebook-64k");
            keys.Key(HostKey.Down);
            keys.Settle(4, 40);
            keys.Shot("picked-800x600x65536");
            GuestDesktopDriver.DocsPicture(_machine, DocsFolder, "08-picked-800x600x65536");
            keys.AltKey(HostKey.F4);
            keys.Settle(10, 200, 4);
            keys.Shot("notebook-closed-800-64k");
            keys.MouseTo(Os2CountsX(190), Os2CountsY(439));
            keys.Click();
            keys.Settle(10, 300, 4);
            keys.Shot("shutdown-800-64k-1");
            keys.Key(HostKey.Return);
            for (int chunk = 1; chunk <= 8; chunk++)
            {
                _machine.Run(50_000_000);
            }
            keys.Shot("shut-down-800-64k");
            _machine.Reset();
            keys.Settle(400, 1600, 20);
            chip.GetDisplayBuffer();
            TestContext.Progress.WriteLine("after the fifth restart the chip shows " + chip.Capabilities.VideoMode);
            keys.Shot("restarted-800-64k");
            Assert.That(chip.Capabilities.Width, Is.EqualTo(800), "the picture's width after picking 800 x 600 x 65536");
            Assert.That(chip.Capabilities.Height, Is.EqualTo(600), "the picture's height");
            Assert.That(chip.Capabilities.ColorDepth, Is.EqualTo(16), "16 bits a pixel");
            Assert.That(chip.Capabilities.VideoMode, Does.Contain("64K colours (5-6-5)"), "the hidden DAC is in 5-6-5, 65536 colours");
            RetroCore.Machines.Sun4m.Tests.FrameProof.AssertShowsSomething(chip, "os2-warp3-cirrus-800x600x65536", 0.04);
            GuestDesktopDriver.DocsPicture(_machine, DocsFolder, "09-desktop-800x600x65536");
        }

        // The 2 MB card after the restart on the Cirrus driver: the Screen page's list as the
        // driver offers it with 2 MB, then 1024 x 768 in 65536 colours (1 572 864 bytes, only in
        // 2 MB) picked there and brought in by a restart.
        private void TwoMegabyteSteps(GuestDesktopDriver keys, CirrusGd5428 chip)
        {
            TwoMegabyteSteps(keys, chip, Line1024x768x65536, "1");
        }

        // The same, with the line of 1024 x 768 x 65536 in the driver's list and the first
        // digit of the docs pictures' numbers ("1" gives 10-13, "2" gives 22-25).
        private void TwoMegabyteSteps(GuestDesktopDriver keys, CirrusGd5428 chip, int line1024x768x65536, string pictures)
        {
            // System Setup (472,140 in the open OS/2 System folder), then System (535,135).
            keys.MouseHome();
            keys.MouseTo(Os2CountsX(472), Os2CountsY(140));
            keys.Click();
            keys.Settle(4, 40);
            keys.Key(HostKey.Return);
            keys.Settle(20, 300, 4);
            keys.Shot("system-setup-2mb");
            keys.MouseTo(Os2CountsX(535), Os2CountsY(135));
            keys.Click();
            keys.Settle(4, 40);
            keys.Key(HostKey.Return);
            keys.Settle(20, 300, 4);
            keys.Shot("system-notebook-2mb");
            // The list's first line (160,124), the mode it runs in now: the keyboard is then on
            // the list. Its top and its end are pictures of what the driver offers with 2 MB.
            keys.MouseTo(Os2CountsX(160), Os2CountsY(124));
            keys.Click();
            keys.Settle(4, 40);
            keys.Shot("list-top-2mb");
            GuestDesktopDriver.DocsPicture(_machine, DocsFolder, (pictures == "1" ? "10" : "22") + "-2mb-screen-resolutions");
            keys.Key(HostKey.End);
            keys.Settle(4, 40);
            keys.Shot("list-end-2mb");
            GuestDesktopDriver.DocsPicture(_machine, DocsFolder, (pictures == "1" ? "11" : "23") + "-2mb-screen-resolutions-end");
            keys.Key(HostKey.Home);
            keys.Repeat(HostKey.Down, line1024x768x65536);
            keys.Settle(4, 40);
            keys.Shot("picked-1024x768x65536");
            GuestDesktopDriver.DocsPicture(_machine, DocsFolder, (pictures == "1" ? "12" : "24") + "-2mb-picked-1024x768x65536");
            keys.AltKey(HostKey.F4);
            keys.Settle(10, 200, 4);
            keys.Shot("notebook-closed-2mb");
            // Shut down on the LaunchPad (190,439) and OK; the new mode comes with the restart.
            keys.MouseTo(Os2CountsX(190), Os2CountsY(439));
            keys.Click();
            keys.Settle(10, 300, 4);
            keys.Shot("shutdown-2mb-1");
            keys.Key(HostKey.Return);
            for (int chunk = 1; chunk <= 8; chunk++)
            {
                _machine.Run(50_000_000);
            }
            keys.Shot("shut-down-2mb");
            _machine.Reset();
            keys.Settle(400, 1600, 20);
            chip.GetDisplayBuffer();
            TestContext.Progress.WriteLine("after the restart in 1024 x 768 x 65536 the chip shows " + chip.Capabilities.VideoMode);
            keys.Shot("restarted-1024-64k");
            Assert.That(chip.Capabilities.Width, Is.EqualTo(1024), "the picture's width after picking 1024 x 768 x 65536");
            Assert.That(chip.Capabilities.Height, Is.EqualTo(768), "the picture's height");
            Assert.That(chip.Capabilities.ColorDepth, Is.EqualTo(16), "16 bits a pixel");
            Assert.That(chip.Capabilities.VideoMode, Does.Contain("64K colours (5-6-5)"), "the hidden DAC is in 5-6-5, 65536 colours");
            RetroCore.Machines.Sun4m.Tests.FrameProof.AssertShowsSomething(chip, "os2-warp3-cirrus-1024x768x65536", 0.04);
            GuestDesktopDriver.DocsPicture(_machine, DocsFolder, (pictures == "1" ? "13" : "25") + "-2mb-desktop-1024x768x65536");
        }

        // Shut down on the LaunchPad of a 640 x 480 desktop (190,439), OK, then a new start.
        private void ShutDownAndRestart(GuestDesktopDriver keys, string name)
        {
            keys.MouseHome();
            keys.MouseTo(Os2CountsX(190), Os2CountsY(439));
            keys.Click();
            keys.Settle(10, 300, 4);
            keys.Shot(name + "-shutdown-1");
            keys.Key(HostKey.Return);
            keys.Settle(10, 300, 4);
            keys.Shot(name + "-shutdown-2");
            for (int chunk = 1; chunk <= 8; chunk++)
            {
                _machine.Run(50_000_000);
            }
            keys.Shot(name + "-shut-down");
            _machine.Reset();
            keys.Settle(400, 1600, 20);
        }

        // Every file of the zip's top folder, to go into the given folder of the disk copy.
        private static System.Collections.Generic.List<DiskImageFileToAdd> DriverFiles(string zipPath, string folder)
        {
            System.Collections.Generic.List<DiskImageFileToAdd> files = new System.Collections.Generic.List<DiskImageFileToAdd>();
            using (System.IO.Compression.ZipArchive archive = System.IO.Compression.ZipFile.OpenRead(zipPath))
            {
                System.Collections.ObjectModel.ReadOnlyCollection<System.IO.Compression.ZipArchiveEntry> entries = archive.Entries;
                for (int i = 0; i < entries.Count; i++)
                {
                    System.IO.Compression.ZipArchiveEntry entry = entries[i];
                    if (entry.FullName.IndexOf('/') >= 0 || entry.FullName.IndexOf('\\') >= 0 || entry.Name.Length == 0)
                    {
                        continue;
                    }
                    byte[] content = new byte[entry.Length];
                    using (Stream s = entry.Open())
                    {
                        s.ReadExactly(content, 0, content.Length);
                    }
                    files.Add(new DiskImageFileToAdd(folder + entry.Name.ToUpperInvariant(), content));
                }
            }
            return files;
        }
        // The mouse counts that put OS/2's pointer on a pixel (see PcAtOs2SoundBlasterTests).
        private static int Os2CountsX(int x) => (int)Math.Round(x / 0.89);

        // The same, down.
        private static int Os2CountsY(int y) => (int)Math.Round(y / 0.50);

        // ── Nested types ──

        // Logs the sequencer and graphics controller port accesses with CS:EIP and the
        // registers, keeping the last lines, and the code bytes around each instruction that
        // writes a BitBLT source address register (GR2C-GR2E).
        private sealed class CirrusPortTrace
        {
            private const int KeepLines = 6000;
            private readonly PcAt486Cs4031Machine _machine;
            private readonly string[] _lines = new string[KeepLines];
            private readonly StringBuilder _code = new StringBuilder();
            private readonly System.Collections.Generic.HashSet<ulong> _dumped = new System.Collections.Generic.HashSet<ulong>();
            private int _count;
            private byte _gfxIndex;
            private byte _seqIndex;

            public CirrusPortTrace(PcAt486Cs4031Machine machine)
            {
                _machine = machine;
            }

            public void OnAccess(ushort port, byte value, bool isWrite, string deviceName)
            {
                if (port < 0x3C4 || port > 0x3CF)
                {
                    return;
                }
                if (isWrite && port == 0x3CE)
                {
                    _gfxIndex = value;
                }
                if (isWrite && port == 0x3C4)
                {
                    _seqIndex = value;
                }
                RetroCore.CPU.Intelx86.Intel8086Registers r = _machine.Cpu80x86.Registers;
                string what = port == 0x3CF ? " GR" + _gfxIndex.ToString("X2") : port == 0x3C5 ? " SR" + _seqIndex.ToString("X2") : string.Empty;
                _lines[_count % KeepLines] = (isWrite ? "W " : "R ") + port.ToString("X3") + "=" + value.ToString("X2") + what
                    + "  " + r.CS.ToString("X4") + ":" + r.EIP.ToString("X8")
                    + " eax=" + r.EAX.ToString("X8") + " ebx=" + r.EBX.ToString("X8") + " ecx=" + r.ECX.ToString("X8")
                    + " edx=" + r.EDX.ToString("X8") + " esi=" + r.ESI.ToString("X8") + " edi=" + r.EDI.ToString("X8")
                    + " ebp=" + r.EBP.ToString("X8") + " esp=" + r.ESP.ToString("X8") + " ds=" + r.State.DS.ToString("X4");
                _count++;
                bool sourceAddress = isWrite && (port == 0x3CF || port == 0x3CE) && _gfxIndex >= 0x2C && _gfxIndex <= 0x2E;
                ulong key = ((ulong)r.CS << 32) | r.EIP;
                if (sourceAddress && _dumped.Count < 40 && _dumped.Add(key))
                {
                    uint linear = r.State.CsBase + r.EIP;
                    _code.Append("code at ").Append(r.CS.ToString("X4")).Append(':').Append(r.EIP.ToString("X8"))
                        .Append(" (linear ").Append(linear.ToString("X8")).Append("), from -96:\n");
                    for (int i = -96; i < 32; i++)
                    {
                        _code.Append(Peek((uint)(linear + i))).Append(i % 16 == 15 ? "\n" : " ");
                    }
                    _code.Append('\n');
                }
            }

            public string Text()
            {
                StringBuilder all = new StringBuilder();
                all.Append(_code).Append("\nlast port accesses:\n");
                int first = _count > KeepLines ? _count - KeepLines : 0;
                for (int i = first; i < _count; i++)
                {
                    all.Append(_lines[i % KeepLines]).Append('\n');
                }
                return all.ToString();
            }

            // A byte by its linear address through the page tables (4 KB pages), or "??".
            private string Peek(uint linear)
            {
                RetroCore.CPU.Intelx86.CpuState8086 s = _machine.Cpu80x86.Registers.State;
                uint physical = linear;
                if ((s.CR0 & 0x80000000u) != 0)
                {
                    uint pde = Read32((s.CR3 & 0xFFFFF000u) + ((linear >> 22) * 4));
                    if ((pde & 1) == 0)
                    {
                        return "??";
                    }
                    uint pte = Read32((pde & 0xFFFFF000u) + (((linear >> 12) & 0x3FF) * 4));
                    if ((pte & 1) == 0)
                    {
                        return "??";
                    }
                    physical = (pte & 0xFFFFF000u) | (linear & 0xFFF);
                }
                return _machine.Bus.ReadMemory(physical).ToString("X2");
            }

            private uint Read32(uint a)
                => (uint)(_machine.Bus.ReadMemory(a) | (_machine.Bus.ReadMemory(a + 1) << 8) | (_machine.Bus.ReadMemory(a + 2) << 16) | (_machine.Bus.ReadMemory(a + 3) << 24));
        }
    }
}
