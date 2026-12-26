//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

using RetroCore.Abstractions.Paths;

using NUnit.Framework;

namespace RetroCore.Media.Catalogue.Tests
{
    /// <summary>
    /// The shared media metadata: the shipped file is in the package and says what it was written
    /// to say, a user file is laid over it entry by entry, and the CPU check answers only what the
    /// CPU families can support.
    /// </summary>
    [TestFixture]
    public sealed class MediaMetadataTests
    {
        private string _tempRoot = string.Empty;

        // The folders in use before this test gave its own (RetroCorePaths.UseFoldersUntilDisposed).
        private RetroCorePaths.FoldersScope? _savedRoot;

        [SetUp]
        public void SetUp()
        {
            _tempRoot = Path.Combine(Path.GetTempPath(), "RetroCoreMetadataTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempRoot);
            _savedRoot = RetroCorePaths.UseFoldersUntilDisposed(_tempRoot, _tempRoot);
        }

        [TearDown]
        public void TearDown()
        {
            _savedRoot?.Dispose();
            _savedRoot = null;
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }

        [Test]
        public void Shipped_IsInThePackage_AndNamesTheInternetArchiveMacEmulators()
        {
            MediaMetadata m = MediaMetadata.LoadShipped();

            // The seven names the Internet Archive's Mac items carry (counted 2026-10-31).
            string[] names = { "mac128", "macplus", "pce-macplus", "pce-macse", "pce-macclassic", "vmac-colormac", "maciici" };
            for (int i = 0; i < names.Length; i++)
            {
                Assert.That(m.TryGetEmulator(names[i], out _, out string cpu), Is.True, names[i]);
                Assert.That(m.TryRank(cpu, out string family, out _), Is.True, names[i] + " has a CPU in a family");
                Assert.That(family, Is.EqualTo("68k"), names[i]);
            }
            Assert.That(m.EmulatorNames.Count, Is.EqualTo(7), "the 'about' line is a note, not an emulator");
            Assert.That(m.TryGetEmulator("vmac-colormac", out string model, out string colorCpu), Is.True);
            Assert.That(model, Is.EqualTo("Macintosh II"));
            Assert.That(colorCpu, Is.EqualTo("68020"));
            Assert.That(m.TryGetEmulator("no-such-emulator", out _, out _), Is.False);
        }

        [Test]
        public void Shipped_MachinesMapToTheirPlatformCpuAndRatingsName()
        {
            MediaMetadata m = MediaMetadata.LoadShipped();

            Assert.That(m.CpuOf("macclassic"), Is.EqualTo("68000"));
            Assert.That(m.CpuOf("MACIICI"), Is.EqualTo("68030"), "machine ids are matched without regard to case");
            Assert.That(m.CpuOf("pcat386"), Is.EqualTo("80386"));
            Assert.That(m.CpuOf("no-such-machine"), Is.Empty);
            MediaPlatform? zx = m.PlatformOf("zxspectrum128");
            Assert.That(zx, Is.Not.Null);
            Assert.That(zx!.RatingsName("launchbox"), Is.EqualTo("Sinclair ZX Spectrum"));
            MediaPlatform? tiki = m.PlatformOf("tiki100");
            Assert.That(tiki, Is.Not.Null);
            Assert.That(tiki!.RatingsName("launchbox"), Is.Null, "no ratings database lists the Tiki 100");
        }

        [Test]
        public void Fit_SameFamily_LaterCpuRuns_EarlierCpuDoesNot_OtherFamilyAndUnknownAreSaid()
        {
            MediaMetadata m = MediaMetadata.LoadShipped();

            Assert.That(m.Fit("68000", "68030"), Is.EqualTo(MediaCpuFit.Runs));
            Assert.That(m.Fit("68030", "68030"), Is.EqualTo(MediaCpuFit.Runs));
            Assert.That(m.Fit("68020", "68000"), Is.EqualTo(MediaCpuFit.NeedsLaterCpu));
            Assert.That(m.Fit("PowerPC 601", "68040"), Is.EqualTo(MediaCpuFit.OtherFamily));
            Assert.That(m.Fit(string.Empty, "68000"), Is.EqualTo(MediaCpuFit.Unknown));
            Assert.That(m.Fit("6510", "68000"), Is.EqualTo(MediaCpuFit.Unknown), "6510 is in no listed family");
        }

        [Test]
        public void LoadDefault_LaysTheUserFileOver_ReplacingByKey_AndAdding()
        {
            string dir = Path.Combine(_tempRoot, "Media");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "media-metadata.json"),
                "{ \"emulators\": { \"vmac-colormac\": { \"model\": \"Macintosh IIx\", \"cpu\": \"68030\" }, \"basilisk\": { \"model\": \"Quadra\", \"cpu\": \"68040\" } }," +
                "  \"platforms\": [ { \"name\": \"Tiki 100\", \"machines\": [ \"tiki100\" ], \"cpu\": \"Z80\", \"ratings\": { \"launchbox\": \"Tiki 100\" } } ] }");

