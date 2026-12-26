//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Paths;
using NUnit.Framework;

namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// Finds where the 128K and 512K stop, by comparing them against the Plus that works.
    /// </summary>
    /// <remarks>
    /// All three run the SAME Mac Plus ROM, so any difference in where they end up is caused by
    /// the machine around it, not by the code being executed. The Plus boots; the other two show
    /// a frozen pattern. That makes the Plus a control, and the question a narrow one: at what
    /// address do they diverge, and what is different about the machine at that address.
    /// </remarks>
    [TestFixture]
    public class Mac128PortRegressionDiagTests
    {
        /// <summary>
        /// Reports where each model's PC settles, and how tight the loop is.
        /// </summary>
        [Test]
        [Category("Diagnostic")]
        [Explicit("Port-regression report; run by name.")]
        public void Report_WhereEachModelEndsUp()
        {
            string[] models = { "Plus", "512", "128" };

            for (int m = 0; m < models.Length; m++)
            {
                string model = models[m];
                try
                {
                    // The 128K and 512K have the chip path only; this diagnostic runs the ROM alone.
                    MacClassicMachine machine = new MacClassicMachine(model, MacFloppyMode.EmulatedChip);

                    // WITHOUT THIS the machine runs with no ROM at all and every model marches
                    // through zeroed RAM four bytes at a time (0x0000 decodes as ORI.B). The first
                    // run of this diagnostic did exactly that and reported three "identical"
                    // results that measured nothing but my own omission.
                    string romsDir = RetroCorePaths.GetMachineRomsRoot("Macintosh");
                    uint expected = MacRomLoader.GetExpectedChecksum(model);
                    if (!MacRomLoader.TryLoadRomByChecksum(romsDir, expected, out byte[] rom))
                    {
                        TestContext.Out.WriteLine(model + ": NO ROM found in " + romsDir
                            + " for checksum 0x" + expected.ToString("X8") + " — skipped.");
                        continue;
                    }
                    Assert.That(machine.LoadRom(rom), Is.True, model + ": ROM must install");
                    machine.Reset();

                    // Run a while so each machine reaches whatever state it settles into.
                    for (int i = 0; i < 600; i++)
                    {
                        machine.Run(130_560);
                    }

                    // Sample the PC repeatedly. A tight loop shows up as a handful of distinct
                    // addresses; healthy progress shows up as many.
                    Dictionary<uint, int> seen = new Dictionary<uint, int>();
                    uint lowest = uint.MaxValue;
                    uint highest = 0;
                    for (int i = 0; i < 4000; i++)
                    {
                        machine.Run(1);
                        uint pc = machine.Cpu68000.State.PC;
                        if (pc < lowest) lowest = pc;
                        if (pc > highest) highest = pc;
                        seen.TryGetValue(pc, out int n);
                        seen[pc] = n + 1;
                    }

                    // The busiest few addresses describe the loop.
                    string busiest = string.Empty;
                    for (int pass = 0; pass < 6; pass++)
                    {
                        uint bestPc = 0;
                        int bestCount = 0;
                        foreach (KeyValuePair<uint, int> kv in seen)
                        {
                            if (kv.Value > bestCount) { bestCount = kv.Value; bestPc = kv.Key; }
                        }
                        if (bestCount == 0) break;
                        busiest += "$" + bestPc.ToString("X6") + "(" + bestCount + ")  ";
                        seen[bestPc] = 0;
                    }

                    TestContext.Out.WriteLine(model.PadRight(5)
                        + " ram=" + (machine.RamBytes / 1024) + "KB"
                        + "  distinctPCs=" + seen.Count
                        + "  range=$" + lowest.ToString("X6") + "..$" + highest.ToString("X6"));
                    TestContext.Out.WriteLine("      busiest: " + busiest);
                }
                catch (Exception ex)
                {
                    TestContext.Out.WriteLine(model + " THREW " + ex.GetType().Name + ": " + ex.Message);
                }
            }

            Assert.Pass("Reported.");
        }

        /// <summary>
        /// Which floppy images actually boot which models to the Finder desktop?
        /// </summary>
        /// <remarks>
        /// The UI starts these machines with NO disk, because mount-on-start reads
        /// config.Storage.Disks from the machine's config.json and no config.json exists for the
        /// Macintosh folder. Before writing one, this establishes which image each model can
        /// actually boot — the 128K and 512K have single-sided 400K drives, so an 800K image is
        /// not a candidate for them, and one shared config cannot suit all four models.
        /// </remarks>
        [Test]
        [Category("Diagnostic")]
        [Explicit("Disk/model boot matrix; run by name.")]
        public void Report_WhichDisksBootWhichModels()
        {
            string home = RetroCorePaths.GetMachineHome("Macintosh");
            string disksDir = System.IO.Path.Combine(home, "Media", "Disks");
            if (!System.IO.Directory.Exists(disksDir))
            {
                TestContext.Out.WriteLine("No Disks folder at " + disksDir);
                Assert.Pass("No disks.");
                return;
            }

            string[] images = System.IO.Directory.GetFiles(disksDir);
            string[] models = { "Plus", "SE", "512", "128" };

            for (int d = 0; d < images.Length; d++)
            {
                string image = images[d];
                string ext = System.IO.Path.GetExtension(image).ToLowerInvariant();
                if (ext != ".img" && ext != ".dsk" && ext != ".image") continue;
                byte[] disk = System.IO.File.ReadAllBytes(image);

                string line = System.IO.Path.GetFileName(image).PadRight(30)
                    + (disk.Length / 1024) + "K  ";

                for (int m = 0; m < models.Length; m++)
                {
                    string model = models[m];
                    string romsDir = RetroCorePaths.GetMachineRomsRoot("Macintosh");
                    if (!MacRomLoader.TryLoadRomByChecksum(romsDir, MacRomLoader.GetExpectedChecksum(model), out byte[] rom))
                    {
                        line += model + "=noROM  ";
                        continue;
                    }

                    if (model == "128" || model == "512")
                    {
                        line += model + "=chip-only  ";    // the 64 KB ROM has no driver the patch knows
                        continue;
                    }
                    MacClassicMachine machine = new MacClassicMachine(model, MacFloppyMode.PatchedRom);
                    machine.LoadRom(rom);
                    machine.Reset();
                    machine.HostFloppyDriver.LoadFloppyImage(0, disk, readOnly: false);

                    bool desktop = false;
                    for (long step = 0; step < 120_000_000L && !desktop; step += 2_000_000L)
                    {
                        for (long i = 0; i < 2_000_000L; i++) machine.Run(1);
                        if (IsFinderDesktopLocal(machine.Video.GetDisplayBuffer())) desktop = true;
                    }
                    line += model + "=" + (desktop ? "FINDER" : "no") + "  ";
                }

                TestContext.Out.WriteLine(line);
            }

            Assert.Pass("Reported.");
        }

        /// <summary>Finds a bootable System floppy image under the machine's Disks folder.</summary>
        /// <returns>Path to the image, or null when none is present.</returns>
        private static string? FindSystemFloppy()
        {
            string home = RetroCorePaths.GetMachineHome("Macintosh");
            string[] dirs =
            {
                System.IO.Path.Combine(home, "Media", "Disks"),
                System.IO.Path.Combine(home, "Disks"),
                home
            };
            for (int i = 0; i < dirs.Length; i++)
            {
                if (!System.IO.Directory.Exists(dirs[i])) continue;
                string[] files = System.IO.Directory.GetFiles(dirs[i]);
                for (int f = 0; f < files.Length; f++)
                {
                    string ext = System.IO.Path.GetExtension(files[f]).ToLowerInvariant();
                    if (ext != ".dsk" && ext != ".img" && ext != ".image") continue;
                    long len = new System.IO.FileInfo(files[f]).Length;
                    if (len == 800 * 1024 || len == 400 * 1024) return files[f];
                }
            }
            return null;
        }

        /// <summary>Is this frame the Finder desktop - a white menu bar over the grey desktop?</summary>
        /// <param name="fb">Framebuffer to inspect.</param>
        /// <returns>True when the frame looks like the Finder desktop.</returns>
        /// <remarks>
        /// Copied VERBATIM from MacClassicBootTests.IsFinderDesktop, which is the trusted oracle
        /// for the Plus boot test. My own first version was far looser - it checked one top ROW
        /// rather than the 18-row menu bar, and sampled the body every third pixel - and it
        /// reported the Plus reaching the desktop at 20M instructions when the trusted test
        /// documents roughly 180M. A detector that fires early is not a faster boot, it is a
        /// broken detector, and it would have had me report three passes that were not.
        /// </remarks>
        private static bool IsFinderDesktopLocal(uint[]? fb)
        {
            const int W = 512;
            const int H = 342;
            if (fb == null || fb.Length < W * H) return false;

            uint a = fb[0];
            uint b = a;
            for (int i = 0; i < fb.Length; i += 37)
            {
                if (fb[i] != a) { b = fb[i]; break; }
            }
            uint white = Luma(a) >= Luma(b) ? a : b;

            int topRows = 18;
            int topWhite = 0;
            for (int y = 0; y < topRows; y++)
                for (int x = 0; x < W; x++)
                    if (fb[y * W + x] == white) topWhite++;
            double topRatio = (double)topWhite / (topRows * W);

            int bodyWhite = 0;
            int bodyTotal = 0;
            for (int y = 24; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    bodyTotal++;
                    if (fb[y * W + x] == white) bodyWhite++;
                }
            double bodyRatio = (double)bodyWhite / bodyTotal;

            return topRatio > 0.85 && topRatio < 0.999 && bodyRatio > 0.30 && bodyRatio < 0.75;
        }

        /// <summary>Rough luminance of an ARGB pixel, for white/black discrimination.</summary>
        /// <param name="argb">The pixel.</param>
        /// <returns>Sum of the three channels.</returns>
        private static int Luma(uint argb)
        {
            int r = (int)((argb >> 16) & 0xFF);
            int g = (int)((argb >> 8) & 0xFF);
            int bl = (int)(argb & 0xFF);
            return r + g + bl;
        }

    }
}
