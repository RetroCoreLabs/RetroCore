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

using RetroCore.Media.Catalogue.Providers;
using RetroCore.Media.Catalogue.Tests.Fakes;

using NUnit.Framework;

namespace RetroCore.Media.Catalogue.Tests
{
    /// <summary>
    /// The Sites window's Find button: a pasted address is read once and the shape that reads it
    /// is chosen by what is in it, on the real pages the shapes were made for.
    /// </summary>
    [TestFixture]
    public sealed class MediaSiteFinderTests
    {
        private const string Stairway = "https://www.stairwaytohell.com/bbc/archive/diskimages/reclist.php?sort=name&filter=.zip";

        private const string SidecartA = "https://ataristdb.sidecartridge.com/db/a.csv";

        private const string Djupdal = "https://www.djupdal.org/tiki/program/disk/";

        private const string AsimovIndex = "https://mirrors.apple2.org.za/ftp.apple.asimov.net/site_files.txt";

        private FakeTransport _transport = new FakeTransport();

        [SetUp]
        public void SetUp()
        {
            _transport = new FakeTransport();
        }

        [Test]
        public void Find_StairwayToHell_IsAListPageOfLinks()
        {
            Serve(Stairway, "listpage-stairwaytohell-reclist-excerpt.html");

            MediaSiteProbe probe = new MediaSiteFinder(_transport).Find(Stairway);

            Assert.That(probe.Found, Is.True, probe.Explanation + probe.Error);
            Assert.That(probe.SiteId, Is.EqualTo(ListPageProvider.Id));
            Assert.That(probe.Root, Is.EqualTo(Stairway));
            Assert.That(probe.Parameters, Is.Empty, "everything is found again from the page, nothing needs saving");
            Assert.That(probe.Count, Is.EqualTo(21));
            Assert.That(probe.Sample.Length, Is.EqualTo(MediaSiteFinder.SampleSize));
            Assert.That(probe.Explanation, Does.Contain("page of links"));
            Assert.That(_transport.FetchedUrls, Is.EqualTo(new[] { Stairway }), "one request");
        }

        [Test]
        public void Find_SidecarTridge_IsCsv_AndSaysWhichColumnsItUses()
        {
            Serve(SidecartA, "listpage-sidecartridge-a.csv");

            MediaSiteProbe probe = new MediaSiteFinder(_transport).Find(SidecartA);

            Assert.That(probe.SiteId, Is.EqualTo(ListPageProvider.Id));
            Assert.That(probe.Count, Is.EqualTo(158));
            Assert.That(probe.Sample[0].Title, Is.EqualTo("A 320"));
            Assert.That(probe.Explanation, Does.Contain("semicolons").And.Contain("column 6").And.Contain("column 1"));
            Assert.That(probe.Explanation, Does.Contain("Files are under"), "it says how to point the paths elsewhere");
        }

        [Test]
        public void Find_AWebFolderListing_IsAFolderIndex()
        {
            Serve(Djupdal, "folderindex-djupdal-disk.html");

            MediaSiteProbe probe = new MediaSiteFinder(_transport).Find(Djupdal);

            Assert.That(probe.SiteId, Is.EqualTo(FolderIndexProvider.Id));
            Assert.That(probe.Root, Is.EqualTo(Djupdal));
            Assert.That(probe.Sample.Length, Is.GreaterThan(0));
            Assert.That(probe.Explanation, Does.StartWith("A web folder listing"));
        }

        [Test]
        public void Find_ATextFileOfPaths_IsAFolderIndexReadFromThatIndex()
        {
            Serve(AsimovIndex, "folderindex-asimov-site_files.txt");

            MediaSiteProbe probe = new MediaSiteFinder(_transport).Find(AsimovIndex);

            Assert.That(probe.SiteId, Is.EqualTo(FolderIndexProvider.Id), probe.Explanation);
            Assert.That(probe.Root, Is.EqualTo("https://mirrors.apple2.org.za/ftp.apple.asimov.net/"));
            Assert.That(probe.Parameters[FolderIndexProvider.IndexParameter], Is.EqualTo(AsimovIndex));
            Assert.That(probe.Count, Is.GreaterThan(0));
        }

