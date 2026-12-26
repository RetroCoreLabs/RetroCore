//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

using RetroCore.Abstractions.Media;
using RetroCore.Media.Catalogue.Providers;
using RetroCore.Media.Catalogue.Tests.Fakes;

using NUnit.Framework;

namespace RetroCore.Media.Catalogue.Tests
{
    /// <summary>
    /// The Internet Archive provider against replies recorded from archive.org on 2026-10-31. The
    /// metadata replies are trimmed to the first screenshot but keep one of every other kind of
    /// file entry, so every filter rule meets a real entry. Nothing here touches the network.
    /// </summary>
    [TestFixture]
    public sealed class InternetArchiveProviderTests
    {
        [Test]
        public void ParseSearch_ReadsTheCategoryFromTheSubCollection()
        {
            // Recorded 2026-10-31: the six most downloaded ZX Spectrum items, each listing
            // zx_spectrum_library_games among its collections.
            MediaCatalogueItem[] items = InternetArchiveProvider.ParseSearch("collection:softwarelibrary_zx_spectrum", Fixture("ia-search-zx-collections.json"), out long found);
            Assert.That(items.Length, Is.EqualTo(6));
            Assert.That(found, Is.GreaterThan(10000));
            for (int i = 0; i < items.Length; i++)
            {
                Assert.That(items[i].Category, Is.EqualTo("Games"), items[i].Path);
            }
        }

        // Collection ids measured on archive.org on 2026-10-31.
        [TestCase("softwarelibrary_c64_games", "Games")]
        [TestCase("softwarelibrary_c64_demos", "Demos")]
        [TestCase("softwarelibrary_c64_musicdisks", "Music disks")]
        [TestCase("softwarelibrary_c64_educational", "Educational")]
        [TestCase("zx_spectrum_library_covertapes", "Cover tapes")]
        [TestCase("zx_spectrum_library_applications", "Applications")]
        [TestCase("softwarelibrary_msdos_apps", "Applications")]
        [TestCase("softwarelibrary_msdos_shareware", "Shareware")]
        [TestCase("msdos_demoscene", "Demos")]
        [TestCase("softwarelibrary_c64_boulderdash", "")]
        [TestCase("softwarelibrary_zx_spectrum", "")]
        [TestCase("emulation", "")]
        [TestCase("fav-somebody_games", "")]
        public void CategoryOfCollection_KnowsTheKindEndingsOnly(string collection, string category)
        {
            Assert.That(InternetArchiveProvider.CategoryOfCollection(collection), Is.EqualTo(category));
        }

        private const string AppleRoot = "collection:softwarelibrary_apple";

        private const string MacRoot = "collection:softwarelibrary_mac";

        private const string DosRoot = "collection:softwarelibrary_msdos";

        private const string DarkCastleDskMd5 = "1656b147f6bc60446652821099aef4f8";

        /// <summary>
        /// The md5 of the three ASCII bytes "abc", from the RFC 1321 test suite.
        /// </summary>
        private const string AbcMd5 = "900150983cd24fb0d6963f7d28e17f72";

        private string _workDir = string.Empty;

        private FakeTransport _transport = new FakeTransport();

