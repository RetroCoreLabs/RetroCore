//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// HackerCorp Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Paths;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;
using NUnit.Framework;

namespace RetroCore.Machines.MacIIci.Tests
{
    /// <summary>
    /// Does the Mac IIci reach a desktop when it is given its SCSI hard disk?
    /// </summary>
    /// <remarks>
    /// The IIci was reported as "not booting to Finder, no happy Mac, no sad Mac, no floppy". It
    /// was previously established that with hd1.img attached it reads about 2 500 SCSI blocks and
    /// ends up running System code from RAM — but NOT that it ever draws a desktop, which is the
    /// thing actually being asked about. This measures the screen over the whole boot instead of
    /// inferring from the program counter.
    ///
    /// <para>The report test stays as a diagnostic. The answer is now known and asserted by
    /// <c>RealRom_BootsFromScsiHardDisk_ToFinderDesktop</c>: the IIci reaches the Finder desktop
    /// from the SCSI disk.</para>
    /// </remarks>
    [TestFixture]
    public class MacIIciBootToFinderDiagTests
    {
        /// <summary>Machine home holding ROMs/ and Media/.</summary>
        private static readonly string MacHome = RetroCore.Abstractions.Paths.RetroCorePaths.GetMachineHome(typeof(MacIIciMachine));

        /// <summary>
        /// Boots with the SCSI disk the machine's config.json declares and reports the screen.
        /// </summary>
        [Test]
        [Category("Diagnostic")]
        [Explicit("Long IIci boot with a hard disk; run by name.")]
        public void Report_BootWithScsiDisk_WhatReachesTheScreen()
        {
            string hd = Path.Combine(MacHome, "Media", "HardDisks", "hd1.img");
            if (!File.Exists(hd))
            {
                TestContext.Out.WriteLine("No hd1.img at " + hd);
                Assert.Pass("No disk.");
                return;
            }

            MacIIciMachine machine = new MacIIciMachine();
            if (!machine.TryLoadRomFromDirectory(MacHome))
            {
                TestContext.Out.WriteLine("No IIci PROM under " + MacHome);
                Assert.Pass("No ROM.");
                return;
            }

            machine.Reset();

            bool mounted = machine.Storage.MountFile("scsi", 0, hd, false);
            TestContext.Out.WriteLine("scsi:0 mounted=" + mounted + "  " + hd);

            const long Chunk = 10_000_000L;
            const long Budget = 1_200_000_000L;
            bool sawMenuBar = false;
            long menuBarAt = 0;

            for (long step = 0; step < Budget; step += Chunk)
            {
                for (long i = 0; i < Chunk; i++) machine.Run(1);

                uint[]? fb = machine.Display.GetDisplayBuffer();
                if (fb == null) continue;

                int w = machine.Display.Capabilities.Width;
                int h = machine.Display.Capabilities.Height;
                if (w <= 0 || h <= 0 || fb.Length < w * h) continue;

                int distinct = CountDistinct(fb, w * h);
                double topWhite = TopRowWhiteRatio(fb, w, h);
                int nonBlack = CountNonBlack(fb, w * h);

                TestContext.Out.WriteLine("  @" + (step + Chunk) / 1_000_000 + "M"
                    + "  " + w + "x" + h
                    + "  nonBlack=" + nonBlack + "/" + (w * h)
                    + "  colours=" + distinct
                    + "  topRowWhite=" + topWhite.ToString("P1"));

                // A Mac desktop has a bright, nearly-solid menu bar across the top.
                if (topWhite > 0.85 && distinct > 1)
                {
                    sawMenuBar = true;
                    menuBarAt = step + Chunk;
                    break;
                }
            }

            TestContext.Out.WriteLine("menuBar=" + sawMenuBar
                + (sawMenuBar ? ("  at " + (menuBarAt / 1_000_000) + "M instructions") : "  (budget exhausted)"));

            Assert.Pass("Reported.");
        }

        /// <summary>
        /// Boots the Mac IIci from its SCSI hard disk alone and asserts the Finder desktop: the
        /// bright, nearly solid menu bar across the top of a frame that is not uniform, after the
        /// ROM and System have read blocks from the disk. Saves the frame as a BMP next to the test
        /// binary. Ignored (never faked green) when the ROM or the disk image is absent.
        /// </summary>
        [Test]
        [Timeout(1_800_000)]
        public void RealRom_BootsFromScsiHardDisk_ToFinderDesktop()
        {
            string home = RetroCorePaths.GetMachineHome("Macintosh");
            string hd = Path.Combine(home, "Media", "HardDisks", "hd1.img");
            if (!File.Exists(hd))
                Assert.Ignore("No Apple-partitioned hard-disk image at " + hd + " — cannot verify the SCSI boot.");

            MacIIciMachine machine = new MacIIciMachine();
            if (!machine.TryLoadRomFromDirectory(home))
                Assert.Ignore("No Mac IIci ROM under " + home + " — cannot verify the SCSI boot.");
            machine.Reset();
            Assert.That(machine.Storage.MountFile(MacIIciMachine.ScsiSlotId, 0, hd, readOnly: true), Is.True, "SCSI image must mount at ID 0");

            long blockReads = 0;
            SCSIFullDevice? target = machine.GetMountedScsiTargetForTest(0);
            Assert.That(target, Is.Not.Null, "a SCSI hard-disk device must sit on the bus at ID 0");
            BlockReadDelegate inner = target!.BlockReadCallback!;
            target.BlockReadCallback = (controllerId, deviceNum, position, count) =>
            {
                blockReads++;
                return inner(controllerId, deviceNum, position, count);
            };

            // The menu bar shows at about 110M instructions on the reference box; the budget
            // is generous and the loop stops as soon as the desktop is up.
            const long Chunk = 5_000_000L;
            const long Budget = 600_000_000L;
            bool desktop = false;
            long desktopAt = 0;
            int w = 0, h = 0;
            for (long step = 0; step < Budget && !desktop; step += Chunk)
            {
                for (long i = 0; i < Chunk; i++) machine.Run(1);
                uint[]? fb = machine.Display.GetDisplayBuffer();
                if (fb == null) continue;
                w = machine.Display.Capabilities.Width;
                h = machine.Display.Capabilities.Height;
                if (w <= 0 || h <= 0 || fb.Length < w * h) continue;
                if (TopRowWhiteRatio(fb, w, h) > 0.85 && CountDistinct(fb, w * h) > 1)
                {
                    desktop = true;
                    desktopAt = step + Chunk;
                }
            }

            // The detector fires on the first frame with the menu bar, before the Finder has drawn
            // its icons. Let the System settle so the saved frame shows the finished desktop.
            if (desktop)
            {
                for (long i = 0; i < 30_000_000L; i++) machine.Run(1);
            }
            string bmp = Path.Combine(TestContext.CurrentContext.TestDirectory, "_maciici_scsi_boot.bmp");
            SaveDisplayBmp(machine.Display.GetDisplayBuffer(), w, h, bmp);
            TestContext.Out.WriteLine($"desktop={desktop} at={desktopAt / 1_000_000}M; SCSI block reads={blockReads}; framebuffer saved: {bmp}");

            Assert.That(blockReads, Is.GreaterThan(0), "the ROM must have read blocks from the SCSI disk");
            Assert.That(desktop, Is.True,
                $"the IIci did not reach the Finder desktop within {Budget / 1_000_000}M instructions (SCSI block reads={blockReads}). See {bmp}.");
        }

