//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

namespace RetroCore.Chips.Apple.Tests.Harness
{
    /// <summary>
    /// Locates the (gitignored, Apple-copyright) ADB-modem firmware image for the LLE
    /// cross-validation tests. Returns <see langword="null"/> when it is not present so
    /// tests can <c>Assert.Ignore</c> rather than fail (e.g. in CI without the ROM).
    /// </summary>
    public static class TestFirmware
    {
        /// <summary>The ADB-modem firmware file name.</summary>
        public const string AdbModemFileName = "342s0440-b.bin";

        /// <summary>Expected firmware size in bytes (512 12-bit PIC words).</summary>
        public const int AdbModemSizeBytes = 1024;

        /// <summary>
        /// Load the ADB-modem firmware image, or <see langword="null"/> if it is not on
        /// disk. Searched relative to the test output directory.
        /// </summary>
        /// <returns>The raw firmware bytes, or <see langword="null"/>.</returns>
        public static byte[]? LoadAdbModemOrNull()
        {
            string baseDir = AppContext.BaseDirectory;
            string[] candidates =
            {
                Path.Combine(baseDir, "Harness", "Firmware", AdbModemFileName),
                Path.Combine(baseDir, AdbModemFileName),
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
    }
}
