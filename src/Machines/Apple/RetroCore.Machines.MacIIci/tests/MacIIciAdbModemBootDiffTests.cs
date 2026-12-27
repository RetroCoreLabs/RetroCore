//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Chips.Apple.ADB;

namespace RetroCore.Machines.MacIIci.Tests
{
    /// <summary>
    /// Boot-diff between the two interchangeable ADB-modem implementations — the hand-written
    /// HLE (<see cref="AppleADBModem"/>) and the real PIC1654S firmware
    /// (<see cref="AppleADBModemPic"/>). Boots one machine of EACH kind against the real Mac
    /// IIci ROM and compares how far the ADB-init handshake progresses (whether VIA1 ACR ever
    /// reaches 0x0C and whether the ROM enters the ADB shift-register routine at ROM+0xA67C).
    /// </summary>
    /// <remarks>
    /// This is the unit-test home of the HLE-vs-LLE comparison — the two implementations are
    /// NEVER compared at live machine runtime. Skipped when the real ROM or the (Apple
    /// copyright, gitignored) <c>342s0440-b.bin</c> firmware is absent.
    /// </remarks>
    [TestFixture]
    [Explicit("Boots the real IIci ROM twice (HLE + PIC firmware) for millions of instructions; run explicitly when iterating the ADB boot path.")]
    public class MacIIciAdbModemBootDiffTests
    {
        // Same known-good ROM directory the boot-exploration fixture uses.
        private static readonly string RomRoot = RetroCore.Abstractions.Paths.RetroCorePaths.GetMachineHome(typeof(MacIIciMachine));

        // VIA1 ACR register (reg 11) bus address — same constant the ACR-capture test reads.
        private const uint Via1AcrAddr = 0x50F01600u;

        // Boot landmark: Boot_AttemptBoot lands at ROM offset 0x002FC.
        private const uint BootAttemptOffset = 0x002FCu;

        // Per-variant instruction budget. ADB init (ACR=0x0C at ROM+0xA67C) is early POST,
        // so a few million instructions is enough to observe whether it happens.
        private const long MaxSteps = 10_000_000L;

        /// <summary>
        /// Boot the IIci with the HLE modem and again with the firmware-backed PIC modem, and
        /// dump a side-by-side comparison of the ADB-init progress for each.
        /// </summary>
        [Test]
        [Timeout(900_000)]
        public void BootDiff_Hle_Vs_PicFirmware_AdbInitProgress()
        {
            if (!RomAvailable())
            {
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");
            }

            byte[]? firmware = LoadAdbFirmwareOrNull();
            if (firmware == null)
            {
                Assert.Ignore("ADB-modem firmware 342s0440-b.bin not found in any known local path — skipping boot-diff.");
            }

            CaptureResult hle = RunCapture(new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.Hle,
            }, "HLE (AppleADBModem)");

            CaptureResult pic = RunCapture(new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.PicFirmware,
                AdbPicFirmware = firmware,
            }, "PIC firmware (AppleADBModemPic)");

            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== ADB-init boot-diff (HLE vs PIC firmware) ===");
            TestContext.Out.WriteLine(Format(hle));
            TestContext.Out.WriteLine(Format(pic));
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine(
                "Interpretation: ACR reaching 0x0C and ADB-region hits > 0 mean the ROM's ADB " +
                "init completed the shift-register handshake. If the PIC variant gets further " +
                "than the HLE, the HLE's modem handshake is the boot blocker.");

