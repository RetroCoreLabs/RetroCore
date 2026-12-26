//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Net.Http;

using RetroCore.Abstractions.Machines;
using RetroCore.Media.Catalogue.Ratings;
using RetroCore.Media.Catalogue.Tests.Fakes;

using NUnit.Framework;

namespace RetroCore.Media.Catalogue.Tests
{
    /// <summary>
    /// The ratings database fetched by the program itself: when it is due, what a failure does,
    /// the switch that turns it off, and that the 109 MB download is not left on the disk.
    /// </summary>
    /// <remarks>
    /// Ronny, 2026-10-31, on LaunchBox ratings: "either autodownload or skip". The fake transport
    /// answers the download link with a zip of the real LaunchBox excerpt in
    /// <c>Fixtures/launchbox-metadata-excerpt.xml</c>.
    /// </remarks>
    [TestFixture]
    public sealed class MediaRatingsFetchTests
    {
        private const string Url = "https://gamesdb.launchbox-app.com/Metadata.zip";

        private static readonly DateTime Start = new DateTime(2026, 10, 31, 12, 0, 0, DateTimeKind.Utc);

        private string _home = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _home = Path.Combine(Path.GetTempPath(), "RetroCoreRatingsFetchTests", Guid.NewGuid().ToString("N"));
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
        public void ShippedMetadata_NamesLaunchBox_WithItsDownloadLink_AndAutoDownloadOn()
        {
            MediaMetadata shipped = MediaMetadata.LoadShipped();

            Assert.That(shipped.TryGetRatingsDatabase("launchbox", out MediaRatingsDatabase? db), Is.True);
            Assert.That(db!.DownloadUrl, Is.EqualTo(Url));
            Assert.That(db.AutoDownload, Is.True);
            Assert.That(db.RefreshDays, Is.EqualTo(30));
            Assert.That(db.RetryHours, Is.EqualTo(24));
        }

        [Test]
        public void RatingsDatabases_SurviveWritingAndReading_AndAUserEntryReplacesTheShippedOne()
        {
            MediaMetadata shipped = MediaMetadata.Parse(Json(true));
            MediaMetadata again = MediaMetadata.Parse(shipped.ToJson());
            Assert.That(again.TryGetRatingsDatabase("launchbox", out MediaRatingsDatabase? db), Is.True);
            Assert.That(db!.DownloadUrl, Is.EqualTo(Url));
            Assert.That(db.RefreshDays, Is.EqualTo(30));
            Assert.That(db.RetryHours, Is.EqualTo(24));

            MediaMetadata user = MediaMetadata.Parse("{ \"ratingsDatabases\": [ { \"id\": \"launchbox\", \"download\": \"" + Url + "\", \"autoDownload\": false } ] }");
            shipped.LayOver(user);
            Assert.That(shipped.TryGetRatingsDatabase("launchbox", out db), Is.True);
            Assert.That(db!.AutoDownload, Is.False, "the user switched fetching off");
        }

        [Test]
        public void NeverFetched_FetchesImportsAndDeletesTheZip_AndWritesTheState()
        {
            FakeTransport transport = Transport();
            MediaCatalogueRegistry registry = Registry(transport);
            MediaCatalogueService service = Service(registry, true);

            MediaRatingsFetchResult result = service.EnsureRatings(false, Start, null);

            Assert.That(result, Is.EqualTo(MediaRatingsFetchResult.Imported));
            Assert.That(transport.FetchedUrls, Is.EqualTo(new[] { Url }));
            Assert.That(service.Ratings, Is.Not.Null, "the new file is read without making the service again");
            Assert.That(service.Ratings!.Entries.Count, Is.EqualTo(19));
            string folder = MediaRatingsFetchState.DirectoryFor(_home, "launchbox");
            Assert.That(File.Exists(Path.Combine(folder, "Metadata.zip")), Is.False, "the download is not kept");
            Assert.That(File.Exists(Path.Combine(folder, "Metadata.zip.part")), Is.False);
            MediaRatingsFetchState state = MediaRatingsFetchState.Load(_home, "launchbox");
            Assert.That(state.LastSuccessUtc, Is.EqualTo(Start));
            Assert.That(state.LastError, Is.Empty);
        }

        [Test]
        public void FetchedCopy_IsNotFetchedAgain_UntilItsRefreshDaysHavePassed()
        {
            FakeTransport transport = Transport();
            MediaCatalogueService service = Service(Registry(transport), true);
            Assert.That(service.EnsureRatings(false, Start, null), Is.EqualTo(MediaRatingsFetchResult.Imported));

            Assert.That(service.EnsureRatings(false, Start.AddDays(29), null), Is.EqualTo(MediaRatingsFetchResult.NotDue));
            Assert.That(transport.FetchedUrls.Count, Is.EqualTo(1));

            Assert.That(service.EnsureRatings(false, Start.AddDays(30), null), Is.EqualTo(MediaRatingsFetchResult.Imported));
            Assert.That(transport.FetchedUrls.Count, Is.EqualTo(2));
        }

