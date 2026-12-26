//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests.Fixtures
{
    /// <summary>
    /// Smoke test for <see cref="TestFixtureMediaHelper"/> using the
    /// <c>sample-media.zip</c> bundled at
    /// <c>src/Core/RetroCore.Machines.Base/test-fixtures/sample-media.zip</c>.
    /// The sample zip contains two trivial files (<c>hello.bin</c> with
    /// bytes <c>"Hello"</c>, <c>world.rom</c> with bytes <c>"world!"</c>)
    /// so the test can verify both the unpack lifecycle and the bytes
    /// round-trip intact.
    /// </summary>
    [TestFixture]
    public class TestFixtureMediaHelperTests
    {
        private TestFixtureMediaHelper _media = null!;

        /// <summary>Unpack the sample fixture once for every test in this fixture.</summary>
        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            _media = TestFixtureMediaHelper.Unpack("sample");
        }

        /// <summary>Tear down the temp directory after every test has run.</summary>
        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            _media?.Dispose();
        }

        /// <summary>The helper reports a non-empty temp directory that actually exists on disk.</summary>
        [Test]
        public void TempDirectory_Exists()
        {
            Assert.That(_media.TempDir, Is.Not.Empty);
            Assert.That(Directory.Exists(_media.TempDir), Is.True,
                "Helper temp dir should exist while the fixture is alive.");
        }

        /// <summary>The unpacked files land under the <c>Roms/</c> subdirectory of <see cref="TestFixtureMediaHelper.RomsRoot"/>.</summary>
        [Test]
        public void UnpackedFiles_LiveUnderRomsSubdir()
        {
            string romsDir = Path.Combine(_media.RomsRoot, "Roms");
            Assert.That(Directory.Exists(romsDir), Is.True,
                "Helper should unpack zip contents under <RomsRoot>/Roms/ so MediaDirectory(Firmware, \"Roms\") resolves.");

            string helloPath = Path.Combine(romsDir, "hello.bin");
            string worldPath = Path.Combine(romsDir, "world.rom");
            Assert.That(File.Exists(helloPath), Is.True, "hello.bin should be present in the unpacked fixture.");
            Assert.That(File.Exists(worldPath), Is.True, "world.rom should be present in the unpacked fixture.");
        }

        /// <summary>Unpacked bytes match the original sample-zip contents byte-for-byte.</summary>
        [Test]
        public void UnpackedBytes_MatchOriginal()
        {
            string romsDir = Path.Combine(_media.RomsRoot, "Roms");
            byte[] hello = File.ReadAllBytes(Path.Combine(romsDir, "hello.bin"));
            byte[] world = File.ReadAllBytes(Path.Combine(romsDir, "world.rom"));
            Assert.That(hello, Is.EqualTo(new byte[] { 0x48, 0x65, 0x6c, 0x6c, 0x6f }),
                "hello.bin should contain ASCII \"Hello\" (5 bytes).");
            Assert.That(world, Is.EqualTo(new byte[] { 0x77, 0x6f, 0x72, 0x6c, 0x64, 0x21 }),
                "world.rom should contain ASCII \"world!\" (6 bytes).");
        }

        /// <summary>The resolved zip path points at the conventional per-package location.</summary>
        [Test]
        public void ResolveZipPath_PointsAtPackageTestFixturesDir()
        {
            string zipPath = TestFixtureMediaHelper.ResolveZipPath("sample");
            Assert.That(zipPath, Does.EndWith(Path.Combine("test-fixtures", "sample-media.zip")),
                "Conventional zip layout: <pkg>/test-fixtures/<name>-media.zip");
            Assert.That(File.Exists(zipPath), Is.True,
                $"Sample fixture must be present on disk for the smoke test. Expected: {zipPath}");
        }

        /// <summary>
        /// Disposing the helper cleans up the temp directory so callers that
        /// forget <c>[OneTimeTearDown]</c> still leak nothing more than the
        /// duration of one test run.
        /// </summary>
        [Test]
        public void Cleanup_RemovesTempDirectory()
        {
            TestFixtureMediaHelper local = TestFixtureMediaHelper.Unpack("sample");
            string dir = local.TempDir;
            Assert.That(Directory.Exists(dir), Is.True);
            local.Cleanup();
            Assert.That(Directory.Exists(dir), Is.False,
                "Cleanup should delete the temp directory.");

            // Idempotent -- second Cleanup is a no-op, doesn't throw.
            Assert.DoesNotThrow(() => local.Cleanup());
        }
    }
}
