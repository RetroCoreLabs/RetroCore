//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using RetroCore.Testing;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// Runs a real Kickstart with an empty drive and saves what is on the screen. Needs the ROM files in
    /// the Amiga ROM folder, or in the <c>ROMs</c> folder under the folder named by <c>AMIGA_TEST_HOME</c>.
    /// </summary>
    [TestFixture]
    [Explicit("Runs a real Kickstart for many emulated seconds.")]
    public class Amiga500KickstartPictureTests
    {
        private const long ClocksPerSecond = 7_093_790;

        // The colours were read in the copper lists the two ROMs build: the blue disk of 1.3, and the red
        // of the ball in 3.1.4. Nothing before the picture uses them.
        [TestCase("1.3", 0, 8, 0xFF7777CCu)]
        [TestCase("3.1.4", 1536, 12, 0xFFFF0000u)]
        public void InsertDiskPicture(string version, int slowRam, int seconds, uint pictureColor)
        {
            Amiga500Machine machine = new Amiga500Machine(slowRam, Kickstart(version));
            for (int second = 1; second <= seconds; second++)
            {
                TestRom.RunClocks(machine, ClocksPerSecond);
                OsTestReport.Current!.SaveScreen(machine.Display, "second " + second);
            }
            Assert.That(CountDots(machine, pictureColor), Is.GreaterThan(5000));
            Assert.That(KickstartMemory.FoundGenlock(machine), Is.False);
        }

        // The copy tool puts the ROMs in the folder under their own names. The numbers are the version words
        // at byte 12 of the two ROMs.
        [TestCase("1.3", null, 34)]
        [TestCase("1.3", "3.1.4", 46)]
        [TestCase("3.1.4", "3.1", 40)]
        public void WithNoKickstartRomFile_AKnownVersionIsUsed(string first, string? second, int kickstart)
        {
            string home = Path.Combine(Path.GetTempPath(), "RetroCoreAmigaTests", Guid.NewGuid().ToString("N"));
            byte[] firstRom = Kickstart(first);
            byte[]? secondRom = second == null ? null : Kickstart(second);
            try
            {
                using RetroCorePaths.FoldersScope scope = RetroCorePaths.UseFoldersUntilDisposed(home, home);
                string roms = RetroCorePaths.GetMachineRomsRoot(typeof(Amiga500Machine));
                Directory.CreateDirectory(roms);
                File.WriteAllBytes(Path.Combine(roms, "kick-a.rom"), firstRom);
                if (secondRom != null) File.WriteAllBytes(Path.Combine(roms, "kick-b.rom"), secondRom);

                Amiga500Machine machine = new Amiga500Machine();

                Assert.That(machine.RomReport[0].IsSatisfied, Is.True);
                Assert.That(machine.Bus.ReadMemory16(0xF8000C), Is.EqualTo(kickstart));
            }
            finally
            {
                if (Directory.Exists(home)) Directory.Delete(home, recursive: true);
            }
        }

        internal static byte[] Kickstart(string version) => Kickstart(version, typeof(Amiga500Machine));

        internal static byte[] Kickstart(string version, Type machine)
        {
            string? home = Environment.GetEnvironmentVariable("AMIGA_TEST_HOME");
            // A version the machine has no name for is asked for by its file.
            if (version.EndsWith(".rom", StringComparison.Ordinal))
            {
                string folder = string.IsNullOrEmpty(home) ? RetroCorePaths.GetMachineRomsRoot(machine) : Path.Combine(home, "ROMs");
                return File.ReadAllBytes(Path.Combine(folder, version));
            }
            return string.IsNullOrEmpty(home)
                ? TestRoms.VersionBytes(machine, "kickstart", version)
                : RomVariantCatalogue.Find(machine, "kickstart", version, home).Data;
        }

        internal static int CountDots(AmigaMachineBase machine, uint color)
        {
            uint[] picture = machine.Display.GetDisplayBuffer()!;
            int dots = 0;
            for (int i = 0; i < picture.Length; i++)
            {
                if (picture[i] == color) dots++;
            }
            return dots;
        }
    }
}
