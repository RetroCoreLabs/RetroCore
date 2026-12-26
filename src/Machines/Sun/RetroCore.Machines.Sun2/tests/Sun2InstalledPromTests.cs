//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Security.Cryptography;
using RetroCore.Machines.Sun2.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun2.Tests
{
    /// <summary>
    /// Stability gate for the three Sun-2 boot PROM files installed in the
    /// machine's ROMs folder (<c>&lt;data folder&gt;/Machines/Sun2/ROMs</c>), read
    /// through the ROM lookup. This fixture asserts each one's
    /// length, MD5, and the documented MC68010 reset-vector pair embedded
    /// in the first eight bytes. The byte SOURCE changed from embedded
    /// byte[] arrays to a zip in the repository and then to the installed
    /// files; the ASSERTIONS preserve the legacy bytes byte-for-byte.
    /// A PROM that is not installed fails its tests with the standard text
    /// (which file, which folders were searched).
    /// </summary>
    [TestFixture]
    public class Sun2InstalledPromTests
    {
        // ── Expected lengths ────────────────────────────────────────────
        private const int MultibusLength = 65536;  // Rev 1.0F
        private const int MultibusAltLength = 32768; // Rev R
        private const int VmeLength = 32768; // Rev Q

        // ── MD5 hashes (computed against the legacy byte[] literals in
        //    Emulated.Machines/Sun/Sun2/ROMChips/*.cs).
        private const string MultibusMd5 = "04B2F4A8CA50B7EB470CADE5F8FEBF78";
        private const string MultibusAltMd5 = "FF07EA27859EA275E0789EDC1CFA057F";
        private const string VmeMd5 = "7C3C88F21E215BB41C88ABD8B70E2D9E";

        // ── MC68010 reset vector at PROM bytes 0..7 (big-endian SSP+PC).
        //    PROM byte 0..7 = 0x00 0x00 0x10 0x00  0x00 0xEF 0x00 0xXX
        //    -> SSP = 0x0000_1000 on every Sun-2 PROM.
        private const uint ExpectedSsp = 0x0000_1000u;
        private const uint MultibusPc = 0x00EF_00E8u;    // Rev 1.0F
        private const uint MultibusAltPc = 0x00EF_00D0u; // Rev R
        private const uint VmePc = 0x00EF_00CCu;          // Rev Q

        /// <summary>Multibus Rev 1.0F is 64 KB.</summary>
        [Test]
        public void MultibusProm_Is64KB()
        {
            Assert.That(Sun2TestFixtureFactory.MultibusPromBytes.Length, Is.EqualTo(MultibusLength));
        }

        /// <summary>Multibus Rev R alternate is 32 KB.</summary>
        [Test]
        public void MultibusAltProm_Is32KB()
        {
            Assert.That(Sun2TestFixtureFactory.MultibusAltPromBytes.Length, Is.EqualTo(MultibusAltLength));
        }

        /// <summary>VMEbus Rev Q is 32 KB.</summary>
        [Test]
        public void VmeProm_Is32KB()
        {
            Assert.That(Sun2TestFixtureFactory.VmePromBytes.Length, Is.EqualTo(VmeLength));
        }

        /// <summary>Multibus 1.0F MD5 matches the legacy byte[] literal.</summary>
        [Test]
        public void MultibusProm_Md5Matches()
        {
            Assert.That(Md5Hex(Sun2TestFixtureFactory.MultibusPromBytes), Is.EqualTo(MultibusMd5));
        }

        /// <summary>Multibus Rev R MD5 matches the legacy byte[] literal.</summary>
        [Test]
        public void MultibusAltProm_Md5Matches()
        {
            Assert.That(Md5Hex(Sun2TestFixtureFactory.MultibusAltPromBytes), Is.EqualTo(MultibusAltMd5));
        }

        /// <summary>VMEbus Q MD5 matches the legacy byte[] literal.</summary>
        [Test]
        public void VmeProm_Md5Matches()
        {
            Assert.That(Md5Hex(Sun2TestFixtureFactory.VmePromBytes), Is.EqualTo(VmeMd5));
        }

        /// <summary>Multibus 1.0F reset vectors: SSP=0x00001000, PC=0x00EF00E8.</summary>
        [Test]
        public void MultibusProm_ResetVectors()
        {
            (uint ssp, uint pc) = ReadResetVectors(Sun2TestFixtureFactory.MultibusPromBytes);
            Assert.That(ssp, Is.EqualTo(ExpectedSsp));
            Assert.That(pc, Is.EqualTo(MultibusPc));
        }

        /// <summary>Multibus Rev R reset vectors: SSP=0x00001000, PC=0x00EF00D0.</summary>
        [Test]
        public void MultibusAltProm_ResetVectors()
        {
            (uint ssp, uint pc) = ReadResetVectors(Sun2TestFixtureFactory.MultibusAltPromBytes);
            Assert.That(ssp, Is.EqualTo(ExpectedSsp));
            Assert.That(pc, Is.EqualTo(MultibusAltPc));
        }

        /// <summary>VMEbus Q reset vectors: SSP=0x00001000, PC=0x00EF00CC.</summary>
        [Test]
        public void VmeProm_ResetVectors()
        {
            (uint ssp, uint pc) = ReadResetVectors(Sun2TestFixtureFactory.VmePromBytes);
            Assert.That(ssp, Is.EqualTo(ExpectedSsp));
            Assert.That(pc, Is.EqualTo(VmePc));
        }

        /// <summary>All three PROMs are under the <c>ROMs</c> folder of the machine folder the factory names.</summary>
        [Test]
        public void RomsRoot_ContainsAllThreePromsUnderRomsSubdir()
        {
            // Fail with the standard text first when a PROM is not installed.
            Assert.That(Sun2TestFixtureFactory.MultibusPromBytes, Is.Not.Empty);
            Assert.That(Sun2TestFixtureFactory.MultibusAltPromBytes, Is.Not.Empty);
            Assert.That(Sun2TestFixtureFactory.VmePromBytes, Is.Not.Empty);
            string roms = Path.Combine(Sun2TestFixtureFactory.RomsRoot, "ROMs");
            Assert.That(File.Exists(Path.Combine(roms, Sun2Machine.MultibusPromFilename)), Is.True);
            Assert.That(File.Exists(Path.Combine(roms, Sun2Machine.MultibusPromAltFilename)), Is.True);
            Assert.That(File.Exists(Path.Combine(roms, Sun2Machine.VmePromFilename)), Is.True);
        }

        /// <summary>
        /// <see cref="Sun2Machine.FromRomDirectory"/> resolves the Multibus
        /// PROM for the <c>"120"</c> configId via the ROM lookup.
        /// </summary>
        [Test]
        public void FromRomDirectory_Multibus_LoadsMultibusProm()
        {
            // Fail with the standard text first when the PROM is not installed.
            Assert.That(Sun2TestFixtureFactory.MultibusPromBytes, Is.Not.Empty);
            Sun2Machine machine = Sun2Machine.FromRomDirectory("120", Sun2TestFixtureFactory.RomsRoot, out string loadedPath);
            Assert.That(Path.GetFileName(loadedPath), Is.EqualTo(Sun2Machine.MultibusPromFilename));
            machine.Reset();
            Assert.That(machine.Cpu68010.State.PC, Is.EqualTo(MultibusPc));
        }

        /// <summary>
        /// <see cref="Sun2Machine.FromRomDirectory"/> resolves the VMEbus PROM
        /// for the <c>"50"</c> configId via the ROM lookup.
        /// </summary>
        [Test]
        public void FromRomDirectory_Vme_LoadsVmeProm()
        {
            // Fail with the standard text first when the PROM is not installed.
            Assert.That(Sun2TestFixtureFactory.VmePromBytes, Is.Not.Empty);
            Sun2Machine machine = Sun2Machine.FromRomDirectory("50", Sun2TestFixtureFactory.RomsRoot, out string loadedPath);
            Assert.That(Path.GetFileName(loadedPath), Is.EqualTo(Sun2Machine.VmePromFilename));
            machine.Reset();
            Assert.That(machine.Cpu68010.State.PC, Is.EqualTo(VmePc));
        }

        private static string Md5Hex(byte[] bytes)
        {
            using MD5 md5 = MD5.Create();
            byte[] hash = md5.ComputeHash(bytes);
            return System.BitConverter.ToString(hash).Replace("-", string.Empty);
        }

        private static (uint ssp, uint pc) ReadResetVectors(byte[] rom)
        {
            uint ssp = ((uint)rom[0] << 24) | ((uint)rom[1] << 16) | ((uint)rom[2] << 8) | rom[3];
            uint pc = ((uint)rom[4] << 24) | ((uint)rom[5] << 16) | ((uint)rom[6] << 8) | rom[7];
            return (ssp, pc);
        }
    }
}