        /// <summary>
        /// Boots the IIci from a floppy alone: the System 6.0.7 "System Tools" 800K disk (Internet
        /// Archive item mac-system-software-6.0.7.7z; 6.0.4 was the first System for the IIci and
        /// the disk's start-up application is the Finder) in the internal drive, no SCSI disk. The
        /// ROM's own .Sony driver runs the SWIM through its IWM register set, which serves the GCR
        /// bytes of the mounted image. The test waits for the white menu bar over the desktop
        /// pattern and then for the menu titles the Finder draws. The older SystemTools.img in the
        /// same folder is Finder 5.1 (1986) and gives a Sad Mac on a IIci, as it would on the real
        /// machine; the System 7.0 Install disk starts the Installer, not the Finder, and the
        /// Installer bombs with "bad F-Line instruction" (see
        /// <see cref="Diag_FloppyBoot_InstallDisk_FLineInstruction"/>).
        /// </summary>
        [Test]
        [Timeout(1_800_000)]
        public void RealRom_BootsFromFloppy_ToFinderDesktop()
        {
            string home = RetroCorePaths.GetMachineHome("Macintosh");
            string floppy = Path.Combine(home, "Media", "Disks", "System 6.0.7 System Tools.img");
            if (!File.Exists(floppy))
                Assert.Ignore("No 'System 6.0.7 System Tools.img' under " + Path.GetDirectoryName(floppy) + " — cannot verify the floppy boot.");

            MacIIciMachine machine = new MacIIciMachine();
            if (!machine.TryLoadRomFromDirectory(home))
                Assert.Ignore("No Mac IIci ROM under " + home + " — cannot verify the floppy boot.");
            machine.Reset();
            Assert.That(machine.Storage.MountFile(MacIIciMachine.FloppySlotId, 0, floppy, readOnly: true), Is.True, "the floppy must mount in the internal drive");

            const long Chunk = 5_000_000L;
            const long Budget = 900_000_000L;
            bool desktop = false;
            long desktopAt = 0;
            int w = 0, h = 0;
            for (long step = 0; step < Budget && !desktop; step += Chunk)
            {
                for (long i = 0; i < Chunk; i++) machine.Run(1);
                uint[]? fb = machine.Display.GetDisplayBuffer();
                if (fb == null) continue;
                w = machine.Display.Capabilities.Width;
                h = machine.Display.Capabilities.Height;
                if (w <= 0 || h <= 0 || fb.Length < w * h) continue;
                if (TopRowWhiteRatio(fb, w, h) > 0.85 && CountDistinct(fb, w * h) > 1)
                {
                    desktop = true;
                    desktopAt = step + Chunk;
                }
            }
            // A white menu bar over a patterned desktop is the System's first drawing; the menu
            // titles come when the Finder (or the disk's start-up application) has loaded from the
            // floppy and drawn its menu bar. Wait for those too, so the frame saved is one a user
            // would recognise.
            long menuTitlesAt = -1;
            if (desktop)
            {
                const long AfterDesktop = 400_000_000L;
                for (long step = 0; step < AfterDesktop && menuTitlesAt < 0; step += Chunk)
                {
                    for (long i = 0; i < Chunk; i++) machine.Run(1);
                    uint[]? fb = machine.Display.GetDisplayBuffer();
                    if (fb != null && MenuBarDarkPixels(fb, w, h) > 150) menuTitlesAt = desktopAt + step + Chunk;
                }
                for (long i = 0; i < 20_000_000L; i++) machine.Run(1);
            }
            string bmp = Path.Combine(TestContext.CurrentContext.TestDirectory, "_maciici_floppy_boot.bmp");
            SaveDisplayBmp(machine.Display.GetDisplayBuffer(), w, h, bmp);
            long served = machine.Iwm.DiagServedCount;
            TestContext.Out.WriteLine($"desktop={desktop} at={desktopAt / 1_000_000}M; menu titles at={menuTitlesAt / 1_000_000}M; GCR bytes served to the ROM={served:N0} (IWM reads {machine.Iwm.DiagIwmDataReads:N0}, ISM reads {machine.Iwm.DiagIsmDataReads:N0}); in ISM mode={machine.Iwm.DiagInIsmMode}; head track={machine.Iwm.DiagTrack}; drive register writes={machine.Iwm.DiagStrobeCount:N0}; framebuffer saved: {bmp}");

            Assert.That(desktop, Is.True,
                $"the IIci did not put up the menu bar from the floppy within {Budget / 1_000_000}M instructions (GCR bytes served={served}). See {bmp}.");
            Assert.That(menuTitlesAt, Is.GreaterThan(0), $"the menu bar stayed empty: no menu titles were drawn after the desktop came up. See {bmp}.");
            Assert.That(served, Is.GreaterThan(300_000), "the System is loaded through the IWM data register, several hundred thousand GCR bytes");
            Assert.That(machine.Iwm.DiagStrobeCount, Is.GreaterThan(100), "the ROM steps the head and runs the motor through the drive registers");
        }