        [SetUp]
        public void SetUp()
        {
            _workDir = Path.Combine(Path.GetTempPath(), "RetroCoreMediaCatalogueTests", Guid.NewGuid().ToString("N"));
            _transport = new FakeTransport();
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_workDir))
            {
                Directory.Delete(_workDir, recursive: true);
            }
        }

        [Test]
        public void QueryText_EveryWordIsARequiredTitleWord()
        {
            string q = InternetArchiveProvider.BuildQueryText(AppleRoot, new MediaCatalogueQuery("Lode Runner", 0));

            Assert.That(q, Is.EqualTo("collection:softwarelibrary_apple AND mediatype:software AND title:(lode AND runner)"));
        }

        [Test]
        public void QueryText_NoWords_IsTheWholeCollection()
        {
            string q = InternetArchiveProvider.BuildQueryText(MacRoot, new MediaCatalogueQuery("   ", 0));

            Assert.That(q, Is.EqualTo("collection:softwarelibrary_mac AND mediatype:software"));
        }

        [Test]
        public void QueryText_ARootOfSeveralTermsIsBracketed_SoItsOrStaysInside()
        {
            // A root with OR must still be limited to software as a whole; unbracketed, the OR
            // would split the query in two.
            string q = InternetArchiveProvider.BuildQueryText("subject:bluescsi AND (subject:sparc OR title:sparcstation)", new MediaCatalogueQuery("solaris", 0));

            Assert.That(q, Is.EqualTo("(subject:bluescsi AND (subject:sparc OR title:sparcstation)) AND mediatype:software AND title:(solaris)"));
            Assert.That(InternetArchiveProvider.BuildQueryText("  collection:wozaday  ", new MediaCatalogueQuery("", 0)), Is.EqualTo("collection:wozaday AND mediatype:software"), "a single term is left as it is");
        }

        [Test]
        public void QueryText_UserTextCannotChangeTheQueryShape()
        {
            // Quotes, brackets, a field prefix, a wildcard and operator words are all user text,
            // never query syntax: they are stripped to letters and digits and lowercased.
            string q = InternetArchiveProvider.BuildQueryText(MacRoot, new MediaCatalogueQuery("\"Dark\" title:(x) OR *", 0));

            Assert.That(q, Is.EqualTo("collection:softwarelibrary_mac AND mediatype:software AND title:(dark AND titlex AND or)"));
        }

        [Test]
        public void ParseSearch_ReadsEmulatorExt_AsTheReleasesKnownType()
        {
            // Recorded 2026-10-31: 25 C64 Lode Runner items, every one with emulator_ext "d64".
            MediaCatalogueItem[] items = InternetArchiveProvider.ParseSearch("collection:softwarelibrary_c64", Fixture("ia-search-c64-lode-runner.json"), out long found);

            Assert.That(found, Is.EqualTo(25));
            Assert.That(items.Length, Is.EqualTo(25));
            for (int i = 0; i < items.Length; i++)
            {
                Assert.That(items[i].KnownExtensions, Is.EqualTo(new[] { "d64" }), items[i].Path);
            }
        }

        [Test]
        public void ParseSearch_WithoutEmulatorExt_LeavesTheReleaseUntyped()
        {
            // The Apple II recording was made before the field was asked for, so no doc carries it.
            MediaCatalogueItem[] items = InternetArchiveProvider.ParseSearch("collection:softwarelibrary_apple", Fixture("ia-search-apple-lode-runner.json"), out long found);

            Assert.That(items.Length, Is.GreaterThan(0));
            Assert.That(items[0].HasKnownExtensions, Is.False);
            Assert.That(new InternetArchiveProvider(new FakeTransport()).UntypedItems("collection:softwarelibrary_apple").Length, Is.EqualTo(0), "no index, so no backlog");
        }

        [Test]
        public void SearchUrl_CarriesTheFieldsRowsAndJsonOutput()
        {
            string url = InternetArchiveProvider.BuildSearchUrl(MacRoot, new MediaCatalogueQuery("dark castle", 5));

            Assert.That(url, Is.EqualTo("https://archive.org/advancedsearch.php?q="
                + Uri.EscapeDataString("collection:softwarelibrary_mac AND mediatype:software AND title:(dark AND castle)")
                + "&fl[]=identifier&fl[]=title&fl[]=year&fl[]=date&fl[]=creator&fl[]=publisher&fl[]=emulator_ext&fl[]=emulator&fl[]=collection&sort[]=downloads+desc&rows=5&page=1&output=json"));
        }

        [Test]
        public void SearchUrl_RowsDefaultTo100_AndAreCappedAt500()
        {
            Assert.That(InternetArchiveProvider.BuildSearchUrl(MacRoot, new MediaCatalogueQuery("x", 0)), Does.Contain("&rows=100&"));
            Assert.That(InternetArchiveProvider.BuildSearchUrl(MacRoot, new MediaCatalogueQuery("x", 5000)), Does.Contain("&rows=500&"));
        }

        [Test]
        public void DownloadUrl_EncodesIdentifierAndEachNameSegment()
        {
            Assert.That(InternetArchiveProvider.BuildDownloadUrl("mac_DarkCastle_1_2", "DarkCastle_1_2.dsk"),
                Is.EqualTo("https://archive.org/download/mac_DarkCastle_1_2/DarkCastle_1_2.dsk"));
            Assert.That(InternetArchiveProvider.BuildDownloadUrl("some_item", "Disk 1/Side A & B.dsk"),
                Is.EqualTo("https://archive.org/download/some_item/Disk%201/Side%20A%20%26%20B.dsk"));
        }

        [Test]
        public void Search_Mac_ReadsIdentifierTitleCreatorAndNumericYear()
        {
            InternetArchiveProvider provider = new InternetArchiveProvider(_transport);
            MediaCatalogueQuery query = new MediaCatalogueQuery("dark castle", 5);
            _transport.OnGet(InternetArchiveProvider.BuildSearchUrl(MacRoot, query), FixtureBytes("ia-search-mac-dark-castle.json"));

            MediaCatalogueItem[] items = provider.Search(MacRoot, query, null);

            Assert.That(_transport.FetchedUrls.Count, Is.EqualTo(1), "one live query, nothing cached");
            Assert.That(items.Length, Is.EqualTo(1));
            Assert.That(items[0].SiteId, Is.EqualTo(InternetArchiveProvider.Id));
            Assert.That(items[0].Root, Is.EqualTo(MacRoot));
            Assert.That(items[0].Path, Is.EqualTo("mac_DarkCastle_1_2"));
            Assert.That(items[0].Title, Is.EqualTo("Dark Castle"));
            Assert.That(items[0].Publisher, Is.EqualTo("Silicon Beach Software, Inc."));
            Assert.That(items[0].Year, Is.EqualTo(1986));
            Assert.That(items[0].IsSingleFile, Is.False, "the files are only known after the metadata call");
        }

        [Test]
        public void Search_Apple_FillsMissingFieldsFromATitleInArchiveNamingStyle_Only()
        {
            MediaCatalogueItem[] items = InternetArchiveProvider.ParseSearch(AppleRoot, Fixture("ia-search-apple-lode-runner.json"), out long found);

            Assert.That(found, Is.EqualTo(70), "the archive's total, more than the six rows recorded");
            Assert.That(items.Length, Is.EqualTo(6));

            // year and creator fields present.
            MediaCatalogueItem plain = FindByPath(items, "a2_Lode_Runner_1983_Broderbund_cr_Clean_Crack_Band_a");
            Assert.That(plain.Title, Is.EqualTo("Lode Runner"));
            Assert.That(plain.Publisher, Is.EqualTo("Broderbund"));
            Assert.That(plain.Year, Is.EqualTo(1983));

            // No fields: "Championship Lode Runner (1984)(Broderbund)[cr]" is split by the name parser.
            MediaCatalogueItem named = FindByPath(items, "Championship_Lode_Runner_1984_Broderbund_cr");
            Assert.That(named.Title, Is.EqualTo("Championship Lode Runner"));
            Assert.That(named.Publisher, Is.EqualTo("Broderbund"));
            Assert.That(named.Year, Is.EqualTo(1984));
            Assert.That(named.Flags, Is.EqualTo("[cr]"));

            // No fields and no plain year group: the title is left exactly as the archive wrote it,
            // rather than "1986 Mad Man hack" becoming a publisher.
            MediaCatalogueItem hack = FindByPath(items, "Revenge_of_Lode_Runner_1986-Mad_Man_hack");
            Assert.That(hack.Title, Is.EqualTo("Revenge of Lode Runner (1986 Mad Man hack)"));
            Assert.That(hack.Publisher, Is.Empty);
            Assert.That(hack.Year, Is.EqualTo(0));
        }

        [Test]
        public void Search_Dos_ReadsEveryDoc()
        {
            MediaCatalogueItem[] items = InternetArchiveProvider.ParseSearch(DosRoot, Fixture("ia-search-msdos-prince-of-persia.json"), out long found);

            Assert.That(found, Is.EqualTo(10));
            Assert.That(items.Length, Is.EqualTo(5));
            MediaCatalogueItem prince = FindByPath(items, "prince_of_persia_1990");
            Assert.That(prince.Title, Is.EqualTo("Prince of Persia"));
            Assert.That(prince.Publisher, Is.EqualTo("Jordan Mechner"));
            Assert.That(prince.Year, Is.EqualTo(1990));
            // A doc with a year but no creator, and a title with no naming-style groups.
            MediaCatalogueItem pop2 = FindByPath(items, "msdos_Prince_of_Persia_2_-_The_Shadow__The_Flame_1993");
            Assert.That(pop2.Title, Is.EqualTo("Prince of Persia 2 - The Shadow & The Flame"));
            Assert.That(pop2.Publisher, Is.Empty);
            Assert.That(pop2.Year, Is.EqualTo(1993));
        }

        [Test]
        public void Search_EmptyReply_GivesNoItems()
        {
            MediaCatalogueItem[] items = InternetArchiveProvider.ParseSearch(MacRoot, "{}", out long found);

            Assert.That(items.Length, Is.EqualTo(0));
            Assert.That(found, Is.EqualTo(0));
        }

        [Test]
        public void ResolveFiles_Mac_KeepsTheDiskImage_AndPicturesCoverFirst()
        {
            InternetArchiveProvider provider = new InternetArchiveProvider(_transport);
            MediaCatalogueItem item = new MediaCatalogueItem(InternetArchiveProvider.Id, MacRoot, "mac_DarkCastle_1_2", "Dark Castle", string.Empty, 1986, string.Empty, null);
            _transport.OnGet("https://archive.org/metadata/mac_DarkCastle_1_2", FixtureBytes("ia-metadata-mac-dark-castle.json"));

            MediaCatalogueRelease release = provider.ResolveFiles(item);

            Assert.That(_transport.FetchedUrls.Count, Is.EqualTo(1));
            // Of 13 entries, one is software. Out: two derivative thumbnails, the item tile, the
            // torrent (source "metadata") and four "Metadata" files.
            Assert.That(release.Files.Length, Is.EqualTo(1));
            MediaCatalogueFile dsk = release.Files[0];
            Assert.That(dsk.FileName, Is.EqualTo("DarkCastle_1_2.dsk"));
            Assert.That(dsk.Path, Is.EqualTo("mac_DarkCastle_1_2/DarkCastle_1_2.dsk"));
            Assert.That(dsk.SizeBytes, Is.EqualTo(819200), "the size arrives as a string and is parsed");
            Assert.That(dsk.Md5, Is.EqualTo(DarkCastleDskMd5));
            Assert.That(dsk.DownloadUrl, Is.EqualTo("https://archive.org/download/mac_DarkCastle_1_2/DarkCastle_1_2.dsk"));
            Assert.That(dsk.SiteId, Is.EqualTo(InternetArchiveProvider.Id));

            Assert.That(release.Pictures.Length, Is.EqualTo(4));
            Assert.That(release.Pictures[0].FileName, Is.EqualTo("00_coverscreenshot.jpg"));
            for (int i = 0; i < release.Pictures.Length; i++)
            {
                Assert.That(release.Pictures[i].FileName, Does.Not.Contain("_thumb"));
                Assert.That(release.Pictures[i].FileName, Does.Not.StartWith("__ia_thumb"));
            }
        }

        [Test]
        public void ParseMetadata_Apple_KeepsTheDsk()
        {
            MediaCatalogueItem item = new MediaCatalogueItem(InternetArchiveProvider.Id, AppleRoot, "a2_Lode_Runner_1983_Broderbund_cr_Clean_Crack_Band_a", "Lode Runner", "Broderbund", 1983, string.Empty, null);

            MediaCatalogueRelease release = InternetArchiveProvider.ParseMetadata(item, Fixture("ia-metadata-apple-lode-runner.json"));

            Assert.That(release.Files.Length, Is.EqualTo(1));
            Assert.That(release.Files[0].FileName, Is.EqualTo("Lode_Runner_1983_Broderbund_cr_Clean_Crack_Band_a.dsk"));
            Assert.That(release.Files[0].SizeBytes, Is.EqualTo(143360), "a 35-track 16-sector 5.25-inch image");
            Assert.That(release.Pictures[0].FileName, Is.EqualTo("00_coverscreenshot.jpg"));
        }

        [Test]
        public void ParseMetadata_Dos_TheSoftwareIsAZip()
        {
            MediaCatalogueItem item = new MediaCatalogueItem(InternetArchiveProvider.Id, DosRoot, "prince_of_persia_1990", "Prince of Persia", "Jordan Mechner", 1990, string.Empty, null);

            MediaCatalogueRelease release = InternetArchiveProvider.ParseMetadata(item, Fixture("ia-metadata-msdos-prince-of-persia.json"));

            Assert.That(release.Files.Length, Is.EqualTo(1));
            Assert.That(release.Files[0].FileName, Is.EqualTo("prince.zip"));
            Assert.That(release.Files[0].IsZip, Is.True);
            Assert.That(release.Files[0].SizeBytes, Is.EqualTo(367972));
            Assert.That(release.Pictures.Length, Is.EqualTo(5));
        }

        [Test]
        public void Search_AsksOnceMore_AfterAnHttpFailure()
        {
            // Measured 2026-10-31: about 1 in 6 advancedsearch calls answered 502; the same query
            // asked again worked.
            InternetArchiveProvider provider = new InternetArchiveProvider(_transport) { RetryPause = TimeSpan.Zero };
            MediaCatalogueQuery query = new MediaCatalogueQuery("lode runner", 0);
            string url = InternetArchiveProvider.BuildSearchUrl(AppleRoot, query);
            _transport.FailOnce(url, new System.Net.Http.HttpRequestException("502 Bad Gateway"));
            _transport.OnGet(url, FixtureBytes("ia-search-apple-lode-runner.json"));

            MediaCatalogueItem[] items = provider.Search(AppleRoot, query, null);

            Assert.That(_transport.FetchedUrls.Count, Is.EqualTo(2), "asked twice: the failure, then the answer");
            Assert.That(items.Length, Is.EqualTo(InternetArchiveProvider.ParseSearch(AppleRoot, Fixture("ia-search-apple-lode-runner.json"), out _).Length));
        }

        [Test]
        public void Search_AsksOnceMore_AfterAnEmptyBody()
        {
            InternetArchiveProvider provider = new InternetArchiveProvider(_transport) { RetryPause = TimeSpan.Zero };
            MediaCatalogueQuery query = new MediaCatalogueQuery("lode runner", 0);
            string url = InternetArchiveProvider.BuildSearchUrl(AppleRoot, query);
            _transport.ReplyOnce(url, Array.Empty<byte>());
            _transport.OnGet(url, FixtureBytes("ia-search-apple-lode-runner.json"));

            MediaCatalogueItem[] items = provider.Search(AppleRoot, query, null);

            Assert.That(_transport.FetchedUrls.Count, Is.EqualTo(2));
            Assert.That(items.Length, Is.GreaterThan(0));
        }

        [Test]
        public void Search_ASecondFailure_IsReported()
        {
            InternetArchiveProvider provider = new InternetArchiveProvider(_transport) { RetryPause = TimeSpan.Zero };
            MediaCatalogueQuery query = new MediaCatalogueQuery("lode runner", 0);
            string url = InternetArchiveProvider.BuildSearchUrl(AppleRoot, query);
            _transport.FailOnce(url, new System.Net.Http.HttpRequestException("502 Bad Gateway"));
            _transport.OnGet(url, Array.Empty<byte>());

            Assert.That(() => provider.Search(AppleRoot, query, null), Throws.TypeOf<InvalidDataException>(), "an empty body the second time too");
            Assert.That(_transport.FetchedUrls.Count, Is.EqualTo(2), "one retry, never more");
        }

        [Test]
        public void ListsMembersOnTheServer_EverySevenZip_AndOnlyABigZip()
        {
            Assert.That(InternetArchiveProvider.ListsMembersOnTheServer(new MediaCatalogueFile("internetarchive", "a/b.7z", "b.7z", 110455, null, "https://x/b.7z")), Is.True, "a 7z of any size: RetroCore has no 7z reader");
            Assert.That(InternetArchiveProvider.ListsMembersOnTheServer(new MediaCatalogueFile("internetarchive", "a/prince.zip", "prince.zip", 367972, null, "https://x/prince.zip")), Is.False, "a small zip is downloaded whole and opened locally");
            Assert.That(InternetArchiveProvider.ListsMembersOnTheServer(new MediaCatalogueFile("internetarchive", "a/tosec.zip", "tosec.zip", 108L * 1024 * 1024, null, "https://x/tosec.zip")), Is.True, "a TOSEC set: one member of a 100 MB zip");
            Assert.That(InternetArchiveProvider.ListsMembersOnTheServer(new MediaCatalogueFile("internetarchive", "a/game.dsk", "game.dsk", 143360, null, "https://x/game.dsk")), Is.False);
        }

        [Test]
        public void ParseArchiveListing_Tgod_OneMemberWithItsSize_TheFolderRowSkipped()
        {
            // Recorded 2026-10-31: the archive's view of 000134_alley_cat.7z, one disk image and
            // one folder row (no link).
            MediaCatalogueFile[] members = InternetArchiveProvider.ParseArchiveListing("000134-AlleyCat", "000134_alley_cat.7z", Fixture("ia-archive-tgod-alley-cat-7z.html"));

            Assert.That(members.Length, Is.EqualTo(1));
            Assert.That(members[0].FileName, Is.EqualTo("disk1.img"));
            Assert.That(members[0].Path, Is.EqualTo("000134-AlleyCat/000134_alley_cat.7z/000134_alley_cat/disk1.img"), "the member path decoded, under the archive");
            Assert.That(members[0].SizeBytes, Is.EqualTo(184320), "a 360 KB floppy; the .nfo says 180kB booter, the SHA-1 matched on the real download");
            Assert.That(members[0].DownloadUrl, Is.EqualTo("https://archive.org/download/000134-AlleyCat/000134_alley_cat.7z/000134_alley_cat%2Fdisk1.img"), "served out of the 7z by the archive itself");
            Assert.That(members[0].Md5, Is.Null, "the listing carries no checksum");
            Assert.That(members[0].Extension, Is.EqualTo("img"));
        }

        [Test]
        public void ParseArchiveListing_Tosec_DecodesTheMemberPaths()
        {
            // Recorded 2026-10-31: eight inner zips of the Tiki-100 TOSEC set and two folder rows.
            MediaCatalogueFile[] members = InternetArchiveProvider.ParseArchiveListing("Tiki_Data_Kontiki-100_and_Tiki-100_TOSEC_2012_04_23", "Tiki_Data_Kontiki-100_and_Tiki-100_TOSEC_2012_04_23.zip", Fixture("ia-archive-tosec-tiki-zip.html"));

            Assert.That(members.Length, Is.EqualTo(8));
            Assert.That(members[0].FileName, Is.EqualTo("BRAGE v1.3 (1986)(Hannemyr, Gisle)(NO).zip"));
            Assert.That(members[0].Path, Does.StartWith("Tiki_Data_Kontiki-100_and_Tiki-100_TOSEC_2012_04_23/Tiki_Data_Kontiki-100_and_Tiki-100_TOSEC_2012_04_23.zip/Tiki Data Kontiki-100 & Tiki-100 [TOSEC]/"), "%26 is an ampersand, %5B a bracket");
            Assert.That(members[0].SizeBytes, Is.GreaterThan(0));
            for (int i = 0; i < members.Length; i++)
            {
                Assert.That(members[i].IsZip, Is.True, members[i].FileName);
                Assert.That(members[i].DownloadUrl, Does.StartWith("https://archive.org/download/Tiki_Data_Kontiki-100_and_Tiki-100_TOSEC_2012_04_23/"));
            }
        }

        [Test]
        public void ResolveFiles_ASevenZip_ListsItsMembersOnTheArchive()
        {
            // The Good Old Days item: the 7z, its .nfo and a header picture. The 7z is listed on
            // the archive and its disk image joins the files, after the archive files.
            InternetArchiveProvider provider = new InternetArchiveProvider(_transport);
            MediaCatalogueItem item = new MediaCatalogueItem(InternetArchiveProvider.Id, "collection:TGODFloppyCollection", "000134-AlleyCat", "Alley Cat", "Synapse Software", 1984, string.Empty, null);
            _transport.OnGet("https://archive.org/metadata/000134-AlleyCat", FixtureBytes("ia-metadata-tgod-alley-cat.json"));
            _transport.OnGet("https://archive.org/download/000134-AlleyCat/000134_alley_cat.7z/", FixtureBytes("ia-archive-tgod-alley-cat-7z.html"));

            MediaCatalogueRelease release = provider.ResolveFiles(item);

            Assert.That(_transport.FetchedUrls.Count, Is.EqualTo(2), "the metadata, then the one archive listing");
            Assert.That(release.Files.Length, Is.EqualTo(3), "the 7z, the .nfo, and the disk image out of the 7z");
            Assert.That(release.Files[0].FileName, Is.EqualTo("000134_alley_cat.7z"));
            Assert.That(release.Files[1].FileName, Is.EqualTo("000134_alley_cat.7z.nfo"));
            Assert.That(release.Files[2].FileName, Is.EqualTo("disk1.img"));
            Assert.That(release.Files[2].SizeBytes, Is.EqualTo(184320));
            Assert.That(release.Pictures.Length, Is.EqualTo(1));
            Assert.That(release.Pictures[0].FileName, Is.EqualTo("00header.png"));
        }

        [Test]
        public void ResolveFiles_ASmallZip_IsNotListed()
        {
            InternetArchiveProvider provider = new InternetArchiveProvider(_transport);
            MediaCatalogueItem item = new MediaCatalogueItem(InternetArchiveProvider.Id, DosRoot, "prince_of_persia_1990", "Prince of Persia", "Jordan Mechner", 1990, string.Empty, null);
            _transport.OnGet("https://archive.org/metadata/prince_of_persia_1990", FixtureBytes("ia-metadata-msdos-prince-of-persia.json"));

            MediaCatalogueRelease release = provider.ResolveFiles(item);

            Assert.That(_transport.FetchedUrls.Count, Is.EqualTo(1), "a 368 KB zip is downloaded whole; no listing is asked for");
            Assert.That(release.Files.Length, Is.EqualTo(1));
        }

        [Test]
        public void UseParameters_RefusesAny_TheArchiveTakesNone()
        {
            InternetArchiveProvider provider = new InternetArchiveProvider(_transport);
            Dictionary<string, string> none = new Dictionary<string, string>();
            Dictionary<string, string> some = new Dictionary<string, string> { { "index", "x" } };

            Assert.That(() => provider.UseParameters(MacRoot, none), Throws.Nothing);
            Assert.That(() => provider.UseParameters(MacRoot, some), Throws.ArgumentException.With.Message.Contains("index"));
        }

        [Test]
        public void ParseMetadata_UnknownIdentifier_EmptyObject_GivesAnEmptyRelease()
        {
            MediaCatalogueItem item = new MediaCatalogueItem(InternetArchiveProvider.Id, MacRoot, "no_such_item", "x", string.Empty, 0, string.Empty, null);

            MediaCatalogueRelease release = InternetArchiveProvider.ParseMetadata(item, "{}");

            Assert.That(release.Files.Length, Is.EqualTo(0));
            Assert.That(release.Pictures.Length, Is.EqualTo(0));
        }

        [Test]
        public void Browse_IsRefused_TheArchiveHasNoFolderTree()
        {
            InternetArchiveProvider provider = new InternetArchiveProvider(_transport);

            Assert.That((provider.Capabilities & MediaCatalogueCapabilities.Browse) == 0, Is.True);
            Assert.Throws<NotSupportedException>(() => provider.Browse(MacRoot, string.Empty));
            Assert.That(_transport.FetchedUrls.Count, Is.EqualTo(0));
        }

        [Test]
        public void Download_Md5Matches_TheFileGetsItsName()
        {
            InternetArchiveProvider provider = new InternetArchiveProvider(_transport);
            MediaCatalogueFile file = new MediaCatalogueFile(InternetArchiveProvider.Id, "item/abc.dsk", "abc.dsk", 3, AbcMd5, "https://example.invalid/abc.dsk");
            _transport.OnGet(file.DownloadUrl, Encoding.ASCII.GetBytes("abc"));
            string destination = Path.Combine(_workDir, "abc.dsk");

            provider.Download(file, destination, null);

            Assert.That(File.ReadAllText(destination), Is.EqualTo("abc"));
            Assert.That(File.Exists(destination + ".part"), Is.False);
        }

        [Test]
        public void Download_Md5Differs_Throws_AndLeavesNoFileBehind()
        {
            InternetArchiveProvider provider = new InternetArchiveProvider(_transport);
            MediaCatalogueFile file = new MediaCatalogueFile(InternetArchiveProvider.Id, "item/abc.dsk", "abc.dsk", 3, AbcMd5, "https://example.invalid/abc.dsk");
            _transport.OnGet(file.DownloadUrl, Encoding.ASCII.GetBytes("abd"));
            string destination = Path.Combine(_workDir, "abc.dsk");

            InvalidDataException? ex = Assert.Throws<InvalidDataException>(() => provider.Download(file, destination, null));

            Assert.That(ex!.Message, Does.Contain(AbcMd5));
            Assert.That(File.Exists(destination), Is.False, "a damaged copy must never get the final name");
            Assert.That(File.Exists(destination + ".part"), Is.False, "nor be left lying about");
        }

        [Test]
        public void Download_Md5Differs_AnOlderGoodCopyIsKept()
        {
            // The check runs before the rename, so a failed second download cannot replace a good file.
            InternetArchiveProvider provider = new InternetArchiveProvider(_transport);
            MediaCatalogueFile file = new MediaCatalogueFile(InternetArchiveProvider.Id, "item/abc.dsk", "abc.dsk", 3, AbcMd5, "https://example.invalid/abc.dsk");
            _transport.OnGet(file.DownloadUrl, Encoding.ASCII.GetBytes("abd"));
            string destination = Path.Combine(_workDir, "abc.dsk");
            Directory.CreateDirectory(_workDir);
            File.WriteAllText(destination, "abc");

            Assert.Throws<InvalidDataException>(() => provider.Download(file, destination, null));

            Assert.That(File.ReadAllText(destination), Is.EqualTo("abc"));
        }

        [Test]
        public void Registry_Default_HasTheInternetArchive()
        {
            MediaCatalogueRegistry registry = MediaCatalogueRegistry.CreateDefault(_transport, _workDir);

            IMediaCatalogueProvider? ia = registry.Find("internetarchive");

            Assert.That(ia, Is.Not.Null);
            Assert.That(ia!.DisplayName, Is.EqualTo("Internet Archive"));
            Assert.That(registry.Find(WorldOfDragonProvider.Id), Is.Not.Null, "World of Dragon is still there");
        }

        private static string Fixture(string name)
        {
            return File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", name));
        }

        private static byte[] FixtureBytes(string name)
        {
            return File.ReadAllBytes(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", name));
        }

        private static MediaCatalogueItem FindByPath(MediaCatalogueItem[] items, string path)
        {
            for (int i = 0; i < items.Length; i++)
            {
                if (items[i].Path == path)
                {
                    return items[i];
                }
            }
            Assert.Fail("No item with path " + path);
            return null!;
        }
    }
}