        [Test]
        public void Find_AnInternetArchiveDetailsPage_IsThatCollection()
        {
            MediaSiteProbe probe = new MediaSiteFinder(_transport).Find("https://archive.org/details/softwarelibrary_c64");

            Assert.That(probe.SiteId, Is.EqualTo(InternetArchiveProvider.Id));
            Assert.That(probe.Root, Is.EqualTo("collection:softwarelibrary_c64"));
        }

        [Test]
        public void Find_NothingFits_SaysWhy()
        {
            _transport.OnGet("https://plain.example/about.html", Encoding.UTF8.GetBytes("<html><body><a href=\"contact.html\">Contact</a></body></html>"));
            MediaSiteFinder finder = new MediaSiteFinder(_transport);

            MediaSiteProbe page = finder.Find("https://plain.example/about.html");
            MediaSiteProbe typed = finder.Find("not an address");

            Assert.That(page.Found, Is.False);
            Assert.That(page.Explanation, Does.Contain("links no media files"));
            Assert.That(typed.Found, Is.False);
            Assert.That(typed.Explanation, Does.Contain("http"));
        }

        [Test]
        public void Preview_ListPageWithSettings_UsesThem_AndChangesNoProvider()
        {
            Serve(SidecartA, "listpage-sidecartridge-a.csv");
            Dictionary<string, string> settings = new Dictionary<string, string> { { "base", "https://ataristdb.sidecartridge.com/" }, { "group", "5" }, { "pages", " " } };

            MediaSiteProbe probe = new MediaSiteFinder(_transport).Preview(ListPageProvider.Id, SidecartA, settings);

            Assert.That(probe.Error, Is.Empty);
            Assert.That(probe.Sample[0].Publisher, Is.EqualTo("AUTOMATION"));
            Assert.That(probe.Sample[0].SingleFile!.DownloadUrl, Is.EqualTo("https://ataristdb.sidecartridge.com/AUTOMATION/A_093.ST"));
            Assert.That(probe.Parameters.ContainsKey("pages"), Is.False, "an empty setting is not saved");
            Assert.That(probe.Explanation, Does.Contain("group in column 5"));
        }

        [Test]
        public void Preview_ABadSetting_IsReportedNotThrown()
        {
            MediaSiteProbe probe = new MediaSiteFinder(_transport).Preview(ListPageProvider.Id, SidecartA, new Dictionary<string, string> { { "path", "sixth" } });

            Assert.That(probe.Found, Is.False);
            Assert.That(probe.Error, Does.Contain("column number"));
        }

        [Test]
        public void CheckSettings_SaysWhatTheShapeRefuses_AndFetchesNothing()
        {
            Assert.That(MediaSiteFinder.CheckSettings(ListPageProvider.Id, SidecartA, new Dictionary<string, string> { { "group", "5" } }), Is.Null);
            Assert.That(MediaSiteFinder.CheckSettings(ListPageProvider.Id, SidecartA, new Dictionary<string, string> { { "colour", "red" } }), Does.Contain("does not take \"colour\""));
            Assert.That(MediaSiteFinder.CheckSettings(FolderIndexProvider.Id, "https://f.example/", new Dictionary<string, string> { { "pause", "a while" } }), Does.Contain("pause"));
            Assert.That(MediaSiteFinder.CheckSettings("nosuchshape", "x", new Dictionary<string, string>()), Does.Contain("No shape"));
        }

        [Test]
        public void ParametersOf_EveryShapeThatTakesSettings()
        {
            Assert.That(MediaSiteFinder.ParametersOf(ListPageProvider.Id).Length, Is.EqualTo(9));
            Assert.That(MediaSiteFinder.ParametersOf(FolderIndexProvider.Id).Length, Is.EqualTo(4));
            Assert.That(MediaSiteFinder.ParametersOf(DemozooProvider.Id)[0].Name, Is.EqualTo("apikey"));
            Assert.That(MediaSiteFinder.ParametersOf(InternetArchiveProvider.Id), Is.Empty);

            // Every name the window offers is one the shape takes.
            Dictionary<string, string> all = new Dictionary<string, string>();
            MediaSiteParameter[] list = MediaSiteFinder.ParametersOf(ListPageProvider.Id);
            for (int i = 0; i < list.Length; i++)
            {
                all[list[i].Name] = string.Empty;
            }
            Assert.DoesNotThrow(() => ListPageSettings.FromParameters("r", all));
        }

        private void Serve(string url, string fixture)
        {
            _transport.OnGet(url, Encoding.UTF8.GetBytes(File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", fixture))));
        }
    }
}
