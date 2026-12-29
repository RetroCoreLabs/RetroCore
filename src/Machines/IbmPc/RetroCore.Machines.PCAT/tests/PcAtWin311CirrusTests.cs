//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Paths;
using NUnit.Framework;
using RetroCore.Chips.Cirrus;
using RetroCore.Media.DiskFiles;
using RetroCore.Testing;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Run by name: Windows 3.11 on the 486 CS4031 board with the Cirrus Logic CL-GD5428 card
    /// (card <c>gd5428</c> in slot 5) installs Cirrus Logic's own Windows 3.1 driver, version
    /// 1.43, through Windows Setup, and comes up in Program Manager in a 256-colour mode of the
    /// card: 800 x 600 or 1024 x 768.
    /// </summary>
    /// <remarks>
    /// <para>The driver comes as the zip file <c>CL_5426.zip</c> (the files of its floppy, most of
    /// them compressed by Microsoft's COMPRESS, named with a final underscore). Only the zip is
    /// opened on the host: its files are written unchanged into <c>C:\CIRRUS</c> of a copy of the
    /// installed disk with <see cref="DiskImageFiles.CopyWithFiles"/>, as a person would copy the
    /// floppy. Windows Setup, run from DOS, then reads the driver's <c>OEMSETUP.INF</c> there and
    /// expands the files itself, as it does from the floppy.</para>
    /// <para>The machine is driven only through its keyboard (<see cref="GuestDesktopDriver"/>).
    /// The kept disk image is never written; the copy is deleted after the run. Frames go to
    /// <see cref="OutputFolder"/>, and with the docs switch on the 800 x 600 run's frames also go
    /// to <c>docs/images/windows-3.11/cirrus</c>.</para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class PcAtWin311CirrusTests
    {
        // ── Fields ──

        private PcAt486Cs4031Machine _machine = null!;

        // ── Constants ──

        // The documentation pictures' folder under docs/images.
        private const string DocsFolder = "windows-3.11/cirrus";

        // The text-screen column Setup's list rows are read at to find the highlighted one: the
        // lists start in column 7, so column 12 is inside every entry's text.
        private const int ListColumn = 12;

        // ── Properties ──

        /// <summary>
        /// Gets the folder the frames of a run go to: <c>Screenshots/win311-cirrus</c> in the PC/AT
        /// machine folder (one folder per screen size under it), where they survive the run.
        /// </summary>
        public static string OutputFolder => Path.Combine(OsTestReport.FolderFor(typeof(PcAt386Machine)), "Screenshots", "win311-cirrus");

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
        /// Installs the Cirrus driver v1.43 in one of its 256-colour modes from DOS-mode Windows
        /// Setup, starts Windows, and checks that Program Manager is drawn in that mode: the
        /// chip's picture size, its colour depth, and the colours of the desktop and of Program
        /// Manager's title bar.
        /// </summary>
        /// <param name="entry">
        /// The end of the entry's text in Setup's list of the driver's modes (OEMSETUP.INF
        /// [display]).
        /// </param>
        /// <param name="videoMode">
        /// The <c>videomode=</c> number OEMSETUP.INF writes for that entry (decimal; the Cirrus
        /// BIOS mode number the driver sets).
        /// </param>
        /// <param name="width">
        /// The picture's width in pixels.
        /// </param>
        /// <param name="height">
        /// The picture's height in lines.
        /// </param>
        [TestCase("800x600x256", 92, 800, 600)]
        [TestCase("1024x768x256 Smlfnt", 96, 1024, 768)]
        [Explicit("OS run of several minutes; needs unittest-msdos-6.22-windows-3.11-ami486.img in the PC/AT HardDisks folder, Drivers/Cirrus-CL-GD5426-5428-Win31-v1.43/CL_5426.zip in the PC/AT machine folder, and the Cirrus BIOS SVGA141.ROM")]
        public void Windows311_InstallsTheCirrusDriver_AndRunsIn256Colours(string entry, int videoMode, int width, int height)
        {
            string disk = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks", "unittest-msdos-6.22-windows-3.11-ami486.img");
            string zip = Path.Combine(RetroCorePaths.GetMachineHome(typeof(PcAt386Machine)), "Drivers", "Cirrus-CL-GD5426-5428-Win31-v1.43", "CL_5426.zip");
            Assert.That(File.Exists(disk), Is.True, "missing " + disk);
            Assert.That(File.Exists(zip), Is.True, "missing " + zip);

            string folder = Path.Combine(OutputFolder, width + "x" + height);
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
            Directory.CreateDirectory(folder);

            string copy = Path.Combine(Path.GetTempPath(), "retrocore-win311-cirrus-" + Guid.NewGuid().ToString("N") + ".img");
            try
            {
                DiskImageFiles.CopyWithFiles(disk, copy, 0, DriverFiles(zip, "\\CIRRUS"));
                File.SetAttributes(copy, FileAttributes.Normal);

                _machine = AmiCs4031Setup.PreparedBoard("1.44", disk);
                _machine.ConfigureFromArgs(new[] { "--isa5=gd5428" });
                Assert.That(_machine.CardSetupProblems(), Is.Empty);
                Assert.That(_machine.Video, Is.SameAs(_machine.CirrusChip), "the Cirrus chip is the screen");
                bool docs = width == 800;
                GuestDesktopDriver keys = new GuestDesktopDriver(_machine, folder, docs ? DocsFolder : null);

                Assert.That(_machine.MountHardDiskFile(0, copy), Is.True);
                _machine.Reset();
                string screen = AmiCs4031Setup.RunUntil(_machine, "C:\\>", 400);
                Assert.That(screen, Does.Contain("C:\\>"), "DOS prompt. Screen:\n" + screen);

                // Windows Setup run from DOS, with Windows already installed, shows the system
                // settings and lets one be changed.
                keys.Type("cd \\windows\r");
                keys.Type("setup\r");
                screen = AmiCs4031Setup.RunUntil(_machine, "Complete Changes", 200);
                Log("setup", screen);
                keys.Shot("setup");
                Assert.That(screen, Does.Contain("Display:          VGA"), "Setup's list of settings. Screen:\n" + screen);

                // The highlight starts on "Complete Changes"; Display is seven rows up.
                keys.Repeat(HostKey.Up, 7);
                keys.Key(HostKey.Return);
                keys.Settle(4, 40);
                screen = AmiCs4031Setup.ReadScreen(_machine);
                Log("display list", screen);
                Assert.That(screen, Does.Contain("change the type of Display"), "Setup's list of displays. Screen:\n" + screen);

                // "Other (Requires disk provided by a hardware manufacturer)" is the last row.
                for (int i = 0; i < 40 && !Highlighted().StartsWith("Other", StringComparison.Ordinal); i++)
                {
                    keys.Repeat(HostKey.Down, 1);
                }
                Assert.That(Highlighted(), Does.StartWith("Other"), "the Other row");
                keys.Shot("display-other");
                keys.Key(HostKey.Return);
                keys.Settle(4, 40);
                screen = AmiCs4031Setup.ReadScreen(_machine);
                Log("path", screen);
                Assert.That(screen, Does.Contain("display driver disk"), "Setup asks where the driver is. Screen:\n" + screen);

                // The path in the box is A:\; it is replaced by the folder the files were put in.
                keys.Repeat(HostKey.Back, 3);
                keys.Type("C:\\CIRRUS\\");
                keys.Shot("path");
                keys.Type("\r");
                keys.Settle(4, 60);
                screen = AmiCs4031Setup.ReadScreen(_machine);
                Log("driver list", screen);
                Assert.That(screen, Does.Contain("GD5426/28 v1.43"), "Setup lists the driver's modes from OEMSETUP.INF. Screen:\n" + screen);
                for (int i = 0; i < 30 && !Highlighted().EndsWith(entry, StringComparison.Ordinal); i++)
                {
                    keys.Repeat(HostKey.Down, 1);
                }
                Assert.That(Highlighted(), Is.EqualTo("GD5426/28 v1.43, " + entry), "the mode's row");
                keys.Shot("driver-mode");
                keys.Key(HostKey.Return);
                keys.Settle(4, 60);
                screen = AmiCs4031Setup.ReadScreen(_machine);
                Log("system information", screen);
                keys.Shot("system-information");
                Assert.That(screen, Does.Contain("Display:          GD5426/28 v1.43, " + entry), "the chosen display. Screen:\n" + screen);

                // Down to "Complete Changes", the last row (the list stops there), and Enter:
                // Setup copies and expands the files. It asks for the driver disk again for the
                // first file; the answer is the same folder.
                keys.Repeat(HostKey.Down, 12);
                keys.Key(HostKey.Return);
                bool asked = false;
                for (int i = 0; i < 20; i++)
                {
                    keys.Settle(4, 100);
                    screen = AmiCs4031Setup.ReadScreen(_machine);
                    Log("copy " + i, screen);
                    if (screen.Contains("Please insert", StringComparison.Ordinal))
                    {
                        asked = true;
                        keys.Shot("insert-driver-disk");
                        keys.Repeat(HostKey.Back, Highlighted().Length);
                        keys.Type("C:\\CIRRUS\\\r");
                        continue;
                    }
                    if (screen.Contains("Please wait while Setup copies", StringComparison.Ordinal))
                    {
                        continue;
                    }
                    break;
                }
                Assert.That(asked, Is.True, "Setup asked for the driver disk while copying");
                Assert.That(screen, Does.Contain("C:\\WINDOWS>"), "Setup is done and back in DOS. Screen:\n" + screen);

                // What Setup wrote: the driver in SYSTEM.INI, the mode the driver is to set
                // (OEMSETUP.INF's work section for the entry), and the expanded driver file.
                keys.Type("cls\r");
                keys.Type("find \"display.drv\" system.ini\r");
                keys.Type("find \"videomode\" system.ini\r");
                keys.Type("dir system\\256_1280.drv\r");
                screen = AmiCs4031Setup.RunUntil(_machine, "bytes free", 40);
                Log("system.ini", screen);
                keys.Shot("system-ini");
                Assert.That(screen, Does.Contain("display.drv=256_1280.drv"), "SYSTEM.INI names the Cirrus driver. Screen:\n" + screen);
                Assert.That(screen, Does.Contain("videomode=" + videoMode), "SYSTEM.INI names the mode. Screen:\n" + screen);
                Assert.That(AmiCs4031Setup.LineWith(screen, "256_1280 DRV"), Does.Contain("125,920"), "the driver is in WINDOWS\\SYSTEM. Screen:\n" + screen);

                // Windows comes up with the Cirrus driver.
                keys.Type("win\r");
                keys.Settle(60, 400);
                keys.Shot("program-manager");
                if (!docs)
                {
                    GuestDesktopDriver.DocsPicture(_machine, DocsFolder, "20-program-manager-" + width + "x" + height);
                }

                CirrusGd5428 chip = _machine.CirrusChip;
                TestContext.Progress.WriteLine("chip shows " + chip.Capabilities.VideoMode);
                TestContext.Progress.WriteLine("cursor: on " + chip.CursorEnabled + ", size " + chip.CursorSize + ", at " + chip.CursorX + "," + chip.CursorY
                    + ", pattern at " + chip.CursorPatternAddress.ToString("X5") + "h, colours " + chip.GetExtraDacColour(0).ToString("X8") + " " + chip.GetExtraDacColour(1).ToString("X8"));
                Assert.That(chip.IsGraphicsMode, Is.True, "the card is in a graphics mode");
                Assert.That(chip.Capabilities.Width, Is.EqualTo(width), "the picture's width");
                Assert.That(chip.Capabilities.Height, Is.EqualTo(height), "the picture's height");
                Assert.That(chip.Capabilities.ColorDepth, Is.EqualTo(8), "256 colours");
                AssertProgramManager(chip, width, height);
                AssertPointerInTheMiddle(chip, width, height);
                RetroCore.Machines.Sun4m.Tests.FrameProof.AssertShowsSomething(chip, "windows311-cirrus-" + width + "x" + height, 0.10);
            }
            finally
            {
                _machine?.UnmountHardDisk(0);
                try { File.Delete(copy); } catch (IOException) { }
            }
        }

        // ── Private methods ──

        // Every file of the driver's zip, unchanged (still compressed where the floppy has them
        // compressed), under the folder on the disk image, keeping the zip's own folders.
        private static List<DiskImageFileToAdd> DriverFiles(string zip, string target)
        {
            List<DiskImageFileToAdd> files = new List<DiskImageFileToAdd>();
            using ZipArchive archive = ZipFile.OpenRead(zip);
            for (int i = 0; i < archive.Entries.Count; i++)
            {
                ZipArchiveEntry entry = archive.Entries[i];
                if (entry.FullName.EndsWith('/'))
                {
                    continue;
                }
                byte[] content = new byte[entry.Length];
                using (Stream stream = entry.Open())
                {
                    stream.ReadExactly(content);
                }
                files.Add(new DiskImageFileToAdd(target + "\\" + entry.FullName.Replace('/', '\\'), content));
            }
            return files;
        }

        // Program Manager as Windows 3.11 first draws it: the grey desktop covers at least a
        // third of the picture, there is white (the window's inside), and the strip of the
        // title bar left of the title text is the active title colour, a dark blue.
        private static void AssertProgramManager(CirrusGd5428 chip, int width, int height)
        {
            uint[] frame = chip.GetDisplayBuffer()!;
            int grey = 0;
            int white = 0;
            for (int i = 0; i < width * height; i++)
            {
                uint p = frame[i] & 0x00FF_FFFFu;
                if (p == 0xFFFFFFu)
                {
                    white++;
                }
                else if (IsGrey(p))
                {
                    grey++;
                }
            }

            // The title bar's row: the first row from the top, inside the window's left edge,
            // that is dark blue. Program Manager's window starts at the same place at 800 x 600
            // and 1024 x 768 (its saved position, PROGMAN.INI), so the strip is found by looking.
            int titleRow = -1;
            for (int y = 0; y < height / 2 && titleRow < 0; y++)
            {
                if (IsTitleBlue(frame[y * width + 120] & 0x00FF_FFFFu))
                {
                    titleRow = y;
                }
            }
            Assert.That(titleRow, Is.GreaterThanOrEqualTo(0), "a dark blue title bar in the upper half at column 120");
            int strip = 0;
            int blue = 0;
            for (int y = titleRow + 2; y < titleRow + 10; y++)
            {
                for (int x = 100; x < 240; x++)
                {
                    strip++;
                    if (IsTitleBlue(frame[y * width + x] & 0x00FF_FFFFu))
                    {
                        blue++;
                    }
                }
            }
            int pixels = width * height;
            TestContext.Out.WriteLine("[cirrus] grey " + grey + ", white " + white + " of " + pixels
                + ", title row " + titleRow + ", title blue " + blue + " of " + strip);
            Assert.That(grey, Is.GreaterThanOrEqualTo(pixels / 3), "the desktop grey covers at least a third");
            Assert.That(white, Is.GreaterThanOrEqualTo(pixels / 20), "white covers at least a twentieth");
            Assert.That(blue, Is.GreaterThanOrEqualTo(strip * 9 / 10), "the active title colour fills the title strip");
        }

        // Windows starts with the mouse pointer in the middle of the screen, and this driver
        // has the chip draw it (the hardware cursor, SR12 bit 0): its position is the middle,
        // and its black outline is in the picture there, over the grey desktop. The 1024 x 768
        // mode is interlaced, so this also checks the cursor's Y in an interlaced picture.
        private static void AssertPointerInTheMiddle(CirrusGd5428 chip, int width, int height)
        {
            Assert.That(chip.CursorEnabled, Is.True, "the driver uses the chip's hardware cursor");
            Assert.That(chip.CursorX, Is.EqualTo(width / 2), "the pointer's X");
            Assert.That(chip.CursorY, Is.EqualTo(height / 2), "the pointer's Y");
            uint[] frame = chip.GetDisplayBuffer()!;
            int black = 0;
            for (int y = height / 2; y < height / 2 + 20; y++)
            {
                for (int x = width / 2; x < width / 2 + 12; x++)
                {
                    if ((frame[y * width + x] & 0x00FF_FFFFu) == 0)
                    {
                        black++;
                    }
                }
            }
            TestContext.Out.WriteLine("[cirrus] pointer: " + black + " black pixels at the middle");
            Assert.That(black, Is.GreaterThanOrEqualTo(20), "the pointer's black outline is drawn in the middle of the picture");
        }

        // A grey of the Windows desktop: red, green and blue equal and between A0h and D0h.
        private static bool IsGrey(uint p)
        {
            uint r = p >> 16;
            uint g = (p >> 8) & 0xFF;
            uint b = p & 0xFF;
            return r == g && g == b && r >= 0xA0 && r <= 0xD0;
        }

        // The active title bar's dark blue: no red or green to speak of, blue at least 60h.
        private static bool IsTitleBlue(uint p)
        {
            return (p >> 16) < 0x20 && ((p >> 8) & 0xFF) < 0x20 && (p & 0xFF) >= 0x60;
        }

        // The text of the row Setup highlights in one of its lists: among rows 3 to 22 of the
        // text screen, the one row whose character in ListColumn has a colour no other of those
        // rows has, or empty when there is not exactly one.
        private string Highlighted()
        {
            string[] rows = AmiCs4031Setup.ReadScreen(_machine).Split('\n');
            Span<byte> colours = stackalloc byte[25];
            for (int r = 3; r < 23; r++)
            {
                colours[r] = _machine.Bus.ReadMemory(0xB8000u + (uint)(r * 160 + ListColumn * 2 + 1));
            }
            int found = -1;
            for (int r = 3; r < 23; r++)
            {
                int same = 0;
                for (int k = 3; k < 23; k++)
                {
                    if (colours[k] == colours[r])
                    {
                        same++;
                    }
                }
                if (same == 1)
                {
                    if (found >= 0)
                    {
                        return string.Empty;
                    }
                    found = r;
                }
            }
            return found < 0 ? string.Empty : rows[found].Trim();
        }

        // Writes a step's text screen to the run's output.
        private static void Log(string step, string screen)
        {
            TestContext.Progress.WriteLine("── " + step + " ──\n" + screen);
        }
    }
}
