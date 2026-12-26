//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using System.IO;
using RetroCore.Abstractions.Paths;
using NUnit.Framework;

namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// Measures how much time passes INSIDE a compact Macintosh for each real second.
    /// </summary>
    /// <remarks>
    /// The Mac IIci measured 0.17x real time and feels slow; the 512K feels right. Both run the
    /// same CPU core and the same scheduler, so the difference has to be measured rather than
    /// argued about. This is the same measurement the IIci got: the guest's own 60 Hz tick counter
    /// at <c>$016A</c> against a stopwatch, plus the raw instruction rate, so the two machines can
    /// be compared on identical terms.
    /// </remarks>
    [TestFixture]
    public class MacCompactGuestTimeDiagTests
    {
        /// <summary>Low-memory Ticks: incremented 60 times per second of GUEST time.</summary>
        private const uint TicksAddress = 0x016A;

        /// <summary>Reads the guest's tick counter straight off the bus (24-bit machine, no MMU).</summary>
        /// <param name="machine">Machine to read.</param>
        /// <returns>The tick count.</returns>
        private static uint ReadTicks(MacClassicMachine machine)
        {
            uint v = 0;
            for (int b = 0; b < 4; b++) v = (v << 8) | machine.Bus.ReadMemory(TicksAddress + (uint)b);
            return v;
        }

        /// <summary>
        /// Reports guest seconds per real second, and the raw instruction rate.
        /// </summary>
        /// <param name="configId">Model to measure.</param>
        [TestCase("512")]
        [TestCase("Plus")]
        [Category("Diagnostic")]
        [Explicit("Boots a real ROM and times it; run by name on a quiet box.")]
        public void Report_HowMuchGuestTimePassesPerRealSecond(string configId)
        {
            string romsDir = RetroCorePaths.GetMachineRomsRoot("Macintosh");
            uint expected = MacRomLoader.GetExpectedChecksum(configId);
            if (!MacRomLoader.TryLoadRomByChecksum(romsDir, expected, out byte[] rom)) { Assert.Pass("No ROM."); return; }

            // The 128K and 512K ROMs only drive the emulated floppy chip, and their drive takes 400K
            // disks; the Plus boots its 800K System Tools disk through the patched-ROM driver.
            bool small = configId == "128" || configId == "512";
            MacClassicMachine machine = new MacClassicMachine(configId, small ? MacFloppyMode.EmulatedChip : MacFloppyMode.PatchedRom);
            if (!machine.LoadRom(rom)) { Assert.Pass("Bad ROM."); return; }
            machine.Reset();

            string home = RetroCorePaths.GetMachineHome("Macintosh");
            string image = Path.Combine(home, "Media", "Disks", small ? "System 1.1g (400K).img" : "SystemTools.img");
            if (File.Exists(image))
            {
                if (small)
                {
                    FileStream fs = new FileStream(image, FileMode.Open, FileAccess.Read, FileShare.Read);
                    Assert.That(machine.Storage.Mount("floppy", 0, fs, image, readOnly: true), Is.True, "the 400K disk must mount");
                }
                else
                {
                    machine.HostFloppyDriver.LoadFloppyImage(0, File.ReadAllBytes(image), readOnly: false);
                }
            }

            // The host engine's frame budget for THIS machine: its declared clock over 60 fps.
            int frameBudget = 7_833_600 / 60;

            for (int i = 0; i < 400; i++) machine.Run(130_560);
            TestContext.Out.WriteLine(configId + " booted, ticks = " + ReadTicks(machine));

            for (int sample = 0; sample < 3; sample++)
            {
                uint before = ReadTicks(machine);
                Stopwatch sw = Stopwatch.StartNew();
                long retired = 0;
                for (int frame = 0; frame < 120; frame++) retired += machine.Run(frameBudget);
                sw.Stop();
                uint after = ReadTicks(machine);

                double guestSeconds = (after - before) / 60.0;
                double realSeconds = sw.Elapsed.TotalSeconds;
                double ratio = realSeconds > 0.0 ? guestSeconds / realSeconds : 0.0;
                double perSecond = realSeconds > 0.0 ? retired / realSeconds : 0.0;
                TestContext.Out.WriteLine(configId + " sample " + sample + ": "
                    + guestSeconds.ToString("0.000") + "s guest in " + realSeconds.ToString("0.000") + "s real"
                    + "  ->  " + ratio.ToString("0.00") + "x real time"
                    + "   |  " + (perSecond / 1_000_000.0).ToString("0.00") + "M instr/sec");
            }
            Assert.Pass("Reported.");
        }
    }
}