        [Test]
        public void FailedFetch_IsAnErrorLine_AndWaitsItsRetryHours_BeforeTryingAgain()
        {
            FakeTransport transport = Transport();
            transport.FailOnce(Url, new HttpRequestException("503 Service Unavailable"));
            MediaCatalogueRegistry registry = Registry(transport);
            MediaCatalogueService service = Service(registry, true);

            Assert.That(service.EnsureRatings(false, Start, null), Is.EqualTo(MediaRatingsFetchResult.Failed));
            // Read the log before Ratings: reading Ratings adds its own "No ratings file yet" line.
            MediaCatalogueActivity[] log = registry.Activity.Snapshot();
            Assert.That(service.Ratings, Is.Null, "releases are listed without ratings");
            Assert.That(log[log.Length - 1].Level, Is.EqualTo(MediaCatalogueActivityLevel.Error));
            Assert.That(log[log.Length - 1].Detail, Does.Contain("503"));
            Assert.That(MediaRatingsFetchState.Load(_home, "launchbox").LastError, Does.Contain("503"));
            Assert.That(File.Exists(Path.Combine(MediaRatingsFetchState.DirectoryFor(_home, "launchbox"), "Metadata.zip.part")), Is.False);

            Assert.That(service.EnsureRatings(false, Start.AddHours(23), null), Is.EqualTo(MediaRatingsFetchResult.NotDue));
            Assert.That(transport.FetchedUrls.Count, Is.EqualTo(1));

            Assert.That(service.EnsureRatings(false, Start.AddHours(24), null), Is.EqualTo(MediaRatingsFetchResult.Imported));
            Assert.That(transport.FetchedUrls.Count, Is.EqualTo(2));
            Assert.That(MediaRatingsFetchState.Load(_home, "launchbox").LastError, Is.Empty);
        }

        [Test]
        public void AutoDownloadOff_FetchesNothingByItself_ButDownloadNowStillFetches()
        {
            FakeTransport transport = Transport();
            MediaCatalogueService service = Service(Registry(transport), false);

            Assert.That(service.EnsureRatings(false, Start, null), Is.EqualTo(MediaRatingsFetchResult.Off));
            Assert.That(transport.FetchedUrls, Is.Empty);

            Assert.That(service.EnsureRatings(true, Start, null), Is.EqualTo(MediaRatingsFetchResult.Imported));
            Assert.That(transport.FetchedUrls.Count, Is.EqualTo(1));
        }

        [Test]
        public void RegistryWithoutATransport_IsOff()
        {
            MediaCatalogueRegistry registry = new MediaCatalogueRegistry { CacheDirectory = _home };
            MediaCatalogueService service = Service(registry, true);

            Assert.That(service.EnsureRatings(true, Start, null), Is.EqualTo(MediaRatingsFetchResult.Off));
        }

        private MediaCatalogueRegistry Registry(FakeTransport transport)
        {
            return new MediaCatalogueRegistry { CacheDirectory = _home, Transport = transport };
        }

        private MediaCatalogueService Service(MediaCatalogueRegistry registry, bool autoDownload)
        {
            MediaCatalogueService service = new MediaCatalogueService(registry, typeof(C64Like), _home);
            service.Metadata = MediaMetadata.Parse(Json(autoDownload));
            return service;
        }

        private static string Json(bool autoDownload)
        {
            return "{ \"ratingsDatabases\": [ { \"id\": \"launchbox\", \"name\": \"LaunchBox Games Database\", \"download\": \"" + Url + "\", \"autoDownload\": "
                + (autoDownload ? "true" : "false") + ", \"refreshDays\": 30, \"retryHours\": 24 } ],"
                + " \"platforms\": [ { \"name\": \"C64\", \"machines\": [ \"c64\" ], \"cpu\": \"6510\", \"ratings\": { \"launchbox\": \"Commodore 64\" } } ] }";
        }

        private FakeTransport Transport()
        {
            string xml = Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "launchbox-metadata-excerpt.xml");
            string zip = Path.Combine(_home, "fixture.zip");
            using (System.IO.Compression.ZipArchive z = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
            {
                System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(z, xml, "Metadata.xml");
            }
            FakeTransport transport = new FakeTransport();
            transport.OnGet(Url, File.ReadAllBytes(zip));
            return transport;
        }

        [Machine(Id = "c64")]
        private sealed class C64Like
        {
        }
    }
}
