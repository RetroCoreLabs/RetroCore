//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;

using NUnit.Framework;

using RetroCore.Abstractions.Media;
using RetroCore.Media.Catalogue.Providers;

namespace RetroCore.Media.Catalogue.Tests
{
    /// <summary>
    /// The shipped source for the GEOS 128 folder of the zimmers mirror
    /// (<c>https://retro-bobbel.de/zimmers/cbm/geos/c128/</c>): what the folder index shape
    /// makes of that folder's part of the mirror's <c>ALLFILES</c> index.
    /// </summary>
    [TestFixture]
    public sealed class FolderIndexGeos128Tests
    {
        private const string Base = "https://retro-bobbel.de/zimmers/cbm/";
        private const string Root = Base + "geos/c128/";

        // The extensions the shipped source names (online-sources.json, group "Commodore 128").
        private static readonly string[] s_extensions = { "d64", "d71", "d81", "zip" };

        /// <summary>
        /// A listing written by hand in the form of the mirror's ALLFILES index: the folder
        /// geos/c128 with 22 lines of every kind the reader meets there (files the source keeps,
        /// files of other kinds, notes, a link), and the first lines of the next folder, geos/c64.
        /// The source keeps 11 of them, and the GEOS 128 disk set is one. Every name but
        /// <c>GEOS128_d64.zip</c> is made up; that one is the name the shipped source is there for.
        /// </summary>
        /// <remarks>
        /// The form has no sizes, so the listing has none. It is not a copy of the site's page:
        /// a saved page is another party's content and stays out of the repository.
        /// </remarks>
        [Test]
        public void GeosC128Folder_KeepsTheDiskImagesAndTheGeos128Zip()
        {
            string text = File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "folderindex-tree-geos-c128-handmade.txt"));

            MediaCatalogueItem[] kept = FolderIndexProvider.ParseTextIndex(Root, Base + "ALLFILES", text, s_extensions);

            Assert.That(kept.Length, Is.EqualTo(11), "1 zip, 6 gzipped d64 and 4 gzipped d81");
            MediaCatalogueItem? geos = null;
            int d64 = 0;
            int d81 = 0;
            for (int i = 0; i < kept.Length; i++)
            {
                Assert.That(kept[i].SingleFile!.DownloadUrl, Does.StartWith(Root), "nothing of the next folder (geos/c64) is taken");
                string extension = kept[i].KnownExtensions![0];
                if (kept[i].Path == "GEOS128_d64.zip")
                {
                    geos = kept[i];
                }
                else if (extension == "d64")
                {
                    d64++;
                }
                else if (extension == "d81")
                {
                    d81++;
                }
            }
            Assert.That(d64, Is.EqualTo(6));
            Assert.That(d81, Is.EqualTo(4));
            Assert.That(geos, Is.Not.Null, "the GEOS 128 disk set is listed");
            Assert.That(geos!.SingleFile!.DownloadUrl, Is.EqualTo(Root + "GEOS128_d64.zip"));
            Assert.That(geos.KnownExtensions, Is.EqualTo(new[] { "zip" }), "a zip: its four .D64 are found when it is opened");
        }

        /// <summary>
        /// The shipped list names this folder for the C128 with the extensions tested above.
        /// </summary>
        [Test]
        public void ShippedList_GivesTheC128TheGeosFolder()
        {
            MediaSourceDeclaration[] sources = ShippedOnlineSources.LoadShipped().ForMachine("c128");
            MediaSourceDeclaration? found = null;
            for (int i = 0; i < sources.Length; i++)
            {
                if (sources[i].SiteId == FolderIndexProvider.Id && sources[i].Root == Root)
                {
                    found = sources[i];
                }
            }
            Assert.That(found, Is.Not.Null, "the C128 group has the geos/c128 folder");
            Assert.That(found!.Parameters[FolderIndexProvider.IndexParameter], Is.EqualTo(Base + "ALLFILES"));
            Assert.That(found.Parameters[FolderIndexProvider.ExtensionsParameter], Is.EqualTo(string.Join(",", s_extensions)));
        }
    }
}
