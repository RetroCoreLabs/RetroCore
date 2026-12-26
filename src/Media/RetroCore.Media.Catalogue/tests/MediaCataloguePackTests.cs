//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

using RetroCore.Media.Catalogue.Tests.Fakes;

using NUnit.Framework;

namespace RetroCore.Media.Catalogue.Tests
{
    /// <summary>
    /// The catalogue pack: built from a cache folder, it fills an empty cache, never replaces a
    /// file the user's cache already has, and refuses an entry that points outside the cache.
    /// </summary>
    [TestFixture]
    public sealed class MediaCataloguePackTests
    {
        private string _home = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _home = Path.Combine(Path.GetTempPath(), "RetroCorePackTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_home);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_home))
            {
                Directory.Delete(_home, recursive: true);
            }
        }

        [Test]
        public void Build_ThenSeed_CopiesEveryIndexFile_IntoAnEmptyCache_ButNeverTheRatings()
        {
            string source = Path.Combine(_home, "built");
            Write(source, "worldofdragon-root.json", "{\"a\":1}");
            Write(source, Path.Combine("ratings", "launchbox", "commodore-64.json"), "{\"b\":2}");
            Write(source, "not-packed.txt", "x");
            string pack = Path.Combine(_home, "out", MediaCataloguePack.PackFileName);

            int packed = MediaCataloguePack.Build(source, pack, out long bytes);

            // Ronny, 2026-10-31: LaunchBox ratings are fetched by each copy, never shipped.
            Assert.That(packed, Is.EqualTo(1), "only the JSON files, and not the ratings");
            Assert.That(bytes, Is.EqualTo(new FileInfo(pack).Length));
            string cache = Path.Combine(_home, "cache");
            Assert.That(MediaCataloguePack.Seed(pack, cache), Is.EqualTo(1));
            Assert.That(File.ReadAllText(Path.Combine(cache, "worldofdragon-root.json")), Is.EqualTo("{\"a\":1}"));
            Assert.That(File.Exists(Path.Combine(cache, "ratings", "launchbox", "commodore-64.json")), Is.False, "no ratings come from the pack");
            Assert.That(File.Exists(Path.Combine(cache, "pack.json")), Is.False, "the manifest stays in the pack");
            Assert.That(MediaCataloguePack.Seed(pack, cache), Is.EqualTo(0), "a second seed has nothing to fill");
        }

        [Test]
        public void BuildIndexes_ByMachineId_ReportsEachSite_AndGoesOnPastAFailure()
        {
            ScriptedProvider down = new ScriptedProvider("down") { Failure = new System.Net.Http.HttpRequestException("503 (Service Unavailable)") };
            ScriptedProvider up = new ScriptedProvider("up");
            MediaCatalogueRegistry registry = new MediaCatalogueRegistry { CacheDirectory = Path.Combine(_home, "cache") };
            registry.Add(down);
            registry.Add(up);
            ShippedOnlineSources shipped = new ShippedOnlineSources();
            shipped.Add("first", new MediaSourceDeclaration("down", "root-a", string.Empty));
            shipped.Add("first", new MediaSourceDeclaration("up", "root-b", string.Empty));
            shipped.Add("second", new MediaSourceDeclaration("nosuchsite", "root-c", string.Empty));
            registry.UseShippedSources(shipped);

            List<MediaCataloguePackMachine> reports = MediaCataloguePack.BuildIndexes(registry, new[] { "first", "nosites", "second" });

            Assert.That(reports.Count, Is.EqualTo(2), "a machine without sources is passed over");
            Assert.That(reports[0].MachineId, Is.EqualTo("first"));
            Assert.That(reports[0].Sites, Is.EqualTo(2));
            Assert.That(reports[0].IndexedSites, Is.EqualTo(2));
            Assert.That(reports[0].Failures.Count, Is.EqualTo(1), "the site that is down");
            Assert.That(reports[0].Failures[0].SiteId, Is.EqualTo("down"));
            Assert.That(up.Calls, Is.EqualTo(1), "the site after the failing one is still built");
            Assert.That(reports[1].MachineId, Is.EqualTo("second"));
            Assert.That(reports[1].Failures.Count, Is.EqualTo(1), "a site with no provider is a failure, not a gap");
            Assert.That(reports[1].Failures[0].SiteId, Is.EqualTo("nosuchsite"));
        }

        [Test]
        public void Seed_NeverReplacesAFileTheCacheHas()
        {
            string source = Path.Combine(_home, "built");
            Write(source, "demozoo-a.json", "old from the pack");
            string pack = Path.Combine(_home, MediaCataloguePack.PackFileName);
            MediaCataloguePack.Build(source, pack, out _);
            string cache = Path.Combine(_home, "cache");
            Write(cache, "demozoo-a.json", "newer, refreshed by the user");

            Assert.That(MediaCataloguePack.Seed(pack, cache), Is.EqualTo(0));
            Assert.That(File.ReadAllText(Path.Combine(cache, "demozoo-a.json")), Is.EqualTo("newer, refreshed by the user"));
        }

        [Test]
        public void Seed_AnEntryOutsideTheCache_IsRefused()
        {
            string pack = Path.Combine(_home, "bad.zip");
            using (ZipArchive zip = ZipFile.Open(pack, ZipArchiveMode.Create))
            {
                using StreamWriter w = new StreamWriter(zip.CreateEntry("../escape.json").Open());
                w.Write("{}");
            }

            Assert.Throws<InvalidDataException>(() => MediaCataloguePack.Seed(pack, Path.Combine(_home, "cache")));
            Assert.That(File.Exists(Path.Combine(_home, "escape.json")), Is.False);
        }

        [Test]
        public void SeedFromPack_LogsWhatItCopied_AndABrokenPackIsAnErrorNotACrash()
        {
            string source = Path.Combine(_home, "built");
            Write(source, "x.json", "{}");
            string pack = Path.Combine(_home, MediaCataloguePack.PackFileName);
            MediaCataloguePack.Build(source, pack, out _);
            MediaCatalogueRegistry registry = new MediaCatalogueRegistry { CacheDirectory = Path.Combine(_home, "cache") };

            Assert.That(registry.SeedFromPack(pack), Is.EqualTo(1));
            Assert.That(registry.Activity.Snapshot()[0].Message, Does.Contain("1 index file(s) copied"));

            string broken = Path.Combine(_home, "broken.zip");
            File.WriteAllText(broken, "this is not a zip");
            Assert.That(registry.SeedFromPack(broken), Is.EqualTo(0));
            Assert.That(registry.Activity.ErrorCount, Is.EqualTo(1));
            Assert.That(registry.SeedFromPack(Path.Combine(_home, "absent.zip")), Is.EqualTo(0), "no pack is not an error");
            Assert.That(registry.Activity.ErrorCount, Is.EqualTo(1));
        }

        private static void Write(string dir, string relative, string text)
        {
            string path = Path.Combine(dir, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
    }
}
