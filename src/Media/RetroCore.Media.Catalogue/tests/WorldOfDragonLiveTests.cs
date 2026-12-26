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
    /// run it by name when the site is suspected to have changed its endpoint. It only lists two
    /// folders and downloads one 17 KB tape, to be a polite guest.
    /// </summary>
    [TestFixture]
    [Explicit("Hits archive.worldofdragon.org over the network.")]
    [Category("Live")]
    public sealed class WorldOfDragonLiveTests
    {
        [Test]
        public void Live_DragonDataLtd_MonstersAndMagic_ListsAndDownloadsTheCassette()
        {
            string cacheDir = Path.Combine(Path.GetTempPath(), "RetroCoreMediaCatalogueLive", Guid.NewGuid().ToString("N"));
            using HttpMediaCatalogueTransport transport = new HttpMediaCatalogueTransport();
            WorldOfDragonProvider provider = new WorldOfDragonProvider(transport, cacheDir);

            MediaCatalogueFolder publisher = provider.Browse("downloads/Software/Dragon", "downloads/Software/Dragon/Dragon Data Ltd");
            Assert.That(publisher.Folders.Length, Is.GreaterThan(50), "Dragon Data Ltd had 92 title folders on 2026-10-31");

            MediaCatalogueItem? monsters = null;
            for (int i = 0; i < publisher.Folders.Length; i++)
            {
                if (publisher.Folders[i].Title == "Monsters & Magic")
                {
                    monsters = publisher.Folders[i];
                }
            }
            Assert.That(monsters, Is.Not.Null);

            MediaCatalogueRelease release = provider.ResolveFiles(monsters!);
            MediaCatalogueFile? cas = null;
            for (int i = 0; i < release.Files.Length; i++)
            {
                if (release.Files[i].Extension == "cas")
                {
                    cas = release.Files[i];
                }
            }
            Assert.That(cas, Is.Not.Null);
            Assert.That(cas!.SizeBytes, Is.EqualTo(17970));

            string destination = Path.Combine(cacheDir, cas.FileName);
            provider.Download(cas, destination, null);
            Assert.That(new FileInfo(destination).Length, Is.EqualTo(17970));

            Directory.Delete(cacheDir, recursive: true);
        }
    }
}
