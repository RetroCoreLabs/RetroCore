//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace RetroCore.CPU.PIC16C5x.Tests
{
    /// <summary>
    /// Optional smoke test that runs the real Apple 342S0440-B ADB-transceiver firmware
    /// (a 1 KB PIC1654S program, CRC cffb33eb) for a few thousand instructions to confirm
    /// the core executes it without locking up.
    /// </summary>
    /// <remarks>
    /// The firmware ROM is NOT in this repository (it lives in the Mac IIci romset). The
    /// test looks for <c>342s0440-b.bin</c> in a small set of conventional locations and
    /// in the <c>PIC1654S_ROM</c> environment variable; when it is not found the test
    /// is skipped via <see cref="Assert.Ignore(string)"/> — the ROM is never fabricated.
    /// </remarks>
    [TestFixture]
    public class Pic16C5xFirmwareSmokeTests
    {
        private const string RomFileName = "342s0440-b.bin";
        private const int FirmwareWordCount = 512; // 1 KB of 12-bit words stored as 16-bit

        [Test]
        public void Firmware_SingleSteps_WithoutLockup()
        {
            string? romPath = LocateRom();
            if (romPath == null)
            {
                Assert.Ignore(
                    $"{RomFileName} not found. Place it beside the test " +
                    "assembly, or point the PIC1654S_ROM environment variable at it to enable this smoke test.");
                return;
            }

            byte[] image = File.ReadAllBytes(romPath);
            Assert.That(image.Length, Is.GreaterThanOrEqualTo(FirmwareWordCount * 2),
                "Firmware image is smaller than the expected 1 KB.");

            Pic16C5xCpu cpu = new Pic16C5xCpu(new Pic16C5xTestFixture.NullBus(), Pic16C5xVariant.Pic1654S);
            cpu.LoadProgram(image);
            cpu.Reset();

            // Provide benign external pin levels so port reads return something stable.
            cpu.OnPortRead = port => 0xFF;

            HashSet<uint> visited = new HashSet<uint>();
            for (int i = 0; i < 5000; i++)
            {
                visited.Add(cpu.Registers.PC);
                Assert.That(() => cpu.ExecuteOne(), Throws.Nothing,
                    $"Firmware threw at step {i}, PC=0x{cpu.Registers.PC:X3}.");
            }

            // A healthy run visits many distinct addresses rather than spinning on one word.
            Assert.That(visited.Count, Is.GreaterThan(1),
                "Firmware appears stuck at a single address (lockup).");
        }

        /// <summary>
        /// Search the conventional locations for the firmware ROM; returns null when not found.
        /// </summary>
        private static string? LocateRom()
        {
            List<string> candidates = new List<string>();

            string? env = Environment.GetEnvironmentVariable("PIC1654S_ROM");
            if (!string.IsNullOrWhiteSpace(env)) candidates.Add(env);

            string testDir = TestContext.CurrentContext.TestDirectory;
            candidates.Add(Path.Combine(testDir, RomFileName));
            candidates.Add(Path.Combine(testDir, "roms", RomFileName));

            for (int i = 0; i < candidates.Count; i++)
            {
                if (File.Exists(candidates[i])) return candidates[i];
            }
            return null;
        }
    }
}
