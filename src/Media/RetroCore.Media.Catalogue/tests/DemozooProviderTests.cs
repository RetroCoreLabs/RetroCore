//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;

using RetroCore.Abstractions.Media;
using RetroCore.Media.Catalogue.Providers;
using RetroCore.Media.Catalogue.Tests.Fakes;

using NUnit.Framework;

namespace RetroCore.Media.Catalogue.Tests
{
    /// <summary>
    /// The Demozoo provider on pages recorded from the live API on 2026-10-31: the first and the
    /// last page of the Commodore 64 demo list (15 950 productions, 160 pages), and the detail of
    /// production 6309 (Edge of Disgrace) with its four download links and 36 screenshots.
    /// </summary>
    [TestFixture]
    public sealed class DemozooProviderTests
    {
        private const string Root = "platform=3&production_type=1";

        private const string Page2Url = "https://demozoo.org/api/v1/productions/?format=json&page=2&platform=3&production_type=1&supertype=production";

        private string _cache = string.Empty;

        private FakeTransport _transport = new FakeTransport();

        [SetUp]
        public void SetUp()
        {
            _cache = Path.Combine(Path.GetTempPath(), "RetroCoreDemozooTests", Guid.NewGuid().ToString("N"));
            _transport = new FakeTransport();
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_cache))
            {
                Directory.Delete(_cache, recursive: true);
            }
        }

        [Test]
        public void ParsePage_FirstPage_HundredProductionsTheCountAndTheNextPage()
        {
            MediaCatalogueItem[] items = DemozooProvider.ParsePage(Root, Fixture("demozoo-productions-c64-demos-page1.json"), out long count, out string? next);
            Assert.That(items.Length, Is.EqualTo(100));
            Assert.That(count, Is.EqualTo(15950));
            Assert.That(next, Is.EqualTo(Page2Url));
            // Production 41514 is titled "?" by Padua, 19 September 1998.
            Assert.That(items[1].Path, Is.EqualTo("41514"));
            Assert.That(items[1].Title, Is.EqualTo("?"));
            Assert.That(items[1].Publisher, Is.EqualTo("Padua"));
            Assert.That(items[1].Year, Is.EqualTo(1998));
            Assert.That(items[1].Category, Is.EqualTo("Demo"));
            // Two groups are joined with a comma.
            Assert.That(items[3].Publisher, Is.EqualTo("Booze Design, Oneway"));
            Assert.That(items[0].Publisher, Is.Empty, "a production with no author nick has no publisher");
        }

        [Test]
        public void ParsePage_LastPage_HasNoNextPage()
        {
            MediaCatalogueItem[] items = DemozooProvider.ParsePage(Root, Fixture("demozoo-productions-c64-demos-page160.json"), out long count, out string? next);
            Assert.That(items.Length, Is.EqualTo(50));
            Assert.That(count, Is.EqualTo(15950));
            Assert.That(next, Is.Null);
            Assert.That(items[49].Title, Is.EqualTo("氣 - Qi"));
            Assert.That(items[49].Publisher, Is.EqualTo("Hoaxers"));
            Assert.That(items[49].Year, Is.EqualTo(2015));
        }

        [Test]
        public void ParseDetail_EdgeOfDisgrace_SceneOrgBecomesGet_CsdbIsLeftOut_ScreenshotsArePictures()
        {
            MediaCatalogueItem item = new MediaCatalogueItem(DemozooProvider.Id, Root, "6309", "Edge of Disgrace", "Booze Design", 2008, string.Empty, null, null, null, "Demo");
            MediaCatalogueRelease release = DemozooProvider.ParseDetail(item, Fixture("demozoo-production-6309.json"));
            Assert.That(release.Files.Length, Is.EqualTo(2), "two CSDb links of four are left out");
            Assert.That(release.Files[0].DownloadUrl, Is.EqualTo("http://conspiracy.hu/temp/EdgeOfDisgrace.zip"));
            Assert.That(release.Files[0].FileName, Is.EqualTo("EdgeOfDisgrace.zip"));
            Assert.That(release.Files[1].DownloadUrl, Is.EqualTo("https://files.scene.org/get/parties/2008/x08/c64/demo/edge_of_disgrace.zip"));
            Assert.That(release.Pictures.Length, Is.EqualTo(36));
        }

        [TestCase("https://files.scene.org/view/parties/2008/x08/c64/demo/edge_of_disgrace.zip", "https://files.scene.org/get/parties/2008/x08/c64/demo/edge_of_disgrace.zip")]
        [TestCase("https://csdb.dk/release/download.php?id=91085", null)]
        [TestCase("ftp://ftp.example.org/a.zip", null)]
        [TestCase("http://conspiracy.hu/temp/EdgeOfDisgrace.zip", "http://conspiracy.hu/temp/EdgeOfDisgrace.zip")]
        public void UsableDownloadUrl(string link, string? expected)
        {
            Assert.That(DemozooProvider.UsableDownloadUrl(link), Is.EqualTo(expected));
        }

        [TestCase("platform=3")]
        [TestCase("platform=3&production_type=1")]
        [TestCase("production_type=13&platform=55")]
        public void CheckRoot_TakesPlatformAndType(string root)
        {
            Assert.DoesNotThrow(() => DemozooProvider.CheckRoot(root));
        }

        [TestCase("")]
        [TestCase("platform=c64")]
        [TestCase("platform=3&title=Edge")]
        [TestCase("platfrom=3")]
        public void CheckRoot_RefusesWhatTheSiteWouldIgnore(string root)
        {
            Assert.Throws<ArgumentException>(() => DemozooProvider.CheckRoot(root));
        }

        [Test]
        public void UseParameters_TakesTheKey_AndSendsItInTheQuery()
        {
            DemozooProvider provider = NewProvider();
            provider.UseParameters(Root, new Dictionary<string, string> { ["apikey"] = "k+1" });
            _transport.OnGet(DemozooProvider.FirstPageUrl(Root) + "&api_key=k%2B1", FixtureBytes("demozoo-productions-c64-demos-page160.json"));
            provider.BuildIndex(Root, null, null);
            Assert.That(_transport.FetchedUrls[0], Does.EndWith("&api_key=k%2B1"));
        }

        [Test]
        public void UseParameters_RefusesAnythingButTheKey()
        {
            DemozooProvider provider = NewProvider();
            Assert.Throws<ArgumentException>(() => provider.UseParameters(Root, new Dictionary<string, string> { ["index"] = "x" }));
        }

        [Test]
        public void BuildIndex_FollowsNextUntilItIsNull()
        {
            // The recorded first page names page 2 as next; the fake answers that URL with the
            // recorded last page (no next), so the walk is two fetches and 150 productions.
            DemozooProvider provider = NewProvider();
            _transport.OnGet(DemozooProvider.FirstPageUrl(Root), FixtureBytes("demozoo-productions-c64-demos-page1.json"));
            _transport.OnGet(Page2Url, FixtureBytes("demozoo-productions-c64-demos-page160.json"));
            int calls = 0;
            int last = 0;
            provider.BuildIndex(Root, null, items =>
            {
                calls++;
                last = items.Length;
            });
            Assert.That(_transport.FetchedUrls.Count, Is.EqualTo(2));
            Assert.That(calls, Is.EqualTo(2), "one partial list per page");
            Assert.That(last, Is.EqualTo(150));
            MediaCatalogueItem[] hits = provider.Search(Root, new MediaCatalogueQuery("booze", 0), null);
            Assert.That(hits.Length, Is.GreaterThanOrEqualTo(1));
            Assert.That(hits[0].Publisher, Does.Contain("Booze Design"));
        }

        [Test]
        public void Index_IsReadBackFromDisk_WithoutTheNetwork()
        {
            DemozooProvider first = NewProvider();
            _transport.OnGet(DemozooProvider.FirstPageUrl(Root), FixtureBytes("demozoo-productions-c64-demos-page160.json"));
            first.BuildIndex(Root, null, null);

            FakeTransport silent = new FakeTransport();
            DemozooProvider second = new DemozooProvider(silent, _cache) { PagePause = TimeSpan.Zero };
            MediaCatalogueItem[] hits = second.Search(Root, new MediaCatalogueQuery("Hoaxers", 0), null);
            Assert.That(silent.FetchedUrls, Is.Empty);
            Assert.That(hits.Length, Is.EqualTo(1));
            Assert.That(hits[0].Title, Is.EqualTo("氣 - Qi"));
            Assert.That(hits[0].Category, Is.EqualTo("Demo"), "the kind is kept in the index");
            Assert.That(second.IndexCheckedAtUtc(Root), Is.Not.Null);
        }

        [Test]
        public void ARefusalWithoutAKey_SaysHowToGetOne()
        {
            DemozooProvider provider = NewProvider();
            _transport.FailOnce(DemozooProvider.FirstPageUrl(Root), new HttpRequestException("403 Forbidden"));
            InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => provider.BuildIndex(Root, null, null))!;
            Assert.That(ex.Message, Does.Contain("apikey"));
        }

        [Test]
        public void Registry_KnowsDemozoo()
        {
            MediaCatalogueRegistry registry = MediaCatalogueRegistry.CreateDefault(_transport, _cache);
            Assert.That(registry.Find(DemozooProvider.Id), Is.InstanceOf<DemozooProvider>());
        }

        [Test]
        public void Registry_AUserEntryForAShippedSource_AddsItsKey()
        {
            // The user puts the key on an entry with the same site and root as the shipped one;
            // the shipped source is listed once, and its requests carry the key.
            string sourcesPath = Path.Combine(_cache, "online-sources.json");
            Directory.CreateDirectory(_cache);
            OnlineSourcesFile file = new OnlineSourcesFile(sourcesPath);
            string machineId = MediaCatalogueRegistry.MachineIdOf(typeof(DemozooMachine));
            file.Put(new OnlineSourcesFile.Entry(machineId, DemozooProvider.Id, Root, "my key", true, new Dictionary<string, string> { { "apikey", "abc" } }));
            MediaCatalogueRegistry registry = MediaCatalogueRegistry.CreateDefault(_transport, _cache);
            registry.UseShippedSources(TestShippedSources.For(typeof(DemozooMachine), new MediaSourceDeclaration(DemozooProvider.Id, Root, "Demozoo: C64 demos")));
            registry.UseUserSources(file);

            List<string> problems = new List<string>();
            MediaCatalogueSource[] sources = registry.GetSourcesFor(typeof(DemozooMachine), problems);

            Assert.That(problems, Is.Empty);
            Assert.That(sources.Length, Is.EqualTo(1), "the user entry adds to the shipped source, it is not a second one");
            Assert.That(sources[0].Origin, Is.EqualTo(MediaCatalogueSourceOrigin.BuiltIn));
            Assert.That(sources[0].Parameters["apikey"], Is.EqualTo("abc"));
            _transport.OnGet(DemozooProvider.FirstPageUrl(Root) + "&api_key=abc", FixtureBytes("demozoo-productions-c64-demos-page160.json"));
            sources[0].Provider.BuildIndex(Root, null, null);
            Assert.That(_transport.FetchedUrls[0], Does.EndWith("&api_key=abc"));
        }

        [Test]
        public void Registry_ASiteValue_ReachesTheShippedSource_AndAUserEntryKeyWins()
        {
            // --demozoo-key and the preferences line arrive as a value for the whole site.
            MediaCatalogueRegistry registry = MediaCatalogueRegistry.CreateDefault(_transport, _cache);
            registry.UseShippedSources(TestShippedSources.For(typeof(DemozooMachine), new MediaSourceDeclaration(DemozooProvider.Id, Root, "Demozoo: C64 demos")));
            registry.UseSiteParameter(DemozooProvider.Id, DemozooProvider.ApiKeyParameter, "site-key");

            MediaCatalogueSource[] sources = registry.GetSourcesFor(typeof(DemozooMachine), null);

            Assert.That(sources.Length, Is.EqualTo(1));
            Assert.That(sources[0].Parameters["apikey"], Is.EqualTo("site-key"));
            _transport.OnGet(DemozooProvider.FirstPageUrl(Root) + "&api_key=site-key", FixtureBytes("demozoo-productions-c64-demos-page160.json"));
            sources[0].Provider.BuildIndex(Root, null, null);
            Assert.That(_transport.FetchedUrls[0], Does.EndWith("&api_key=site-key"));

            // A key in the user's entry for the same site and root is not overruled.
            Directory.CreateDirectory(_cache);
            OnlineSourcesFile file = new OnlineSourcesFile(Path.Combine(_cache, "online-sources.json"));
            file.Put(new OnlineSourcesFile.Entry(MediaCatalogueRegistry.MachineIdOf(typeof(DemozooMachine)), DemozooProvider.Id, Root, "my key", true, new Dictionary<string, string> { { "apikey", "entry-key" } }));
            registry.UseUserSources(file);
            Assert.That(registry.GetSourcesFor(typeof(DemozooMachine), null)[0].Parameters["apikey"], Is.EqualTo("entry-key"));

            // And an empty value takes the site value away.
            registry.UseUserSources(new OnlineSourcesFile(Path.Combine(_cache, "none.json")));
            registry.UseSiteParameter(DemozooProvider.Id, DemozooProvider.ApiKeyParameter, string.Empty);
            Assert.That(registry.GetSourcesFor(typeof(DemozooMachine), null)[0].Parameters.ContainsKey("apikey"), Is.False);
        }

        [Test]
        [NonParallelizable]
        public void HostSiteValue_GoesOnlyIntoARegistryThatTakesIt()
        {
            // The app's own registry (CreateDefault() takes the host values); a registry a test
            // builds does not, so a real key set by the host is never sent from a test.
            MediaCatalogueRegistry.SetHostSiteParameter(DemozooProvider.Id, DemozooProvider.ApiKeyParameter, "host-key");
            try
            {
                MediaCatalogueRegistry plain = MediaCatalogueRegistry.CreateDefault(_transport, _cache);
                plain.UseShippedSources(TestShippedSources.For(typeof(DemozooMachine), new MediaSourceDeclaration(DemozooProvider.Id, Root, "Demozoo: C64 demos")));
                MediaCatalogueRegistry app = MediaCatalogueRegistry.CreateDefault(_transport, _cache);
                app.UseShippedSources(TestShippedSources.For(typeof(DemozooMachine), new MediaSourceDeclaration(DemozooProvider.Id, Root, "Demozoo: C64 demos")));
                app.UseHostSiteParameters();

                Assert.That(plain.GetSourcesFor(typeof(DemozooMachine), null)[0].Parameters.ContainsKey("apikey"), Is.False);
                Assert.That(app.GetSourcesFor(typeof(DemozooMachine), null)[0].Parameters["apikey"], Is.EqualTo("host-key"));
            }
            finally
            {
                MediaCatalogueRegistry.SetHostSiteParameter(DemozooProvider.Id, DemozooProvider.ApiKeyParameter, null);
            }
        }

        [Test]
        public void AKeyGivenForOneRoot_ServesTheOthers()
        {
            DemozooProvider provider = NewProvider();
            provider.UseParameters(Root, new Dictionary<string, string> { ["apikey"] = "abc" });
            const string Intros = "platform=3&production_type=4";
            _transport.OnGet(DemozooProvider.FirstPageUrl(Intros) + "&api_key=abc", FixtureBytes("demozoo-productions-c64-demos-page160.json"));
            provider.BuildIndex(Intros, null, null);
            Assert.That(_transport.FetchedUrls[0], Does.EndWith("&api_key=abc"));
        }

        private DemozooProvider NewProvider()
        {
            return new DemozooProvider(_transport, _cache) { PagePause = TimeSpan.Zero };
        }

        private static string Fixture(string name)
        {
            return File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", name), Encoding.UTF8);
        }

        private static byte[] FixtureBytes(string name)
        {
            return File.ReadAllBytes(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", name));
        }

        /// <summary>
        /// A machine type the test gives one Demozoo source, as the shipped list gives a real machine.
        /// </summary>
        private sealed class DemozooMachine
        {
        }
    }
}
