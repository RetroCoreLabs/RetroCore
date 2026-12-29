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
using System.Text;
using RetroCore.Abstractions.Paths;
using NUnit.Framework;
using RetroCore.Chips.Cirrus;
using RetroCore.Media.DiskFiles;
using RetroCore.Testing;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Run by name: Duke Nukem 3D shareware 1.3D in its VESA screen mode, on the 486 CS4031 board with the Cirrus GD5428 card (BIOS 1.41)
    /// as the screen, at 640 x 480 in 256 colours.
    /// </summary>
    /// <remarks>
    /// <para>The game's files (the shareware zip as the Internet Archive item 3dduke13SW keeps
    /// it, emulator.zip, in the PC/AT folder Downloads/internetarchive/3dduke13SW) are copied to
    /// C:\DUKE3D on a copy of the MS-DOS 6.22 disk, with DUKE3D.CFG set to its VESA screen mode
    /// (ScreenMode 1) at 640 x 480 and no sound.</para>
    /// <para>Quake shareware 1.01 was tried first and does not count: it lists only its own VGA
    /// modes on this card (measured 2026-11-19), since it takes VESA modes only from a VBE 2.0
    /// BIOS (its published source, vid_ext.c, "not VESA 2.0 or greater").</para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class PcAtDuke3dVesaTests
    {
        // ── Fields ──

        private PcAt486Cs4031Machine _machine = null!;

        // ── Constants ──

        // The folder under docs/images for the docs page's pictures.
        private const string DocsFolder = "duke-nukem-3d-shareware";

        // ── Properties ──

        /// <summary>
        /// Gets the folder the frames of a run go to: under <c>Screenshots</c> in the PC/AT machine
        /// folder, where they survive the run.
        /// </summary>
        public static string OutputFolder => Path.Combine(OsTestReport.FolderFor(typeof(PcAt386Machine)), "Screenshots", "duke3d-vesa");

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
        /// Duke Nukem 3D in its VESA mode at 640 x 480: the card is in the BIOS's 640 x 480
        /// 256-colour mode and the game's pictures move.
        /// </summary>
        [Test]
        [Explicit("OS run of minutes; needs unittest-msdos-6.22-ami486.img and Downloads/internetarchive/3dduke13SW/emulator.zip in the PC/AT folders")]
        public void Duke3dShareware_RunsInTheVesaMode640x480_OfTheCirrusBios()
        {
            string disk = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks", "unittest-msdos-6.22-ami486.img");
            string zip = Path.Combine(RetroCorePaths.GetMachineHome(typeof(PcAt386Machine)), "Downloads", "internetarchive", "3dduke13SW", "emulator.zip");
            Assert.That(File.Exists(disk), Is.True, "missing " + disk);
            Assert.That(File.Exists(zip), Is.True, "missing " + zip);

            string folder = OutputFolder;
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
            Directory.CreateDirectory(folder);

            string copy = Path.Combine(Path.GetTempPath(), "retrocore-duke3d-" + Guid.NewGuid().ToString("N") + ".img");
            try
            {
                DiskImageFiles.CopyWithFiles(disk, copy, 0, GameFiles(zip));
                File.SetAttributes(copy, FileAttributes.Normal);

                _machine = AmiCs4031Setup.PreparedBoard("1.44", disk);
                _machine.ConfigureFromArgs(new[] { "--isa5=gd5428" });
                Assert.That(_machine.CardSetupProblems(), Is.Empty);
                CirrusGd5428 chip = _machine.CirrusChip!;
                Assert.That(_machine.Video, Is.SameAs(chip), "the Cirrus chip is the screen");
                GuestDesktopDriver keys = new GuestDesktopDriver(_machine, folder, null);

                Assert.That(_machine.MountHardDiskFile(0, copy), Is.True);
                _machine.Reset();
                string screen = AmiCs4031Setup.RunUntil(_machine, "C:\\>", 400);
                Assert.That(screen, Does.Contain("C:\\>"), "DOS prompt. Screen:\n" + screen);

                keys.Type("cd \\duke3d\r");
                // Every INT 10h with AH = 4Fh (the VESA functions) the game or its DOS extender
                // makes, counted by function (AL), in real and protected mode: tells whether
                // the game changes its 64 KB window through the BIOS (function 05h) or not.
                int[] vesaCalls = new int[256];
                int vesaFromProtectedMode = 0;
                _machine.Cpu80x86.OnSoftwareInterrupt = vector =>
                {
                    if (vector == 0x10)
                    {
                        RetroCore.CPU.Intelx86.CpuState8086 st = _machine.Cpu80x86.Registers.State;
                        if ((st.AX >> 8) == 0x4F)
                        {
                            vesaCalls[st.AX & 0xFF]++;
                            if ((st.CR0 & 1) != 0)
                            {
                                vesaFromProtectedMode++;
                            }
                        }
                    }
                    return false;
                };
                keys.Type("duke3d\r");
                // The game sets the BIOS's VESA mode 640 x 480 in 256 colours, shows its title
                // picture, and then plays its first demo (measured 2026-11-19: the mode after
                // 280 to 450 million instructions, the demo from about 1100 million to past 1300 million,
                // then the 3D Realms picture as the demos start over).
                int toVesa = 0;
                while (toVesa < 1500 && !(chip.Capabilities.Width == 640 && chip.Capabilities.Height == 480 && chip.Capabilities.ColorDepth == 8))
                {
                    _machine.Run(10_000_000);
                    chip.GetDisplayBuffer();
                    toVesa += 10;
                }
                TestContext.Progress.WriteLine("VESA mode after " + toVesa + " M: " + chip.Capabilities.VideoMode);
                keys.Shot("vesa-mode");
                Assert.That(chip.Capabilities.Width, Is.EqualTo(640), "the picture's width in the game's VESA mode");
                Assert.That(chip.Capabilities.Height, Is.EqualTo(480), "the picture's height");
                Assert.That(chip.Capabilities.ColorDepth, Is.EqualTo(8), "256 colours");

                _machine.Run(150_000_000);
                keys.Shot("title");
                GuestDesktopDriver.DocsPicture(_machine, DocsFolder, "01-title-640x480");

                // The demo: eight frames 25 million instructions apart, each different from the
                // one before, so the game draws on in the mode.
                for (int i = 0; i < 6; i++)
                {
                    _machine.Run(100_000_000);
                }
                const int Frames = 8;
                ulong previous = 0;
                int different = 0;
                for (int i = 0; i < Frames; i++)
                {
                    _machine.Run(25_000_000);
                    ulong hash = HashFrame(chip);
                    if (i > 0 && hash != previous)
                    {
                        different++;
                    }
                    previous = hash;
                    keys.Shot("demo-" + i);
                    if (i == 0)
                    {
                        RetroCore.Machines.Sun4m.Tests.FrameProof.AssertShowsSomething(chip, "duke3d-vesa-640x480-demo", 0.50);
                        GuestDesktopDriver.DocsPicture(_machine, DocsFolder, "02-demo-640x480");
                    }
                }
                System.Text.StringBuilder calls = new System.Text.StringBuilder();
                for (int f = 0; f < 256; f++)
                {
                    if (vesaCalls[f] != 0)
                    {
                        calls.Append(" 4F").Append(f.ToString("X2")).Append("h x ").Append(vesaCalls[f]);
                    }
                }
                TestContext.Progress.WriteLine("INT 10h VESA calls:" + calls + "; from protected mode: " + vesaFromProtectedMode);
                Assert.That(chip.Capabilities.Width, Is.EqualTo(640), "still 640 wide in the demo");
                // Measured 2026-11-19: 993 window moves (4F05h), all through INT 10h in real mode.
                Assert.That(vesaCalls[0x02], Is.EqualTo(1), "the mode is set through the BIOS (4F02h)");
                Assert.That(vesaCalls[0x05], Is.GreaterThan(100), "the 64 KB window is moved through the BIOS (4F05h)");
                Assert.That(different, Is.EqualTo(Frames - 1), "every demo frame differs from the one before");
            }
            finally
            {
                _machine?.UnmountHardDisk(0);
                try { File.Delete(copy); } catch (IOException) { }
            }
        }

        // ── Private methods ──

        // A 64-bit FNV-1a hash of the picture, to tell two frames apart.
        private static ulong HashFrame(CirrusGd5428 chip)
        {
            uint[] frame = chip.GetDisplayBuffer()!;
            int count = chip.Capabilities.Width * chip.Capabilities.Height;
            ulong hash = 14695981039346656037UL;
            for (int i = 0; i < count; i++)
            {
                hash = (hash ^ frame[i]) * 1099511628211UL;
            }
            return hash;
        }

        // The game's files under C:\DUKE3D, with DUKE3D.CFG set to the VESA screen mode at
        // 640 x 480.
        private static List<DiskImageFileToAdd> GameFiles(string zip)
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
                if (string.Equals(entry.Name, "DUKE3D.CFG", StringComparison.OrdinalIgnoreCase))
                {
                    string config = Encoding.ASCII.GetString(content)
                        .Replace("ScreenMode = 2", "ScreenMode = 1")
                        .Replace("ScreenWidth = 320", "ScreenWidth = 640")
                        .Replace("ScreenHeight = 200", "ScreenHeight = 480")
                        // No sound and no music: device 13 is "none" in the game's sound list
                        // (the shareware's default, 0, is a Sound Blaster with its FM chip).
                        .Replace("FXDevice = 0", "FXDevice = 13")
                        .Replace("MusicDevice = 0", "MusicDevice = 13");
                    content = Encoding.ASCII.GetBytes(config);
                }
                files.Add(new DiskImageFileToAdd("\\DUKE3D\\" + entry.Name, content));
            }
            return files;
        }
    }
}