            Assert.That(MediaMetadata.UserFilePath(), Is.EqualTo(Path.Combine(_tempRoot, "Media", "media-metadata.json")));
            MediaMetadata m = MediaMetadata.LoadDefault();

            Assert.That(m.TryGetEmulator("vmac-colormac", out string model, out string cpu), Is.True);
            Assert.That(model, Is.EqualTo("Macintosh IIx"));
            Assert.That(cpu, Is.EqualTo("68030"));
            Assert.That(m.TryGetEmulator("basilisk", out _, out _), Is.True);
            Assert.That(m.TryGetEmulator("pce-macplus", out _, out _), Is.True, "shipped entries the user file does not name stay");
            Assert.That(m.PlatformOf("tiki100")!.RatingsName("launchbox"), Is.EqualTo("Tiki 100"));
            Assert.That(m.PlatformOf("c64"), Is.Not.Null);
            int tikis = 0;
            for (int i = 0; i < m.Platforms.Count; i++)
            {
                if (m.Platforms[i].Name == "Tiki 100")
                {
                    tikis++;
                }
            }
            Assert.That(tikis, Is.EqualTo(1), "a platform of the same name replaces, never doubles");
        }

        [Test]
        public void UserFile_EditedAndSaved_ReadsBackTheSame_IsLaidOver_AndARemovedEntryGivesTheShippedOneBack()
        {
            MediaMetadata user = MediaMetadata.LoadUser();
            Assert.That(user.Platforms.Count, Is.EqualTo(0), "no file yet: empty, not the shipped metadata");
            Assert.That(user.EmulatorNames.Count, Is.EqualTo(0));

            user.SetEmulator("pce-macplus", "Macintosh Plus 4 MB", "68000");
            user.SetEmulator("basilisk", "Quadra 800", "68040");
            user.SetCpuFamily("SPARC", new[] { "SPARC v7", "SPARC v8" });
            Dictionary<string, string> ratings = new Dictionary<string, string> { { "launchbox", "Tiki 100" } };
            user.SetPlatform(new MediaPlatform("Tiki 100", new[] { "tiki100" }, "Z80", ratings));
            user.Save(MediaMetadata.UserFilePath());
            Assert.That(File.Exists(MediaMetadata.UserFilePath() + ".new"), Is.False, "the side file is moved into place, not left behind");

            MediaMetadata back = MediaMetadata.LoadUser();
            Assert.That(back.TryGetEmulator("pce-macplus", out string model, out string cpu), Is.True);
            Assert.That(model, Is.EqualTo("Macintosh Plus 4 MB"));
            Assert.That(cpu, Is.EqualTo("68000"));
            Assert.That(back.TryGetEmulator("basilisk", out _, out string quadraCpu), Is.True);
            Assert.That(quadraCpu, Is.EqualTo("68040"));
            Assert.That(back.CpusOf("SPARC"), Is.EqualTo(new[] { "SPARC v7", "SPARC v8" }));
            Assert.That(back.PlatformOf("tiki100")!.RatingsName("launchbox"), Is.EqualTo("Tiki 100"));
            Assert.That(back.PlatformOf("tiki100")!.Cpu, Is.EqualTo("Z80"));

            MediaMetadata merged = MediaMetadata.LoadDefault();
            Assert.That(merged.TryGetEmulator("pce-macplus", out string mergedModel, out _), Is.True);
            Assert.That(mergedModel, Is.EqualTo("Macintosh Plus 4 MB"), "the user's entry replaces the shipped one");
            Assert.That(merged.PlatformOf("c64"), Is.Not.Null, "the shipped platforms stay");

            back.RemoveEmulator("pce-macplus");
            Assert.That(back.RemovePlatform("Tiki 100"), Is.True);
            Assert.That(back.RemovePlatform("Tiki 100"), Is.False);
            back.Save(MediaMetadata.UserFilePath());
            MediaMetadata again = MediaMetadata.LoadDefault();
            Assert.That(again.TryGetEmulator("pce-macplus", out string shippedModel, out _), Is.True);
            Assert.That(shippedModel, Is.EqualTo("Macintosh Plus"), "with the user's entry gone the shipped one is back");
            Assert.That(again.PlatformOf("tiki100")!.RatingsName("launchbox"), Is.Null, "the shipped Tiki 100 names no LaunchBox platform");
        }

        [Test]
        public void LoadDefault_ABrokenUserFile_IsReported_NotSkipped()
        {
            string dir = Path.Combine(_tempRoot, "Media");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "media-metadata.json"), "{ \"emulators\": ");

            InvalidDataException? ex = Assert.Throws<InvalidDataException>(() => MediaMetadata.LoadDefault());
            Assert.That(ex!.Message, Does.Contain("media-metadata.json"));
        }
    }
}