            // Both variants must at least construct and run without throwing; the dumped
            // comparison is the real deliverable.
            Assert.Pass("Boot-diff captured.");
        }

        /// <summary>
        /// Run one machine to the instruction budget (or Boot_AttemptBoot), recording how far
        /// the ADB init progressed.
        /// </summary>
        /// <param name="config">
        /// Machine configuration (selects the ADB-modem variant).
        /// </param>
        /// <param name="label">
        /// Human-readable label for the variant.
        /// </param>
        /// <returns>
        /// The captured ADB-init progress metrics.
        /// </returns>
        private static CaptureResult RunCapture(MacIIciMachineConfig config, string label)
        {
            MacIIciMachine machine = new MacIIciMachine(config);
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True,
                $"[{label}] loader must locate the IIci ROM under {RomRoot}\\ROMs.");
            machine.Reset();

            CaptureResult result = new CaptureResult { Label = label };
            byte prevAcr = machine.Bus.ReadMemory(Via1AcrAddr);
            result.FinalAcr = prevAcr;

            long step = 0;
            while (step < MaxSteps)
            {
                uint off = (machine.Cpu68030.State.PC - 0x40000000u) & 0x7FFFFu;
                if (off == BootAttemptOffset)
                {
                    result.ReachedBootAttempt = true;
                    break;
                }
                // ADB shift-register routine window [0xA600,0xA700) — ROM+0xA67C writes ACR=0x0C.
                if (off >= 0x0A600u && off < 0x0A700u)
                {
                    result.AdbRegionHits++;
                    if (off > result.AdbMaxOffset)
                    {
                        result.AdbMaxOffset = off;
                    }
                }

                byte curAcr = machine.Bus.ReadMemory(Via1AcrAddr);
                if (curAcr != prevAcr)
                {
                    result.AcrChanges++;
                    prevAcr = curAcr;
                    if (curAcr == 0x0Cu)
                    {
                        result.AcrReached0C = true;
                    }
                }
                result.FinalAcr = curAcr;

                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0)
                {
                    break;
                }
                step++;
            }

            result.Steps = step;
            result.FinalPcOffset = (machine.Cpu68030.State.PC - 0x40000000u) & 0x7FFFFu;
            return result;
        }

        private static string Format(CaptureResult r)
        {
            return $"  {r.Label,-34}: finalACR=0x{r.FinalAcr:X2} ACR->0x0C={r.AcrReached0C} " +
                   $"ACRchanges={r.AcrChanges} ADBhits={r.AdbRegionHits} ADBmaxOff=0x{r.AdbMaxOffset:X5} " +
                   $"reachedBootAttempt={r.ReachedBootAttempt} finalPC=ROM+0x{r.FinalPcOffset:X5} steps={r.Steps:N0}";
        }

        private static bool RomAvailable()
        {
            try
            {
                string romsDir = Path.Combine(RomRoot, "ROMs");
                return Directory.Exists(romsDir) && Directory.GetFiles(romsDir).Length > 0;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Locate the (Apple copyright, gitignored) 342S0440-B firmware image in a known local
        /// path, or return null so the test can <c>Assert.Ignore</c>.
        /// </summary>
        /// <returns>
        /// The raw firmware bytes, or null if not found.
        /// </returns>
        private static byte[]? LoadAdbFirmwareOrNull()
        {
            string[] candidates =
            {
                @"C:\Users\ronny\Downloads\adb\342s0440-b.bin",
                @"C:\Users\ronny\Downloads\342s0440-b.bin",
                Path.Combine(AppContext.BaseDirectory, "342s0440-b.bin"),
                Path.Combine(AppContext.BaseDirectory, "Firmware", "342s0440-b.bin"),
                // The Chips.Apple test harness keeps a local copy here.
                Path.Combine(RetroCore.Testing.RepoFolders.Package("RetroCore.Chips.Apple"), "tests", "Harness", "Firmware", "342s0440-b.bin"),
            };
            for (int i = 0; i < candidates.Length; i++)
            {
                if (File.Exists(candidates[i]))
                {
                    return File.ReadAllBytes(candidates[i]);
                }
            }
            return null;
        }

        /// <summary>
        /// ADB-init progress metrics captured for one ADB-modem variant during a bounded boot.
        /// </summary>
        private sealed class CaptureResult
        {
            /// <summary>Human-readable variant label.</summary>
            public string Label = string.Empty;

            /// <summary>Last VIA1 ACR value observed.</summary>
            public byte FinalAcr;

            /// <summary>True if ACR ever became 0x0C (ADB shift-register mode configured).</summary>
            public bool AcrReached0C;

            /// <summary>Number of distinct ACR value changes observed.</summary>
            public int AcrChanges;

            /// <summary>Instructions executed inside the ADB-SR routine window [0xA600,0xA700).</summary>
            public long AdbRegionHits;

            /// <summary>Highest ROM offset reached inside that window.</summary>
            public uint AdbMaxOffset;

            /// <summary>True if the boot reached Boot_AttemptBoot (ROM+0x002FC).</summary>
            public bool ReachedBootAttempt;

            /// <summary>Final ROM-offset PC at the end of the run.</summary>
            public uint FinalPcOffset;

            /// <summary>Instructions executed.</summary>
            public long Steps;
        }
    }
}
