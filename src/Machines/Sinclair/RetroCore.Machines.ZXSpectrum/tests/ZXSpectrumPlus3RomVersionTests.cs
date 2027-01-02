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

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    /// <summary>
    /// Which version of the four ROMs the +2A and the +3 take: 4.1 when it is there, and 4.0 only when 4.1 is missing.
    /// </summary>
    /// <remarks>
    /// A ROM file is taken only when its MD5 sum is the one the ROM place names, so made-up bytes cannot stand in.
    /// The tests that build a machine copy the real files into a temporary data folder
    /// (<see cref="RetroCorePaths.UseFoldersUntilDisposed"/>) and work there: the user's own data folder is read once,
    /// for the copy, and never written. Without the files of both versions those tests are left out with a message.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public sealed class ZXSpectrumPlus3RomVersionTests
    {
        private const string NoRoms =
            "The ROM files of both versions (plus3-41-0.rom to plus3-41-3.rom and plus3-40-0.rom to plus3-40-3.rom) are not in the ROM folder.";

        private string _dataRoot = string.Empty;

        /// <summary>
        /// Makes a fresh, empty temporary data folder.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _dataRoot = Path.Combine(Path.GetTempPath(), "ZXSpectrumPlus3RomVersionTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dataRoot);
        }

        /// <summary>
        /// Removes the temporary data folder.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_dataRoot)) Directory.Delete(_dataRoot, recursive: true);
        }

        /// <summary>
        /// With both versions in the folder each of the four ROMs of the machine is, byte for byte, the file of
        /// version 4.1.
        /// </summary>
        /// <param name="model">
        /// The machine.
        /// </param>
        [TestCase("+2a")]
        [TestCase("+3")]
        public void WithBothVersions_TheMachineTakes41(string model)
        {
            string from = RetroCorePaths.GetMachineRomsRoot("ZXSpectrum");
            if (!HasSet(from, "40") || !HasSet(from, "41")) Assert.Ignore(NoRoms);

            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                CopySet(from, "40");
                CopySet(from, "41");

                ZXSpectrumMachine m = new ZXSpectrumMachine(model);

                for (int rom = 0; rom < 4; rom++) Assert.That(RomIs(m, rom, Path.Combine(from, "plus3-41-" + rom + ".rom")), Is.True, "ROM " + rom + " is the file of 4.1");
            }
        }

        /// <summary>
        /// With version 4.0 alone in the folder each of the four ROMs of the machine is the file of version 4.0.
        /// </summary>
        /// <param name="model">
        /// The machine.
        /// </param>
        [TestCase("+2a")]
        [TestCase("+3")]
        public void With40Alone_TheMachineTakes40(string model)
        {
            string from = RetroCorePaths.GetMachineRomsRoot("ZXSpectrum");
            if (!HasSet(from, "40") || !HasSet(from, "41")) Assert.Ignore(NoRoms);

            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                CopySet(from, "40");

                ZXSpectrumMachine m = new ZXSpectrumMachine(model);

                for (int rom = 0; rom < 4; rom++) Assert.That(RomIs(m, rom, Path.Combine(from, "plus3-40-" + rom + ".rom")), Is.True, "ROM " + rom + " is the file of 4.0");
            }
        }

        /// <summary>
        /// The ROM places of both machine classes name the file of version 4.1 first and the file of version 4.0
        /// second, with one MD5 sum for each.
        /// </summary>
        /// <param name="machine">
        /// The machine class.
        /// </param>
        [TestCase(typeof(ZXSpectrumPlus2AMachine))]
        [TestCase(typeof(ZXSpectrumPlus3Machine))]
        public void TheRomPlaces_Name41First(Type machine)
        {
            object[] places = machine.GetCustomAttributes(typeof(MachineRomAttribute), inherit: false);
            int found = 0;
            for (int i = 0; i < places.Length; i++)
            {
                MachineRomAttribute place = (MachineRomAttribute)places[i];
                if (place.Files == null || place.Files.Length == 0 || !place.Files[0].StartsWith("plus3-", StringComparison.Ordinal)) continue;
                found++;
                Assert.That(place.Files.Length, Is.EqualTo(2), place.Files[0]);
                Assert.That(place.Files[0], Does.StartWith("plus3-41-"));
                Assert.That(place.Files[1], Does.StartWith("plus3-40-"));
                Assert.That(place.Md5, Is.Not.Null);
                Assert.That(place.Md5!.Length, Is.EqualTo(2), "one MD5 sum for each file");
            }
            Assert.That(found, Is.EqualTo(4), "the four ROMs");
        }

        // ── Private methods ──────────────────────────────────────────────────────

        // Whether a folder has the four files of one version.
        private static bool HasSet(string folder, string version)
        {
            for (int n = 0; n < 4; n++)
            {
                if (!File.Exists(Path.Combine(folder, "plus3-" + version + "-" + n + ".rom"))) return false;
            }
            return true;
        }

        // Copies the four files of one version into the ROM folder of the temporary data folder. Called inside the
        // scope, where the ROM folder is the temporary one.
        private static void CopySet(string from, string version)
        {
            string to = RetroCorePaths.GetMachineRomsRoot("ZXSpectrum");
            Directory.CreateDirectory(to);
            for (int n = 0; n < 4; n++)
            {
                string name = "plus3-" + version + "-" + n + ".rom";
                File.Copy(Path.Combine(from, name), Path.Combine(to, name));
            }
        }

        // Switches a ROM in and compares all its 16384 bytes, read through the bus, with a file. Bit 4 of port $7FFD
        // is the low bit of the ROM number and bit 2 of port $1FFD the high bit ("ZX Spectrum +3" manual, chapter 8,
        // part 24).
        private static bool RomIs(ZXSpectrumMachine m, int rom, string path)
        {
            byte[] file = File.ReadAllBytes(path);
            m.Bus.WriteIO(0x7FFD, (byte)((rom & 1) << 4));
            m.Bus.WriteIO(0x1FFD, (byte)((rom & 2) << 1));
            if (file.Length != 0x4000) return false;
            for (int i = 0; i < file.Length; i++)
            {
                if (m.Bus.ReadMemory((uint)i) != file[i]) return false;
            }
            return true;
        }
    }
}
