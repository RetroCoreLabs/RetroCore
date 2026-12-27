//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Security.Cryptography;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Stability gate for the Sun-3/60 boot PROM file installed in the
    /// machine's ROMs folder (<c>&lt;data folder&gt;/Machines/Sun3/ROMs</c>), read
    /// through the ROM lookup.
    /// Replaces the legacy <c>Sun3BootRomTests</c> that asserted the same
    /// length, MD5, and reset-vector pair against the embedded
    /// <c>Sun3BootRom.BootRomV3_0_1</c> byte[]. The byte SOURCE changed
    /// (embedded -> a zip in the repository -> the installed file); the ASSERTIONS are identical.
    /// When the PROM is not installed the tests fail with the standard text
    /// (which file, which folders were searched).
    /// </summary>
    [TestFixture]
    public class Sun3InstalledPromTests
    {
        /// <summary>MD5 hash of the canonical sun3_60_v3.0.1.bin (verified against the legacy .bin file in <c>Emulated.Machines/Sun/Sun3/ROMChips/</c>).</summary>
        private const string ExpectedMd5 = "28597F8A7F59B44395A398E152203505";

        /// <summary>Length of the Sun-3/60 v3.0.1 PROM image in bytes (64 KB).</summary>
        private const int ExpectedLength = 65536;

        /// <summary>SSP word at PROM+0x0000 -- Sun-3/60 stack base.</summary>
        private const uint ExpectedSsp = 0x0FE60C00u;

        /// <summary>PC word at PROM+0x0004 -- PROM entry point.</summary>
        private const uint ExpectedPc = 0x0FEF00EEu;

        /// <summary>The installed PROM image is 64 KB.</summary>
        [Test]
        public void UnpackedPromImage_Is64KB()
        {
            Assert.That(Sun3TestFixtureFactory.PromBytes, Is.Not.Null);
            Assert.That(Sun3TestFixtureFactory.PromBytes.Length, Is.EqualTo(ExpectedLength));
        }

        /// <summary>The installed PROM hash matches the canonical sun3_60_v3.0.1.bin MD5.</summary>
        [Test]
        public void UnpackedPromImage_Md5Matches()
        {
            using MD5 md5 = MD5.Create();
            byte[] hash = md5.ComputeHash(Sun3TestFixtureFactory.PromBytes);
            string hex = System.BitConverter.ToString(hash).Replace("-", string.Empty);
            Assert.That(hex, Is.EqualTo(ExpectedMd5),
                "Installed PROM hash must match the canonical sun3_60_v3.0.1.bin.");
        }

        /// <summary>The first 8 bytes of the PROM decode (big-endian) to the documented MC68020 reset-vector pair.</summary>
        [Test]
        public void UnpackedPromImage_ResetVectors()
        {
            // Sun-3/60 v3.0.1 reset vectors per legacy MachineSun3.cs (lines 71-77).
            // PROM is loaded at PA 0x0FEF0000; the first 8 bytes are the M68K
            // reset vector pair (SSP, PC), both big-endian 32-bit.
            byte[] rom = Sun3TestFixtureFactory.PromBytes;
            uint ssp = ((uint)rom[0] << 24) | ((uint)rom[1] << 16) | ((uint)rom[2] << 8) | rom[3];
            uint pc = ((uint)rom[4] << 24) | ((uint)rom[5] << 16) | ((uint)rom[6] << 8) | rom[7];
            Assert.That(ssp, Is.EqualTo(ExpectedSsp), "SSP at PROM+0 should be 0x0FE60C00.");
            Assert.That(pc, Is.EqualTo(ExpectedPc), "PC at PROM+4 should be 0x0FEF00EE.");
        }

        /// <summary>
        /// The PROM file is under the <c>ROMs/</c> folder of the machine folder
        /// the factory names, matching the <c>[MediaDirectory(Firmware, "ROMs")]</c>
        /// attribute on <see cref="Sun3Machine"/>, and it is the file the lookup found.
        /// </summary>
        [Test]
        public void RomsRoot_HasSun3PromFileUnderRomsSubdir()
        {
            // Fail with the standard text first when the PROM is not installed.
            Assert.That(Sun3TestFixtureFactory.PromBytes, Is.Not.Empty);
            string expected = Path.Combine(Sun3TestFixtureFactory.RomsRoot, "ROMs", Sun3Machine.Sun3_60PromFilename);
            Assert.That(File.Exists(expected), Is.True,
                $"Sun-3 PROM should exist under <RomsRoot>/ROMs/. Expected: {expected}");
            Assert.That(Sun3TestFixtureFactory.PromPath, Is.EqualTo(expected));
        }

        /// <summary>
        /// <see cref="Sun3Machine.FromRomDirectory"/> resolves the PROM through
        /// the ROM lookup (which walks <c>[MediaDirectory(Firmware, "ROMs")]</c>)
        /// and constructs a working machine with the loaded path reported.
        /// </summary>
        [Test]
        public void FromRomDirectory_LoadsPromAndConstructsMachine()
        {
            // Fail with the standard text first when the PROM is not installed.
            Assert.That(Sun3TestFixtureFactory.PromBytes, Is.Not.Empty);
            Sun3Machine machine = Sun3Machine.FromRomDirectory("60", Sun3TestFixtureFactory.RomsRoot, out string loadedPath);
            Assert.That(loadedPath, Is.Not.Empty,
                "FromRomDirectory must resolve the PROM under <RomsRoot>/ROMs/sun3_60_v3.0.1.bin");
            Assert.That(Path.GetFileName(loadedPath), Is.EqualTo(Sun3Machine.Sun3_60PromFilename));
            // Sun3Machine's ctor now calls Reset() as the last step so the
            // Cli host (Activator.CreateInstance + machine.Run) can start the
            // PROM without an explicit Reset between attach and run. PC is
            // therefore already on the PROM entry point at this line.
            Assert.That(machine.M68K.State.PC, Is.EqualTo(ExpectedPc),
                "Ctor-side Reset() should leave PC on the PROM entry point.");
            // An explicit Reset() must be idempotent -- still on the entry.
            machine.Reset();
            Assert.That(machine.M68K.State.PC, Is.EqualTo(ExpectedPc),
                "Explicit Reset() should land on the PROM entry point (idempotent with ctor-side Reset).");
        }
    }
}