        /// <summary>
        /// The IIci boots in colour when its parameter RAM says so. The ROM keeps the built-in
        /// video's start-up depth in the slot record of pseudo-slot $B, bytes $56-$5D of the
        /// 256-byte parameter RAM: board id $001F, then the depth mode id ($80 = 1 bit, $81 = 2,
        /// $82 = 4, $83 = 8 bits per pixel), then the video resource the ROM picked for the
        /// monitor and a flags byte (ROM 368CADFE: ReadSlotPRAM at ROM+$63D2, GetDefVidMode at
        /// ROM+$DE0; Designing Cards and Drivers for the Macintosh Family, 2nd ed., pp. 164, 191).
        /// The Monitors control panel writes that byte; this test writes it the way the panel would,
        /// after one boot has let the ROM lay out the record, then boots System 6.0.7 from the
        /// floppy and checks the chip renders 8 bits per pixel and the Finder's screen holds more
        /// than black and white. The screen is saved next to the test binary.
        /// </summary>
        [Test]
        [Timeout(1_800_000)]
        public void RealRom_BootsFromFloppy_In256Colours_WhenTheParameterRamSaysSo()
        {
            string home = RetroCorePaths.GetMachineHome("Macintosh");
            string floppy = Path.Combine(home, "Media", "Disks", "System 6.0.7 System Tools.img");
            if (!File.Exists(floppy))
                Assert.Ignore("No 'System 6.0.7 System Tools.img' under " + Path.GetDirectoryName(floppy) + " — cannot verify the colour boot.");

            string nvram = Path.Combine(Path.GetTempPath(), "RetroCore-maciici-colour-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(nvram);
            try
            {
                MacIIciMachine machine = new MacIIciMachine();
                // The user's own parameter RAM stays untouched: this machine keeps its own copy.
                machine.NvramDirectoryOverride = nvram;
                if (!machine.TryLoadRomFromDirectory(home))
                    Assert.Ignore("No Mac IIci ROM under " + home + " — cannot verify the colour boot.");

                // First boot, no disk: the ROM validates the parameter RAM, rewrites what it must,
                // and fills the slot record of its built-in video with the resource and flags it
                // chose for this monitor. The depth byte stays at 1 bit.
                machine.Reset();
                for (long i = 0; i < 60_000_000L; i++) machine.Run(1);
                const int SlotRecord = 0x56;
                Assert.That(machine.Rtc.ReadPRAM(SlotRecord), Is.EqualTo(0x00), "slot $B record, board id high byte");
                Assert.That(machine.Rtc.ReadPRAM(SlotRecord + 1), Is.EqualTo(0x1F), "slot $B record, board id low byte: Macintosh II Built-In Video");
                Assert.That(machine.Rtc.ReadPRAM(SlotRecord + 2), Is.EqualTo(0x80), "the ROM starts at 1 bit per pixel");
                byte videoResource = machine.Rtc.ReadPRAM(SlotRecord + 3);
                byte flags = machine.Rtc.ReadPRAM(SlotRecord + 4);
                TestContext.Out.WriteLine($"after the first boot: slot $B record = 00 1F 80 {videoResource:X2} {flags:X2}");

                // What the Monitors control panel does for "256 colours": mode id $83.
                machine.Rtc.WritePRAM(SlotRecord + 2, 0x83);

                // Second boot, from the System floppy, to the Finder.
                machine.Reset();
                Assert.That(machine.Storage.MountFile(MacIIciMachine.FloppySlotId, 0, floppy, readOnly: true), Is.True, "the floppy must mount in the internal drive");
                const long Chunk = 5_000_000L;
                const long Budget = 900_000_000L;
                bool desktop = false;
                int w = 0, h = 0;
                for (long step = 0; step < Budget && !desktop; step += Chunk)
                {
                    for (long i = 0; i < Chunk; i++) machine.Run(1);
                    uint[]? fb = machine.Display.GetDisplayBuffer();
                    if (fb == null) continue;
                    w = machine.Display.Capabilities.Width;
                    h = machine.Display.Capabilities.Height;
                    if (w <= 0 || h <= 0 || fb.Length < w * h) continue;
                    if (TopRowWhiteRatio(fb, w, h) > 0.85 && CountDistinct(fb, w * h) > 1) desktop = true;
                }
                long menuTitlesAt = -1;
                if (desktop)
                {
                    const long AfterDesktop = 400_000_000L;
                    for (long step = 0; step < AfterDesktop && menuTitlesAt < 0; step += Chunk)
                    {
                        for (long i = 0; i < Chunk; i++) machine.Run(1);
                        uint[]? fb = machine.Display.GetDisplayBuffer();
                        if (fb != null && MenuBarDarkPixels(fb, w, h) > 150) menuTitlesAt = step + Chunk;
                    }
                    for (long i = 0; i < 20_000_000L; i++) machine.Run(1);
                }
                uint[]? screen = machine.Display.GetDisplayBuffer();
                string bmp = Path.Combine(TestContext.CurrentContext.TestDirectory, "_maciici_floppy_boot_256_colours.bmp");
                SaveDisplayBmp(screen, w, h, bmp);
                RetroCore.Chips.Apple.Video.RBV rbv = (RetroCore.Chips.Apple.Video.RBV)machine.Display;
                int distinct = screen == null ? 0 : CountDistinct(screen, w * h);
                TestContext.Out.WriteLine($"desktop={desktop}; menu titles at={menuTitlesAt / 1_000_000}M; depth={rbv.Depth}; mode={machine.Display.Capabilities.VideoMode}; distinct colours={distinct}; screen {bmp}");

                Assert.That(desktop, Is.True, "the IIci did not put up the menu bar from the floppy. See " + bmp);
                Assert.That(menuTitlesAt, Is.GreaterThan(0), "the menu bar stayed empty. See " + bmp);
                Assert.That(rbv.Depth, Is.EqualTo(RetroCore.Chips.Apple.Video.RBV.ColorDepth.EightBit), "the ROM read the mode id from the parameter RAM and set 8 bits per pixel");
                Assert.That(machine.Rtc.ReadPRAM(SlotRecord + 2), Is.EqualTo(0x83), "the ROM kept the depth the panel chose");
                Assert.That(distinct, Is.GreaterThan(4), "a System 6 Finder in 256 colours shows more than black, white and greys: the six-colour Apple in the menu bar at least. See " + bmp);
            }
            finally
            {
                try { Directory.Delete(nvram, recursive: true); } catch (IOException) { }
            }
        }

        /// <summary>
        /// Boots the IIci with the named floppy (or none) and saves the screen after a fixed run,
        /// to tell a Sad Mac that comes from the disk apart from one that comes from the machine.
        /// Reports, asserts nothing.
        /// </summary>
        [TestCase("")]
        [TestCase("SystemTools.img")]
        [TestCase("SystemToolsPlus.img")]
        [TestCase("System 6.0.7 System Tools.img")]
        [Explicit("Saves the screen after 400M instructions with the named floppy or none; asserts nothing.")]
        [Timeout(1_800_000)]
        public void Diag_Boot_WithFloppyOrNone_SavesTheScreen(string disk)
        {
            string home = RetroCorePaths.GetMachineHome("Macintosh");
            MacIIciMachine machine = new MacIIciMachine();
            if (!machine.TryLoadRomFromDirectory(home)) Assert.Ignore("no IIci ROM");
            machine.Reset();
            if (disk.Length > 0)
            {
                string floppy = Path.Combine(home, "Media", "Disks", disk);
                if (!File.Exists(floppy)) Assert.Ignore("no " + disk);
                Assert.That(machine.Storage.MountFile(MacIIciMachine.FloppySlotId, 0, floppy, readOnly: true), Is.True);
            }
            for (long i = 0; i < 400_000_000L; i++) machine.Run(1);
            int w = machine.Display.Capabilities.Width;
            int h = machine.Display.Capabilities.Height;
            string bmp = Path.Combine(TestContext.CurrentContext.TestDirectory, "_maciici_boot_" + (disk.Length > 0 ? Path.GetFileNameWithoutExtension(disk) : "nodisk") + ".bmp");
            SaveDisplayBmp(machine.Display.GetDisplayBuffer(), w, h, bmp);
            TestContext.Out.WriteLine($"disk={(disk.Length > 0 ? disk : "(none)")} PC=0x{machine.Cpu68030.State.PC:X8} GCR bytes served={machine.Iwm.DiagServedCount:N0} drive register writes={machine.Iwm.DiagStrobeCount:N0} head track={machine.Iwm.DiagTrack} screen: {bmp}");
        }

        /// <summary>
        /// Boots the System 7.0 Install 1 floppy on the IIci through the real chip: System 7 loads
        /// and the disk's start-up application, Apple's Installer, puts up its welcome dialog. Runs
        /// SANE on the FPU (the Plus does it in software), which is what bombed with "bad F-Line
        /// instruction" until the 68881 FMOVEM direction was fixed on 2026-11-02.
        /// </summary>
        [Test]
        [Timeout(1_800_000)]
        public void RealRom_BootsFromFloppy_InstallDisk_ReachesTheInstallerWelcome()
        {
            string home = RetroCorePaths.GetMachineHome("Macintosh");
            string floppy = Path.Combine(home, "Media", "Disks", "System 7.0 Install 1.img");
            if (!File.Exists(floppy)) Assert.Ignore("No System 7.0 Install 1.img under " + Path.GetDirectoryName(floppy) + ".");
            MacIIciMachine machine = new MacIIciMachine();
            if (!machine.TryLoadRomFromDirectory(home)) Assert.Ignore("No Mac IIci ROM under " + home + ".");
            machine.Reset();
            Assert.That(machine.Storage.MountFile(MacIIciMachine.FloppySlotId, 0, floppy, readOnly: true), Is.True);

            int fLines = 0;
            machine.Cpu68030.ExceptionEntered += (uint pcAtEntry, uint handlerPc, byte vectorNumber, uint faultAddress) =>
            {
                if (vectorNumber == 11) fLines++;
            };
            // The welcome dialog is a white box with text over the desktop; count its dark pixels in
            // the window area and wait until a dialog's worth is there (the bare desktop has none).
            const long Chunk = 10_000_000L;
            const long Budget = 900_000_000L;
            long welcomeAt = -1;
            int w = 0, h = 0;
            for (long step = 0; step < Budget && welcomeAt < 0; step += Chunk)
            {
                for (long i = 0; i < Chunk; i++) machine.Run(1);
                uint[]? fb = machine.Display.GetDisplayBuffer();
                if (fb == null) continue;
                w = machine.Display.Capabilities.Width;
                h = machine.Display.Capabilities.Height;
                // The desktop must be up (white menu bar over a pattern) AND the dialog area must be
                // a mostly white box with text on it: a black ROM start-up screen has the text
                // count but no white, the bare grey desktop has the white but no text.
                if (TopRowWhiteRatio(fb, w, h) > 0.85 && CountDistinct(fb, w * h) > 1
                    && DialogWhitePixels(fb, w, h) > 70_000 && DialogTextPixels(fb, w, h) > 500) welcomeAt = step + Chunk;
                // Measured on the welcome screen 2026-11-02: white 102,212, dark text triples 996; the
                // bare desktop gives 0 triples and the ROM's grey start-up stripes give no white.
            }
            for (long i = 0; i < 20_000_000L; i++) machine.Run(1);
            string bmp = Path.Combine(TestContext.CurrentContext.TestDirectory, "_maciici_installer_welcome.bmp");
            SaveDisplayBmp(machine.Display.GetDisplayBuffer(), w, h, bmp);
            TestContext.Out.WriteLine($"installer welcome at={welcomeAt / 1_000_000}M; F-line exceptions={fLines}; GCR bytes served={machine.Iwm.DiagServedCount:N0}; screen: {bmp}");

            Assert.That(fLines, Is.EqualTo(0), "no F-line exception: SANE runs on the FPU without a bad instruction");
            Assert.That(welcomeAt, Is.GreaterThan(0), $"the Installer's welcome dialog did not appear within {Budget / 1_000_000}M instructions. See {bmp}.");
            Assert.That(machine.Iwm.DiagServedCount, Is.GreaterThan(300_000), "System 7 and the Installer came off the floppy through the IWM data register");

            // The mouse over the ADB: the System's RawMouse follows the hand to the right and down.
            const uint RawMouse = 0x082C;
            uint rested = MacIIciMouseBringupTests.ReadLongCpuVisibleLocal(machine, RawMouse);
            for (int move = 0; move < 100; move++)
            {
                machine.MovePointer(3, 2, button1: false, button2: false);
                machine.Run(50_000);
            }
            uint moved = MacIIciMouseBringupTests.ReadLongCpuVisibleLocal(machine, RawMouse);
            TestContext.Out.WriteLine($"RawMouse 0x{rested:X8} -> 0x{moved:X8}; mouse packets {machine.AdbBus.DbgMouseTalks}");
            Assert.That(moved >> 16, Is.GreaterThan(rested >> 16), "the pointer moved down");
            Assert.That(moved & 0xFFFF, Is.GreaterThan(rested & 0xFFFF), "the pointer moved right");
        }

        // Dark pixels inside the dialog area (rows 30 to 300, columns 20 to 430): the welcome text and
        // its icons. The grey desktop pattern is excluded by sampling only pixels whose row AND column
        // neighbours are also dark, which a 50 percent checkerboard never has.
        private static int DialogTextPixels(uint[] fb, int w, int h)
        {
            if (h < 310 || w < 440 || fb.Length < w * h) return 0;
            int dark = 0;
            for (int y = 31; y < 299; y++)
            {
                int row = y * w;
                for (int x = 21; x < 429; x++)
                {
                    if (IsDark(fb[row + x]) && IsDark(fb[row + x + 1]) && IsDark(fb[row + w + x])) dark++;
                }
            }
            return dark;
        }

        // White pixels inside the same dialog area (about 110,000 pixels): the dialog's paper.
        private static int DialogWhitePixels(uint[] fb, int w, int h)
        {
            if (h < 310 || w < 440 || fb.Length < w * h) return 0;
            int white = 0;
            for (int y = 31; y < 299; y++)
            {
                int row = y * w;
                for (int x = 21; x < 429; x++)
                {
                    uint c = fb[row + x] & 0x00FFFFFFu;
                    if ((((c >> 16) & 0xFF) + ((c >> 8) & 0xFF) + (c & 0xFF)) > 600) white++;
                }
            }
            return white;
        }

        private static bool IsDark(uint c)
        {
            c &= 0x00FFFFFFu;
            return (((c >> 16) & 0xFF) + ((c >> 8) & 0xFF) + (c & 0xFF)) < 200;
        }

        /// <summary>
        /// Boots the System 7.0 Install 1 disk and reports the F-line instruction its Installer
        /// bombs on: the first F-line exceptions, with the instruction words at the faulting
        /// address. Reports, asserts nothing.
        /// </summary>
        [Test]
        [Explicit("Reports the F-line instruction the Installer bombs on; asserts nothing.")]
        [Timeout(1_800_000)]
        public void Diag_FloppyBoot_InstallDisk_FLineInstruction()
        {
            string home = RetroCorePaths.GetMachineHome("Macintosh");
            string floppy = Path.Combine(home, "Media", "Disks", "System 7.0 Install 1.img");
            if (!File.Exists(floppy)) Assert.Ignore("no System 7.0 Install 1.img");
            MacIIciMachine machine = new MacIIciMachine();
            if (!machine.TryLoadRomFromDirectory(home)) Assert.Ignore("no IIci ROM");
            machine.Reset();
            Assert.That(machine.Storage.MountFile(MacIIciMachine.FloppySlotId, 0, floppy, readOnly: true), Is.True);

            System.Text.StringBuilder log = new System.Text.StringBuilder();
            int fLines = 0;
            long instr = 0;
            // The last 256 instructions before the fault: PC and the words at it, read through the
            // MMU as the CPU saw them. The F-line word is the END of a walk through empty memory
            // (0000 = ORI.B #0,D0 executes silently), so the jump INTO that memory is what matters.
            const int RingSize = 8192;
            uint[] pcRing = new uint[RingSize];
            int ringPos = 0;
            System.Text.StringBuilder earlier = new System.Text.StringBuilder();
            int earlierCount = 0;
            machine.Cpu68030.ExceptionEntered += (uint pcAtEntry, uint handlerPc, byte vectorNumber, uint faultAddress) =>
            {
                // Every fault before the bomb (not A-line traps, not interrupts): a bad stack or an
                // odd address shows up here first.
                if (vectorNumber != 10 && vectorNumber < 24 && vectorNumber != 11 && earlierCount < 20)
                {
                    earlierCount++;
                    earlier.AppendLine($"  earlier fault: vector {vectorNumber} at PC=0x{pcAtEntry:X8} fault address=0x{faultAddress:X8} at {instr / 1_000_000}M");
                }
                if (vectorNumber != 11 || fLines >= 1) return;
                fLines++;
                RetroCore.CPU.MC68K.CpuState st = machine.Cpu68030.State;
                log.AppendLine($"  F-line at {instr / 1_000_000}M: PC=0x{pcAtEntry:X8} handler=0x{handlerPc:X8}");
                log.AppendLine($"    D0={st.D0:X8} D1={st.D1:X8} D2={st.D2:X8} D3={st.D3:X8} D4={st.D4:X8} D5={st.D5:X8} D6={st.D6:X8} D7={st.D7:X8}");
                log.AppendLine($"    A0={st.A0:X8} A1={st.A1:X8} A2={st.A2:X8} A3={st.A3:X8} A4={st.A4:X8} A5={st.A5:X8} A6={st.A6:X8} USP={st.USP:X8} SSP={st.SSP:X8} SR supervisor={st.SupervisorFlag != 0}");
                uint sp = st.SupervisorFlag != 0 ? st.SSP : st.USP;
                log.Append("    stack (32 longs from SP):");
                for (uint q = 0; q < 128; q += 4)
                {
                    uint phys;
                    if (!machine.Cpu68030.TryTranslateLogicalToPhysical(sp + q, true, out phys)) { log.Append(" ????????"); continue; }
                    log.Append($" {machine.Bus.ReadMemory(phys):X2}{machine.Bus.ReadMemory(phys + 1):X2}{machine.Bus.ReadMemory(phys + 2):X2}{machine.Bus.ReadMemory(phys + 3):X2}");
                }
                log.AppendLine();
                log.Append(earlier.ToString());
                RetroCore.CPU.MC68K.MC68KDisassembler dis = new RetroCore.CPU.MC68K.MC68KDisassembler(machine.Bus, RetroCore.CPU.MC68K.CpuLevel.M68030);
                // Find the first instruction of the walk through the RAM-test pattern (DB6D / 6DB6
                // words) and show the hundred instructions before it: the jump into it is there.
                int firstGarbage = -1;
                for (int k = 0; k < RingSize && firstGarbage < 0; k++)
                {
                    int idx = (ringPos + k) % RingSize;
                    uint pc = pcRing[idx];
                    if (pc == 0) continue;
                    uint ph;
                    if (!machine.Cpu68030.TryTranslateLogicalToPhysical(pc, true, out ph)) continue;
                    ushort w = (ushort)((machine.Bus.ReadMemory(ph) << 8) | machine.Bus.ReadMemory(ph + 1));
                    if (w == 0xDB6D || w == 0x6DB6 || w == 0xB6DB) firstGarbage = k;
                }
                int from = firstGarbage < 0 ? RingSize - 120 : Math.Max(0, firstGarbage - 110);
                int to = firstGarbage < 0 ? RingSize : Math.Min(RingSize, firstGarbage + 6);
                log.AppendLine($"    first garbage instruction at ring index {firstGarbage}; instructions {from}..{to} (oldest first; PC: opcode word):");
                for (int k = from; k < to; k++)
                {
                    int idx = (ringPos + k) % RingSize;
                    uint pc = pcRing[idx];
                    if (pc == 0) continue;
                    string text = "";
                    ushort op = 0;
                    uint phys;
                    if (machine.Cpu68030.TryTranslateLogicalToPhysical(pc, true, out phys))
                    {
                        op = (ushort)((machine.Bus.ReadMemory(phys) << 8) | machine.Bus.ReadMemory(phys + 1));
                        System.Collections.Generic.Dictionary<uint, string> one = dis.Disassemble(phys, phys + 2);
                        foreach (System.Collections.Generic.KeyValuePair<uint, string> kv in one) { text = kv.Value; break; }
                    }
                    log.AppendLine($"      {pc:X8}: {op:X4}  {text}");
                }
            };
            // Stop at the FIRST pattern word executed (the instruction register holds the opcode
            // just run), and show the instructions that led there: that is the jump into the walk.
            bool enteredGarbage = false;
            // Step log of the SANE routine at ROM $70ACC: SP, A6 and D0 at every instruction from
            // its entry to its RTS, so a wrong stack movement shows at the instruction that makes it.
            const uint SaneEntry = 0x40870ACCu;
            bool inSane = false;
            int saneSteps = 0;
            System.Text.StringBuilder saneLog = new System.Text.StringBuilder();
            for (instr = 0; instr < 700_000_000L && fLines < 1 && !enteredGarbage; instr++)
            {
                // Only the PC is recorded per instruction; the words are read at the fault (the
                // code regions do not change between the jump and the fault).
                uint pcBefore = machine.Cpu68030.State.PC;
                pcRing[ringPos] = pcBefore;
                ringPos = (ringPos + 1) % RingSize;
                if (pcBefore == SaneEntry && !inSane) { inSane = true; saneSteps = 0; saneLog.Clear(); }
                if (inSane && saneSteps < 400)
                {
                    RetroCore.CPU.MC68K.CpuState b = machine.Cpu68030.State;
                    uint sp = b.SupervisorFlag != 0 ? b.SSP : b.USP;
                    uint ph;
                    ushort w = 0;
                    if (machine.Cpu68030.TryTranslateLogicalToPhysical(pcBefore, true, out ph)) w = (ushort)((machine.Bus.ReadMemory(ph) << 8) | machine.Bus.ReadMemory(ph + 1));
                    string top = "";
                    if (machine.Cpu68030.TryTranslateLogicalToPhysical(sp, true, out ph)) top = $"{machine.Bus.ReadMemory(ph):X2}{machine.Bus.ReadMemory(ph + 1):X2}{machine.Bus.ReadMemory(ph + 2):X2}{machine.Bus.ReadMemory(ph + 3):X2}";
                    saneLog.AppendLine($"      {pcBefore:X8} {w:X4} SP={sp:X8} (SP)={top} A6={b.A6:X8} A0={b.A0:X8} A1={b.A1:X8} D0={b.D0:X8} D1={b.D1:X8} D5={b.D5:X8}");
                    saneSteps++;
                    if (w == 0x4E75 && pcBefore == 0x408711BCu) inSane = false;
                }
                machine.Run(1);
                // The walk ran at addresses with a junk high byte (0x046F....), outside the 8 MB
                // of RAM (below 0x01000000) and the ROM (0x40800000 up): the first PC outside both
                // is the landing point of the bad jump.
                uint pcNow = machine.Cpu68030.State.PC;
                if (pcNow >= 0x01000000u && pcNow < 0x40000000u)
                {
                    enteredGarbage = true;
                    RetroCore.CPU.MC68K.CpuState st = machine.Cpu68030.State;
                    log.AppendLine($"  PC LEFT RAM AND ROM at {instr / 1_000_000}M: PC now 0x{st.PC:X8}, previous PC 0x{st.PPC:X8}, last opcode 0x{st.IR:X4}");
                    log.AppendLine("    SANE routine step log (PC opcode SP (SP) A6 A0 A1 D0 D1 D5):");
                    log.Append(saneLog.ToString());
                    log.AppendLine($"    D0={st.D0:X8} D1={st.D1:X8} D2={st.D2:X8} D3={st.D3:X8} D4={st.D4:X8} D5={st.D5:X8} D6={st.D6:X8} D7={st.D7:X8}");
                    log.AppendLine($"    A0={st.A0:X8} A1={st.A1:X8} A2={st.A2:X8} A3={st.A3:X8} A4={st.A4:X8} A5={st.A5:X8} A6={st.A6:X8} USP={st.USP:X8} SSP={st.SSP:X8} supervisor={st.SupervisorFlag != 0}");
                    uint sp = st.SupervisorFlag != 0 ? st.SSP : st.USP;
                    log.Append("    stack (24 longs from SP):");
                    for (uint q = 0; q < 96; q += 4)
                    {
                        uint ph;
                        if (!machine.Cpu68030.TryTranslateLogicalToPhysical(sp + q, true, out ph)) { log.Append(" ????????"); continue; }
                        log.Append($" {machine.Bus.ReadMemory(ph):X2}{machine.Bus.ReadMemory(ph + 1):X2}{machine.Bus.ReadMemory(ph + 2):X2}{machine.Bus.ReadMemory(ph + 3):X2}");
                    }
                    log.AppendLine();
                    RetroCore.CPU.MC68K.MC68KDisassembler dis2 = new RetroCore.CPU.MC68K.MC68KDisassembler(machine.Bus, RetroCore.CPU.MC68K.CpuLevel.M68030);
                    log.AppendLine("    the 300 instructions before (oldest first):");
                    for (int k = RingSize - 300; k < RingSize; k++)
                    {
                        int idx = (ringPos + k) % RingSize;
                        uint pc = pcRing[idx];
                        if (pc == 0) continue;
                        string text = "";
                        ushort op = 0;
                        uint ph;
                        if (machine.Cpu68030.TryTranslateLogicalToPhysical(pc, true, out ph))
                        {
                            op = (ushort)((machine.Bus.ReadMemory(ph) << 8) | machine.Bus.ReadMemory(ph + 1));
                            System.Collections.Generic.Dictionary<uint, string> one = dis2.Disassemble(ph, ph + 2);
                            foreach (System.Collections.Generic.KeyValuePair<uint, string> kv in one) { text = kv.Value; break; }
                        }
                        log.AppendLine($"      {pc:X8}: {op:X4}  {text}");
                    }
                }
            }
            string bmpInstall = Path.Combine(TestContext.CurrentContext.TestDirectory, "_maciici_install_disk.bmp");
            SaveDisplayBmp(machine.Display.GetDisplayBuffer(), machine.Display.Capabilities.Width, machine.Display.Capabilities.Height, bmpInstall);
            log.AppendLine($"ran {instr / 1_000_000}M instructions, {fLines} F-line exceptions logged; screen: {bmpInstall}");
            TextContextWrite(log);
        }

        private static void TextContextWrite(System.Text.StringBuilder log)
        {
            TestContext.Out.WriteLine(log.ToString());
        }

        /// <summary>
        /// Diagnostic for the floppy boot: what the IIci ROM asks the floppy chip for. Samples the
        /// chip every 10M instructions and ends with the drive-register senses read, the last drive
        /// register writes, and the mode writes seen.
        /// </summary>
        [TestCase(false, true)]
        [TestCase(true, true)]
        [Explicit("Floppy-boot diagnostic; reports, asserts nothing. The two arguments are the levels of drive sense registers 1010 (high-density drive) and 1011.")]
        [Timeout(1_800_000)]
        public void Diag_FloppyBoot_WhatTheRomAsksTheChip(bool sense1010, bool sense1011)
        {
            string home = RetroCorePaths.GetMachineHome("Macintosh");
            string floppy = Path.Combine(home, "Media", "Disks", "System 7.0 Install 1.img");
            if (!File.Exists(floppy)) Assert.Ignore("no System 7.0 Install 1.img");
            MacIIciMachine machine = new MacIIciMachine();
            if (!machine.TryLoadRomFromDirectory(home)) Assert.Ignore("no IIci ROM");
            machine.Reset();
            Assert.That(machine.Storage.MountFile(MacIIciMachine.FloppySlotId, 0, floppy, readOnly: true), Is.True);

            RetroCore.Chips.Apple.FDD.SWIM.SWIM1Controller sw = machine.Iwm;
            sw.IsHighDensityDrive = sense1010;
            sw.SenseLine1011 = sense1011;
            System.Text.StringBuilder log = new System.Text.StringBuilder();
            log.AppendLine($"=== sense 1010 = {(sense1010 ? 1 : 0)}, sense 1011 = {(sense1011 ? 1 : 0)} ===");
            // Where in the ROM the SWIM-set mark register (slot 9) is read: the routine that decides
            // whether the mark the chip delivered is the one it wants.
            uint markAddr = sw.StartAddress + 0x1200;
            uint[] markPcs = new uint[16];
            bool[] markPcIsm = new bool[16];
            int markPcCount = 0;
            long swimReadsSeen = 0;
            machine.Bus.MemoryAccessed += (addr, space, value, isWrite, dev, accessType) =>
            {
                if (isWrite) return;
                if ((addr & 0x00FFFFFFu) < (sw.StartAddress & 0x00FFFFFFu) || (addr & 0x00FFFFFFu) > (sw.EndAddress & 0x00FFFFFFu)) return;
                swimReadsSeen++;
                if (((addr & 0x00FFFFFFu) >> 9) != ((markAddr & 0x00FFFFFFu) >> 9) || markPcCount >= markPcs.Length) return;
                uint pc = machine.Cpu68030.State.PC;
                for (int k = 0; k < markPcCount; k++) if (markPcs[k] == pc) return;
                markPcIsm[markPcCount] = sw.DiagInIsmMode;
                markPcs[markPcCount++] = pc;
            };
            long ismReadsSeen = 0;
            long iwmReadsSeen = 0;
            // Every drive register strobe with the served-byte count at that moment.
            System.Text.StringBuilder strobeLog = new System.Text.StringBuilder();
            long strobesSeen = 0;
            int prevServed = -1;
            bool doubledShown = false;
            System.Text.StringBuilder disassemblies = new System.Text.StringBuilder();
            for (long i = 0; i < 200_000_000L; i++)
            {
                machine.Run(1);
                if (sw.DiagStrobeCount != strobesSeen)
                {
                    strobesSeen = sw.DiagStrobeCount;
                    strobeLog.Append($" {sw.DiagEmulatedNs / 1000}us:{sw.DiagLastStrobe:X}@{sw.DiagServedCount}");
                }
                if (sw.DiagIwmDataReads != iwmReadsSeen)
                {
                    // The instruction just executed took a complete byte from the IWM data register.
                    iwmReadsSeen = sw.DiagIwmDataReads;
                    int served = sw.DiagServedCount > 0 && sw.DiagServedCount <= sw.DiagServedRing.Length ? sw.DiagServedRing[sw.DiagServedCount - 1] : -1;
                    bool doubled = served == prevServed && served != 0xFF;
                    prevServed = served;
                    if (doubled && !doubledShown)
                    {
                        doubledShown = true;
                        uint ppc = machine.Cpu68030.State.PPC;
                        uint phys;
                        bool mapped = machine.Cpu68030.TryTranslateLogicalToPhysical(ppc, true, out phys);
                        disassemblies.AppendLine($"--- first repeated byte 0x{served:X2} (served #{sw.DiagServedCount}) read by the instruction at logical 0x{ppc:X8} = physical {(mapped ? "0x" + phys.ToString("X8") : "(not mapped)")} ---");
                        disassemblies.AppendLine("  last 60 chip accesses (ns-offset slot R/W byte):");
                        long from = Math.Max(0, sw.DiagAccessCount - 60);
                        long tBase0 = sw.DiagAccessRing[from & 4095] >> 16;
                        for (long k = from; k < sw.DiagAccessCount; k++)
                        {
                            long e = sw.DiagAccessRing[k & 4095];
                            long ns = (e >> 16) - tBase0;
                            disassemblies.AppendLine($"    #{k} +{ns / 1000}.{(ns % 1000) / 100:D1}us slot{(e >> 12) & 0xF,2} {((e & 0x800) != 0 ? "W" : "R")} 0x{e & 0xFF:X2}");
                        }
                        if (mapped)
                        {
                            RetroCore.CPU.MC68K.MC68KDisassembler disNow = new RetroCore.CPU.MC68K.MC68KDisassembler(machine.Bus, RetroCore.CPU.MC68K.CpuLevel.M68030);
                            System.Collections.Generic.Dictionary<uint, string> linesNow = disNow.Disassemble(phys - 0x40, phys + 0x60);
                            foreach (System.Collections.Generic.KeyValuePair<uint, string> kv in linesNow) disassemblies.AppendLine($"  {kv.Key - phys + ppc:X8}: {kv.Value}{(kv.Key == phys ? "   <-- this read" : "")}");
                        }
                    }
                }
                if (sw.DiagIsmDataReads != ismReadsSeen)
                {
                    // The instruction just executed read the SWIM-set data or mark register.
                    ismReadsSeen = sw.DiagIsmDataReads;
                    uint ppc = machine.Cpu68030.State.PPC;
                    bool known = false;
                    for (int k = 0; k < markPcCount; k++) if (markPcs[k] == ppc) { known = true; break; }
                    if (!known && markPcCount < markPcs.Length)
                    {
                        markPcIsm[markPcCount] = true;
                        markPcs[markPcCount++] = ppc;
                        // The driver lives in RAM and is gone by the end of the run: disassemble it now,
                        // at the PHYSICAL address the 68030's page table maps this logical address to.
                        uint phys;
                        bool mapped = machine.Cpu68030.TryTranslateLogicalToPhysical(ppc, true, out phys);
                        disassemblies.AppendLine($"--- driver code around the SWIM-set FIFO read at logical 0x{ppc:X8} = physical {(mapped ? "0x" + phys.ToString("X8") : "(not mapped)")} ---");
                        if (mapped)
                        {
                            // The bytes the compare table may live in: the 0x70 bytes before the read.
                            disassemblies.Append("  bytes before the routine:");
                            for (uint q = phys - 0x70; q < phys - 0x50; q++) disassemblies.Append($" {machine.Bus.ReadMemory(q):X2}");
                            disassemblies.AppendLine();
                            RetroCore.CPU.MC68K.MC68KDisassembler disNow = new RetroCore.CPU.MC68K.MC68KDisassembler(machine.Bus, RetroCore.CPU.MC68K.CpuLevel.M68030);
                            System.Collections.Generic.Dictionary<uint, string> linesNow = disNow.Disassemble(phys - 0x60, phys + 0xA0);
                            foreach (System.Collections.Generic.KeyValuePair<uint, string> kv in linesNow) disassemblies.AppendLine($"  {kv.Key - phys + ppc:X8}: {kv.Value}{(kv.Key == phys ? "   <-- this read" : "")}");
                        }
                    }
                }
                if ((i + 1) % 10_000_000L == 0)
                {
                    log.AppendLine($"  @{(i + 1) / 1_000_000}M PC=0x{machine.Cpu68030.State.PC:X8} ns={sw.DiagEmulatedNs / 1_000_000}ms diskBytes={sw.DiagDiskBytes} served={sw.DiagServedCount} emptyReads={sw.DiagDataReadsEmpty} allOnesReads={sw.DiagReadsAllOnes} writeStateReads={sw.DiagReadsInWriteState} ismReads={sw.DiagIsmDataReads} ism={sw.DiagInIsmMode} enabled={sw.EnabledDrive} motor={sw.DiagMotorRunning} tachToggles={sw.DiagTachToggles} mode=0x{sw.DiagMode:X2} modeWrites={sw.DiagModeWrites} modeRefused={sw.DiagModeWritesRefused} knock={sw.DiagKnock} hold={sw.DiagEnableHoldNs / 1_000_000}ms strobes={sw.DiagStrobeCount} last=0x{sw.DiagLastStrobe:X} trk={sw.DiagTrack} trkBytes={sw.DiagStreamLength} probes={sw.DiagSonyProbeCount}");
                }
            }
            string[] imNames = { "DIRTN", "CSTIN", "STEP", "WRTPRT", "MOTORON", "TKO", "SWITCHED", "TACH", "RDDATA0", "RDDATA1", "1010", "1011", "SIDES", "READY", "1110", "DRVIN" };
            log.AppendLine("sense reads by register (CA2 CA1 CA0 SEL), whole run:");
            for (int r = 0; r < 16; r++)
                if (sw.DiagSenseReads[r] > 0)
                    log.AppendLine($"  {Convert.ToString(r, 2).PadLeft(4, '0')} {imNames[r],-9} reads={sw.DiagSenseReads[r],-8} high={sw.DiagSenseHigh[r]}");
            long sn = sw.DiagStrobeCount;
            long sstart = sn > 32 ? sn - 32 : 0;
            log.Append("last drive register writes (ms:code, code = (CA1 CA0 SEL)<<1 | CA2; 8/9 = motor on/off, 0/1 direction, 4 step, D eject):");
            for (long k = sstart; k < sn; k++)
            {
                long e = sw.DiagStrobeRing[k & 31];
                log.Append($" {(e >> 4) / 1_000_000}:{e & 0xF:X}");
            }
            log.AppendLine();
            log.Append("first disk bytes after MOTORON (us since the first):");
            long t0 = sw.DiagDiskByteRingCount > 0 ? sw.DiagDiskByteRing[0] : 0;
            for (int k = 0; k < Math.Min(40, sw.DiagDiskByteRingCount); k++) log.Append($" {(sw.DiagDiskByteRing[k] - t0) / 1000}");
            log.AppendLine();
            log.Append("first data-register reads after MOTORON (us since the first disk byte, + = a byte was there, - = empty):");
            for (int k = 0; k < Math.Min(120, sw.DiagDataReadRingCount); k++)
            {
                long e = sw.DiagDataReadRing[k];
                log.Append($" {((e >> 1) - t0) / 1000}{((e & 1) != 0 ? "+" : "-")}");
            }
            log.AppendLine();
            log.Append("first GCR bytes the ROM read (hex):");
            int servedN = (int)Math.Min(sw.DiagServedCount, sw.DiagServedRing.Length);
            for (int k = 0; k < Math.Min(96, servedN); k++) log.Append($" {sw.DiagServedRing[k]:X2}");
            log.AppendLine();
            if (sw.DiagFirstModeWriteAt >= 0)
            {
                long from = Math.Max(0, sw.DiagFirstModeWriteAt - 24);
                long to = Math.Min(sw.DiagAccessCount, sw.DiagFirstModeWriteAt + 260);
                if (sw.DiagAccessCount - from > 4096) from = sw.DiagAccessCount - 4096;
                log.AppendLine($"chip accesses around the first mode write (#{sw.DiagFirstModeWriteAt}): index ns-offset slot R/W [ism] byte");
                long tBase = sw.DiagAccessRing[from & 4095] >> 16;
                for (long k = from; k < to; k++)
                {
                    long e = sw.DiagAccessRing[k & 4095];
                    long ns = (e >> 16) - tBase;
                    int slot = (int)((e >> 12) & 0xF);
                    bool w = (e & 0x800) != 0;
                    bool ism = (e & 0x400) != 0;
                    log.AppendLine($"  #{k} +{ns / 1000}.{(ns % 1000) / 100:D1}us slot{slot,2} {(w ? "W" : "R")}{(ism ? " ism" : "    ")} 0x{e & 0xFF:X2}{(k == sw.DiagFirstModeWriteAt ? "  <-- first mode write" : "")}");
                }
            }
            if (sw.DiagActionSetAt >= 0)
            {
                long from = Math.Max(0, sw.DiagActionSetAt - 40);
                long to = Math.Min(sw.DiagAccessCount, sw.DiagActionSetAt + 300);
                log.AppendLine($"chip accesses around the 2nd ACTION in read mode (#{sw.DiagActionSetAt}, {sw.DiagActionReads} in all): index ns-offset slot R/W [ism] byte");
                long tBase2 = sw.DiagAccessRing[from & 4095] >> 16;
                for (long k = from; k < to; k++)
                {
                    long e = sw.DiagAccessRing[k & 4095];
                    long ns = (e >> 16) - tBase2;
                    int slot = (int)((e >> 12) & 0xF);
                    bool w = (e & 0x800) != 0;
                    bool ism = (e & 0x400) != 0;
                    log.AppendLine($"  #{k} +{ns / 1000}.{(ns % 1000) / 100:D1}us slot{slot,2} {(w ? "W" : "R")}{(ism ? " ism" : "    ")} 0x{e & 0xFF:X2}{(k == sw.DiagActionSetAt ? "  <-- ACTION set" : "")}");
                }
            }
            log.AppendLine($"bus reads in the floppy window seen by the hook: {swimReadsSeen:N0}; chip window 0x{sw.StartAddress:X8}-0x{sw.EndAddress:X8}; distinct PCs reading slot 9: {markPcCount}");
            log.Append(disassemblies.ToString());
            log.AppendLine("every drive register strobe (us:code@servedCount):" + strobeLog.ToString());
            // Every byte the ROM took, 32 per line with the ns of the first byte of the line, and
            // each address field decoded (D5 AA 96 then track, sector, side, format, checksum).
            log.AppendLine("every byte served to the ROM:");
            int total = (int)Math.Min(sw.DiagServedCount, sw.DiagServedRing.Length);
            for (int k = 0; k < total; k += 32)
            {
                log.Append($"  {k,5} {sw.DiagServedNsRing[k] / 1000,9}us:");
                for (int j = k; j < Math.Min(total, k + 32); j++) log.Append($" {sw.DiagServedRing[j]:X2}");
                log.AppendLine();
            }
            log.AppendLine("address fields found in the served bytes (index: track sector side format checksum):");
            for (int k = 0; k + 7 < total; k++)
            {
                if (sw.DiagServedRing[k] != 0xD5 || sw.DiagServedRing[k + 1] != 0xAA || sw.DiagServedRing[k + 2] != 0x96) continue;
                log.AppendLine($"  {k}: {RetroCore.Chips.Apple.FDD.MacGcrCodec.Decode6(sw.DiagServedRing[k + 3])} {RetroCore.Chips.Apple.FDD.MacGcrCodec.Decode6(sw.DiagServedRing[k + 4])} {RetroCore.Chips.Apple.FDD.MacGcrCodec.Decode6(sw.DiagServedRing[k + 5])} {RetroCore.Chips.Apple.FDD.MacGcrCodec.Decode6(sw.DiagServedRing[k + 6])} {RetroCore.Chips.Apple.FDD.MacGcrCodec.Decode6(sw.DiagServedRing[k + 7])}  then {sw.DiagServedRing[k + 8]:X2} {sw.DiagServedRing[k + 9]:X2}");
            }
            log.AppendLine("data-register reads by soft-switch slot:");
            for (int r = 0; r < 16; r++)
                if (sw.DiagDataModeRegReads[r] > 0) log.AppendLine($"  slot {r,2} reads={sw.DiagDataModeRegReads[r]}");
            TestContext.Out.WriteLine(log.ToString());
        }

        /// <summary>Write the display buffer as a 24-bit BMP (bottom-up rows, as the format wants).</summary>
        /// <param name="fb">Framebuffer, one 0x00RRGGBB pixel per entry.</param>
        /// <param name="w">Width in pixels.</param>
        /// <param name="h">Height in pixels.</param>
        /// <param name="path">Output file.</param>
        private static void SaveDisplayBmp(uint[]? fb, int w, int h, string path)
        {
            if (fb == null || w <= 0 || h <= 0 || fb.Length < w * h) return;
            int rowBytes = w * 3;
            byte[] bmp = new byte[54 + rowBytes * h];
            bmp[0] = (byte)'B'; bmp[1] = (byte)'M';
            int fileSize = bmp.Length;
            bmp[2] = (byte)fileSize; bmp[3] = (byte)(fileSize >> 8); bmp[4] = (byte)(fileSize >> 16); bmp[5] = (byte)(fileSize >> 24);
            bmp[10] = 54; bmp[14] = 40;
            bmp[18] = (byte)(w & 0xFF); bmp[19] = (byte)(w >> 8);
            bmp[22] = (byte)(h & 0xFF); bmp[23] = (byte)(h >> 8);
            bmp[26] = 1; bmp[28] = 24;
            int o = 54;
            for (int y = h - 1; y >= 0; y--)
            {
                for (int x = 0; x < w; x++)
                {
                    uint c = fb[y * w + x];
                    bmp[o++] = (byte)c;          // blue
                    bmp[o++] = (byte)(c >> 8);   // green
                    bmp[o++] = (byte)(c >> 16);  // red
                }
            }
            File.WriteAllBytes(path, bmp);
        }

        /// <summary>Counts distinct colours, stopping early once the frame is clearly not uniform.</summary>
        /// <param name="fb">Framebuffer.</param>
        /// <param name="count">Pixels to consider.</param>
        /// <returns>Number of distinct colours, capped at 64.</returns>
        private static int CountDistinct(uint[] fb, int count)
        {
            Span<uint> seen = stackalloc uint[64];
            int n = 0;
            for (int i = 0; i < count; i += 7)
            {
                uint c = fb[i] & 0x00FFFFFFu;
                bool known = false;
                for (int k = 0; k < n; k++)
                {
                    if (seen[k] == c) { known = true; break; }
                }
                if (!known)
                {
                    if (n >= 64) return 64;
                    seen[n++] = c;
                }
            }
            return n;
        }

        /// <summary>Counts pixels that are not pure black.</summary>
        /// <param name="fb">Framebuffer.</param>
        /// <param name="count">Pixels to consider.</param>
        /// <returns>Non-black pixel count.</returns>
        private static int CountNonBlack(uint[] fb, int count)
        {
            int n = 0;
            for (int i = 0; i < count; i++)
            {
                if ((fb[i] & 0x00FFFFFFu) != 0) n++;
            }
            return n;
        }

        /// <summary>Fraction of the top 18 rows that carry the brightest colour in the frame.</summary>
        /// <param name="fb">Framebuffer.</param>
        /// <param name="w">Width.</param>
        /// <param name="h">Height.</param>
        /// <returns>Ratio from 0 to 1.</returns>
        // Dark pixels in the menu bar's left 400 columns, rows 1 to 17: the menu titles. The empty
        // bar the System draws first has none; the Finder's "File Edit View Special" has hundreds.
        private static int MenuBarDarkPixels(uint[] fb, int w, int h)
        {
            if (h < 20 || fb.Length < w * h) return 0;
            int dark = 0;
            int right = Math.Min(w, 400);
            for (int y = 1; y < 18; y++)
            {
                int row = y * w;
                for (int x = 0; x < right; x++)
                {
                    uint c = fb[row + x] & 0x00FFFFFFu;
                    int luma = (int)(((c >> 16) & 0xFF) + ((c >> 8) & 0xFF) + (c & 0xFF));
                    if (luma < 200) dark++;
                }
            }
            return dark;
        }

        private static double TopRowWhiteRatio(uint[] fb, int w, int h)
        {
            if (h < 20) return 0;

            uint brightest = 0;
            int bestLuma = -1;
            for (int i = 0; i < w * h; i += 11)
            {
                uint c = fb[i] & 0x00FFFFFFu;
                int luma = (int)(((c >> 16) & 0xFF) + ((c >> 8) & 0xFF) + (c & 0xFF));
                if (luma > bestLuma) { bestLuma = luma; brightest = c; }
            }

            int hits = 0;
            for (int y = 0; y < 18; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    if ((fb[y * w + x] & 0x00FFFFFFu) == brightest) hits++;
                }
            }
            return (double)hits / (18 * w);
        }
    }
}
