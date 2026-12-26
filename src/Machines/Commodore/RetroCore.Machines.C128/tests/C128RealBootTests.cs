//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;

using NUnit.Framework;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// Boots the C128 through the EXACT path the shipping app uses — the parameterless
    /// constructor plus <c>RomManager</c> resolution from the media root — and asserts it
    /// actually executes ROM code and renders. This closes a real coverage gap: every other
    /// C128 test either hand-feeds ROM bytes into the 6-arg constructor or relies on the
    /// KERNAL <c>LOAD</c> trap (which needs no ROM), so none of them proves the machine boots
    /// the way <c>machine.create c128</c> does. A missing ROM folder left the reset vector
    /// reading <c>0</c> — <c>PC=0</c>, black screen — while every green test kept insisting
    /// "C128 boots", because they bypassed ROM loading entirely.
    /// </summary>
    /// <remarks>
    /// The production path resolves ROMs from <c>&lt;RetroCorePaths root&gt;\Machines\C128\ROMs</c>.
    /// These tests give RetroCorePaths a temp media root (<c>RetroCorePaths.UseFoldersUntilDisposed</c>) staged with the repo's own
    /// C128 ROMs, so they are deterministic and CI-safe (the repo always carries the images).
    /// If the repo ROMs cannot be located the boot test is Ignored rather than failing.
    /// </remarks>
    [TestFixture]
    public sealed class C128RealBootTests
    {
        // The six ROM images the C128 [MachineRom] slots name, with the exact filenames the
        // production resolver expects. All live in the repo under Emulated.Machines\ROMS\C128Roms.
        private static readonly string[] s_romFiles =
        {
            "basic-4000-lo-part.bin",
            "basic-8000-hi-part.bin",
            "kernal.bin",
            "characters.bin",
            "c128_c64part.kernal.bin",
            "z80bios.bin",
        };

        /// <summary>
        /// The real app path: parameterless ctor → RomManager resolves the ROMs from the media
        /// root → the 8502 boots the KERNAL. Asserts a non-zero PC (the CPU is executing ROM,
        /// not sitting on a zeroed reset vector) and a non-black VIC framebuffer (it renders).
        /// </summary>
        [Test]
        public void ParameterlessCtor_ResolvesRomsFromMediaRoot_Boots_PcNonZero_AndRenders()
        {
            string? repoRoms = FindRepoRomDir();
            if (repoRoms == null)
            {
                Assert.Ignore("Repo C128 ROMs (Emulated.Machines/ROMS/C128Roms/kernal.bin) not found — skipping the real-boot test.");
                return;
            }

            string tempRoot = StageMediaRoot(repoRoms);
            RetroCorePaths.FoldersScope previousRoot = RetroCorePaths.UseFoldersUntilDisposed(tempRoot, tempRoot);
            try
            {

                // Build EXACTLY as machine.create does: the parameterless ctor, which runs the
                // RomManager media-root resolution these tests are here to cover.
                C128Machine c128 = new C128Machine();

                c128.Run(1);                            // consume the RESET
                for (int i = 0; i < 40 && c128.ProgramCounter == 0; i++)
                {
                    c128.Run(200_000);                  // let the KERNAL boot to its ready loop
                }
                // Run a little more unconditionally so the VIC has painted a frame with content.
                for (int i = 0; i < 10; i++)
                {
                    c128.Run(200_000);
                }

                Assert.That(c128.ProgramCounter, Is.Not.EqualTo(0),
                    "8502 PC is 0 after booting — the ROMs did not load (reset vector read 0). The parameterless ctor / RomManager media-root resolution is broken, or the ROM filenames/sizes drifted from the [MachineRom] slots.");

                int nonBlack = CountNonBlackPixels(((IGraphicsMachine)c128).Display);
                Assert.That(nonBlack, Is.GreaterThan(0),
                    "The VIC framebuffer is entirely black after boot — the machine executes but renders nothing (a real user sees a black window).");
            }
            finally
            {
                previousRoot.Dispose();
                TryDelete(tempRoot);
            }
        }

        /// <summary>
        /// Negative control: with the media root pointed at an EMPTY folder (no ROMs), the exact
        /// same production path must NOT boot — the 8502 sits at PC=0 on the zeroed reset vector.
        /// This proves the boot test above actually distinguishes "ROMs loaded" from "ROMs missing"
        /// (the failure mode that shipped a black screen while other tests stayed green).
        /// </summary>
        [Test]
        public void ParameterlessCtor_NoRoms_DoesNotBoot_PcStaysZero()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "rc-c128-noroms-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(tempRoot, "Machines", "C128", "ROMs")); // exists but empty
            RetroCorePaths.FoldersScope previousRoot = RetroCorePaths.UseFoldersUntilDisposed(tempRoot, tempRoot);
            try
            {

                C128Machine c128 = new C128Machine();   // inert ROM placeholders — nothing to execute
                c128.Run(1);
                for (int i = 0; i < 10; i++)
                {
                    c128.Run(200_000);
                }

                Assert.That(c128.ProgramCounter, Is.EqualTo(0),
                    "Expected PC=0 with no ROMs (zeroed reset vector). If this fails, the placeholder/boot behaviour changed and the positive test's assumption needs revisiting.");
            }
            finally
            {
                previousRoot.Dispose();
                TryDelete(tempRoot);
            }
        }

        /// <summary>
        /// <c>--column=80</c> selects the VDC 80-column console — it must clear MMU <c>$D505</c> bit 7
        /// (the 40/80 DISPLAY key); <c>--column=40</c> sets it (the VIC-IIe 40-column default). This is
        /// the lever that makes CP/M drive the VDC 80-column screen instead of the 40-column VIC.
        /// </summary>
        [Test]
        public void ConfigureFromArgs_Column_SetsThe40Or80DisplayKey()
        {
            C128Machine c128 = new C128Machine();

            c128.ConfigureFromArgs(new[] { "--column=80" });
            Assert.That(c128.Peek(0xD505) & 0x80, Is.EqualTo(0),
                "--column=80 must clear $D505 bit 7 (80-column VDC console).");

            c128.ConfigureFromArgs(new[] { "--column=40" });
            Assert.That(c128.Peek(0xD505) & 0x80, Is.EqualTo(0x80),
                "--column=40 must set $D505 bit 7 (40-column VIC console).");
        }

        /// <summary>An unknown <c>--column</c> value is a parse error the runner should surface.</summary>
        [Test]
        public void ConfigureFromArgs_UnknownColumnValue_Throws()
        {
            C128Machine c128 = new C128Machine();
            Assert.That(() => c128.ConfigureFromArgs(new[] { "--column=60" }), Throws.ArgumentException);
        }

        // ── helpers ──

        /// <summary>Walks up from the test bin dir to the repo's C128 ROM folder, or null if absent.</summary>
        /// <returns>The absolute path of <c>Emulated.Machines\ROMS\C128Roms</c>, or <c>null</c>.</returns>
        private static string? FindRepoRomDir()
        {
            string? dir = TestContext.CurrentContext.TestDirectory;
            while (dir != null)
            {
                string candidate = Path.Combine(dir, "Emulated.Machines", "ROMS", "C128Roms");
                if (File.Exists(Path.Combine(candidate, "kernal.bin")))
                {
                    return candidate;
                }
                dir = Directory.GetParent(dir)?.FullName;
            }
            return null;
        }

        /// <summary>Stages a temp media root <c>&lt;temp&gt;\Machines\C128\ROMs</c> with the repo ROMs copied in.</summary>
        /// <param name="repoRoms">The repo ROM source folder.</param>
        /// <returns>The temp media root to give RetroCorePaths.</returns>
        private static string StageMediaRoot(string repoRoms)
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "rc-c128-boot-" + Guid.NewGuid().ToString("N"));
            string romsDst = Path.Combine(tempRoot, "Machines", "C128", "ROMs");
            Directory.CreateDirectory(romsDst);
            for (int i = 0; i < s_romFiles.Length; i++)
            {
                string source = Path.Combine(repoRoms, s_romFiles[i]);
                if (File.Exists(source))
                {
                    File.Copy(source, Path.Combine(romsDst, s_romFiles[i]), overwrite: true);
                }
            }
            return tempRoot;
        }

        /// <summary>Counts pixels whose RGB is non-zero in a display chip's rendered framebuffer.</summary>
        /// <param name="display">The display chip to sample.</param>
        /// <returns>The count of non-black pixels (0 when the buffer is null / all black).</returns>
        private static int CountNonBlackPixels(IDisplayChip display)
        {
            uint[]? buffer = display.GetDisplayBuffer();
            if (buffer == null)
            {
                return 0;
            }
            int nonBlack = 0;
            for (int i = 0; i < buffer.Length; i++)
            {
                if ((buffer[i] & 0x00FFFFFF) != 0)
                {
                    nonBlack++;
                }
            }
            return nonBlack;
        }

        /// <summary>Best-effort recursive delete of a temp folder (ignores I/O errors on cleanup).</summary>
        /// <param name="path">The folder to remove.</param>
        private static void TryDelete(string path)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, recursive: true);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
