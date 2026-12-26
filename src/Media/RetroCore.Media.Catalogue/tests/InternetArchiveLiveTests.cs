//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

using RetroCore.Abstractions.Media;
using RetroCore.Media.Catalogue.Providers;

using NUnit.Framework;

namespace RetroCore.Media.Catalogue.Tests
{
    /// <summary>
    /// Talks to the real archive. Explicit, so a plain <c>dotnet test</c> never needs the network;
    /// run it by name when the archive is suspected to have changed its search or metadata replies.
    /// One search, one metadata call and one 800 KB download, md5-checked.
    /// </summary>
    [TestFixture]
    [Explicit("Hits archive.org over the network.")]
    [Category("Live")]
    public sealed class InternetArchiveLiveTests
    {
        [Test]
        public void Live_Mac_DarkCastle_SearchesResolvesAndDownloadsTheCheckedDisk()
        {
            string workDir = Path.Combine(Path.GetTempPath(), "RetroCoreMediaCatalogueLive", Guid.NewGuid().ToString("N"));
            using HttpMediaCatalogueTransport transport = new HttpMediaCatalogueTransport();
            InternetArchiveProvider provider = new InternetArchiveProvider(transport);

            MediaCatalogueItem[] items = provider.Search("collection:softwarelibrary_mac", new MediaCatalogueQuery("dark castle", 10), null);
            MediaCatalogueItem? darkCastle = null;
            for (int i = 0; i < items.Length; i++)
            {
                if (items[i].Path == "mac_DarkCastle_1_2")
                {
                    darkCastle = items[i];
                }
            }
            Assert.That(darkCastle, Is.Not.Null, "mac_DarkCastle_1_2 was the one hit on 2026-10-31");
            Assert.That(darkCastle!.Year, Is.EqualTo(1986));

            MediaCatalogueRelease release = provider.ResolveFiles(darkCastle);
            MediaCatalogueFile? dsk = null;
            for (int i = 0; i < release.Files.Length; i++)
            {
                if (release.Files[i].Extension == "dsk")
                {
                    dsk = release.Files[i];
                }
            }
            Assert.That(dsk, Is.Not.Null);
            Assert.That(dsk!.SizeBytes, Is.EqualTo(819200));
            Assert.That(dsk.Md5, Is.Not.Null.And.Length.EqualTo(32));

            string destination = Path.Combine(workDir, dsk.FileName);
            // Download throws when the md5 does not match, so reaching the next line proves it did.
            provider.Download(dsk, destination, null);
            Assert.That(new FileInfo(destination).Length, Is.EqualTo(819200));

            Directory.Delete(workDir, recursive: true);
        }
    }
}
