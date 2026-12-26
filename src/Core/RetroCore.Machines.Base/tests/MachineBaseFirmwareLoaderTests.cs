//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Machines;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests
{
    /// <summary>
    /// Tests for the unified firmware-loader helpers
    /// (<c>MachineBase.TryLoadFirmwareByFilename</c> and
    /// <c>MachineBase.TryLoadFirmwareByChecksum</c>) ported from the legacy
    /// <c>MacRomLoader</c> + <c>Sun4cMachine.TryLoadPromImage</c> +
    /// <c>MachineRomService</c> strategies. The helpers only reflect over
    /// the supplied <c>TMachine</c> type and never construct or invoke
    /// anything on it, so we drive them through three marker classes that
    /// derive from a tiny <see cref="LoaderMarkerMachine"/> base — the
    /// generic constraint <c>where TMachine : MachineBase</c> is the only
    /// reason we need a real <see cref="MachineBase"/> subclass at all.
    /// </summary>
    [TestFixture]
    public class MachineBaseFirmwareLoaderTests
    {
        private string _tempRoot = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _tempRoot = Path.Combine(Path.GetTempPath(), "RetroCore-FwLoader-Tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempRoot);
        }

        [TearDown]
        public void TearDown()
        {
            if (!string.IsNullOrEmpty(_tempRoot) && Directory.Exists(_tempRoot))
            {
                try { Directory.Delete(_tempRoot, recursive: true); } catch { }
            }
        }

        // ── Filename-list strategy ────────────────────────────────────────

        [Test]
        public void TryLoadFirmwareByFilename_NoRoot_ReturnsFalse()
        {
            bool ok = MachineBase.TryLoadFirmwareByFilename(typeof(FwToyMachine),
                string.Empty, new[] { "x.rom" }, out byte[] data, out string name);
            Assert.That(ok, Is.False);
            Assert.That(data, Is.Empty);
            Assert.That(name, Is.Empty);
        }

        [Test]
        public void TryLoadFirmwareByFilename_NoCandidates_ReturnsFalse()
        {
            bool ok = MachineBase.TryLoadFirmwareByFilename(typeof(FwToyMachine),
                _tempRoot, Array.Empty<string>(), out byte[] data, out string name);
            Assert.That(ok, Is.False);
            Assert.That(data, Is.Empty);
            Assert.That(name, Is.Empty);
        }

        [Test]
        public void TryLoadFirmwareByFilename_NoMediaAttr_ReturnsFalse()
        {
            bool ok = MachineBase.TryLoadFirmwareByFilename(typeof(FwUndecoratedMachine),
                _tempRoot, new[] { "x.rom" }, out byte[] data, out string name);
            Assert.That(ok, Is.False);
            Assert.That(data, Is.Empty);
            Assert.That(name, Is.Empty);
        }

        [Test]
        public void TryLoadFirmwareByFilename_DirMissing_ReturnsFalse()
        {
            bool ok = MachineBase.TryLoadFirmwareByFilename(typeof(FwToyMachine),
                _tempRoot, new[] { "x.rom" }, out byte[] data, out string name);
            Assert.That(ok, Is.False);
        }

        [Test]
        public void TryLoadFirmwareByFilename_FirstHitWins()
        {
            string subdir = Path.Combine(_tempRoot, "Roms");
            Directory.CreateDirectory(subdir);
            File.WriteAllBytes(Path.Combine(subdir, "second.rom"), new byte[] { 1, 2, 3, 4 });
            File.WriteAllBytes(Path.Combine(subdir, "first.rom"), new byte[] { 9, 9, 9, 9 });

            bool ok = MachineBase.TryLoadFirmwareByFilename(typeof(FwToyMachine),
                _tempRoot,
                new[] { "first.rom", "second.rom" },
                out byte[] data,
                out string name);

            Assert.That(ok, Is.True);
            Assert.That(data, Is.EqualTo(new byte[] { 9, 9, 9, 9 }));
            Assert.That(name, Is.EqualTo(Path.Combine(subdir, "first.rom")));
        }

        [Test]
        public void TryLoadFirmwareByFilename_SkipsMissingFallsToNext()
        {
            string subdir = Path.Combine(_tempRoot, "Roms");
            Directory.CreateDirectory(subdir);
            File.WriteAllBytes(Path.Combine(subdir, "real.rom"), new byte[] { 7, 7 });

            bool ok = MachineBase.TryLoadFirmwareByFilename(typeof(FwToyMachine),
                _tempRoot,
                new[] { "missing.rom", "still-missing.rom", "real.rom" },
                out byte[] data,
                out string name);

            Assert.That(ok, Is.True);
            Assert.That(data, Is.EqualTo(new byte[] { 7, 7 }));
            Assert.That(Path.GetFileName(name), Is.EqualTo("real.rom"));
        }

        [Test]
        public void TryLoadFirmwareByFilename_AllMissing_ReturnsFalse()
        {
            string subdir = Path.Combine(_tempRoot, "Roms");
            Directory.CreateDirectory(subdir);
            File.WriteAllBytes(Path.Combine(subdir, "irrelevant.rom"), new byte[] { 1 });

            bool ok = MachineBase.TryLoadFirmwareByFilename(typeof(FwToyMachine),
                _tempRoot,
                new[] { "alpha.rom", "beta.rom" },
                out byte[] data,
                out string name);

            Assert.That(ok, Is.False);
            Assert.That(data, Is.Empty);
            Assert.That(name, Is.Empty);
        }

        [Test]
        public void TryLoadFirmwareByFilename_WalksMultipleMediaDirs()
        {
            // FwMultiDirMachine declares two Firmware MediaDirectory entries:
            //   "Roms" first, "Firmware" second. File only exists in "Firmware".
            string romsDir = Path.Combine(_tempRoot, "Roms");
            string fwDir = Path.Combine(_tempRoot, "Firmware");
            Directory.CreateDirectory(romsDir);
            Directory.CreateDirectory(fwDir);
            File.WriteAllBytes(Path.Combine(fwDir, "target.rom"), new byte[] { 0xAB });

            bool ok = MachineBase.TryLoadFirmwareByFilename(typeof(FwMultiDirMachine),
                _tempRoot,
                new[] { "target.rom" },
                out byte[] data,
                out string name);

            Assert.That(ok, Is.True);
            Assert.That(data, Is.EqualTo(new byte[] { 0xAB }));
            Assert.That(name, Is.EqualTo(Path.Combine(fwDir, "target.rom")));
        }

        // ── Checksum strategy ─────────────────────────────────────────────

        [Test]
        public void TryLoadFirmwareByChecksum_MatchOnRom()
        {
            string subdir = Path.Combine(_tempRoot, "Roms");
            Directory.CreateDirectory(subdir);
            byte[] bytes = new byte[16];
            bytes[0] = 0xDE; bytes[1] = 0xAD; bytes[2] = 0xBE; bytes[3] = 0xEF;
            File.WriteAllBytes(Path.Combine(subdir, "thing.rom"), bytes);

            bool ok = MachineBase.TryLoadFirmwareByChecksum(typeof(FwToyMachine),
                _tempRoot, 0xDEADBEEFu, out byte[] data, out string name);
            Assert.That(ok, Is.True);
            Assert.That(data.Length, Is.EqualTo(16));
            Assert.That(Path.GetFileName(name), Is.EqualTo("thing.rom"));
        }

        [Test]
        public void TryLoadFirmwareByChecksum_MatchOnBin()
        {
            string subdir = Path.Combine(_tempRoot, "Roms");
            Directory.CreateDirectory(subdir);
            byte[] bytes = new byte[8];
            bytes[0] = 0x12; bytes[1] = 0x34; bytes[2] = 0x56; bytes[3] = 0x78;
            File.WriteAllBytes(Path.Combine(subdir, "something.bin"), bytes);

            bool ok = MachineBase.TryLoadFirmwareByChecksum(typeof(FwToyMachine),
                _tempRoot, 0x12345678u, out byte[] data, out string name);
            Assert.That(ok, Is.True);
            Assert.That(data.Length, Is.EqualTo(8));
            Assert.That(Path.GetFileName(name), Is.EqualTo("something.bin"));
        }

        [Test]
        public void TryLoadFirmwareByChecksum_NoMatch_ReturnsFalse()
        {
            string subdir = Path.Combine(_tempRoot, "Roms");
            Directory.CreateDirectory(subdir);
            byte[] bytes = new byte[8];
            bytes[0] = 0x00; bytes[1] = 0x11; bytes[2] = 0x22; bytes[3] = 0x33;
            File.WriteAllBytes(Path.Combine(subdir, "wrong.rom"), bytes);

            bool ok = MachineBase.TryLoadFirmwareByChecksum(typeof(FwToyMachine),
                _tempRoot, 0xDEADBEEFu, out byte[] data, out string name);
            Assert.That(ok, Is.False);
            Assert.That(data, Is.Empty);
            Assert.That(name, Is.Empty);
        }

        [Test]
        public void TryLoadFirmwareByChecksum_FileShorterThan4Bytes_Skipped()
        {
            string subdir = Path.Combine(_tempRoot, "Roms");
            Directory.CreateDirectory(subdir);
            File.WriteAllBytes(Path.Combine(subdir, "tiny.rom"), new byte[] { 0xDE, 0xAD });

            bool ok = MachineBase.TryLoadFirmwareByChecksum(typeof(FwToyMachine),
                _tempRoot, 0xDEADBEEFu, out byte[] data, out string name);
            Assert.That(ok, Is.False);
        }

        [Test]
        public void TryLoadFirmwareByChecksum_DirMissing_ReturnsFalse()
        {
            bool ok = MachineBase.TryLoadFirmwareByChecksum(typeof(FwToyMachine),
                _tempRoot, 0xDEADBEEFu, out byte[] data, out string name);
            Assert.That(ok, Is.False);
        }

        [Test]
        public void TryLoadFirmwareByChecksum_NoRoot_ReturnsFalse()
        {
            bool ok = MachineBase.TryLoadFirmwareByChecksum(typeof(FwToyMachine),
                string.Empty, 0xDEADBEEFu, out byte[] data, out string name);
            Assert.That(ok, Is.False);
        }

        [Test]
        public void TryLoadFirmwareByChecksum_NoMediaAttr_ReturnsFalse()
        {
            bool ok = MachineBase.TryLoadFirmwareByChecksum(typeof(FwUndecoratedMachine),
                _tempRoot, 0xDEADBEEFu, out byte[] data, out string name);
            Assert.That(ok, Is.False);
        }

        [Test]
        public void TryLoadFirmwareByChecksum_ReturnsOneOfMultipleMatches()
        {
            string subdir = Path.Combine(_tempRoot, "Roms");
            Directory.CreateDirectory(subdir);

            byte[] matchA = new byte[] { 0xCA, 0xFE, 0xBA, 0xBE, 0x01 };
            byte[] matchB = new byte[] { 0xCA, 0xFE, 0xBA, 0xBE, 0x02 };
            File.WriteAllBytes(Path.Combine(subdir, "a.rom"), matchA);
            File.WriteAllBytes(Path.Combine(subdir, "b.rom"), matchB);

            bool ok = MachineBase.TryLoadFirmwareByChecksum(typeof(FwToyMachine),
                _tempRoot, 0xCAFEBABEu, out byte[] data, out string name);

            Assert.That(ok, Is.True);
            Assert.That(data.Length, Is.EqualTo(5));
            string n = Path.GetFileName(name);
            Assert.That(n == "a.rom" || n == "b.rom", Is.True, $"unexpected filename: {n}");
        }

        // ── Marker machine types — the loader only reflects over them. ───

        [MediaDirectory(MachineMediaType.Firmware, "Roms", "test firmware folder")]
        private sealed class FwToyMachine : MachineBaseTests.LoaderMarkerMachine { }

        [MediaDirectory(MachineMediaType.Firmware, "Roms", "primary firmware folder")]
        [MediaDirectory(MachineMediaType.Firmware, "Firmware", "alternate firmware folder")]
        private sealed class FwMultiDirMachine : MachineBaseTests.LoaderMarkerMachine { }

        private sealed class FwUndecoratedMachine : MachineBaseTests.LoaderMarkerMachine { }
    }
}
