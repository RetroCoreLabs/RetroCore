//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.IO;

using RetroCore.Media.Catalogue.Ratings;

using NUnit.Framework;

namespace RetroCore.Media.Catalogue.Tests
{
    /// <summary>
    /// The import run on the real LaunchBox download: every LaunchBox name the shipped metadata
    /// gives must be a platform LaunchBox has, and the time and file sizes are written out.
    /// </summary>
    /// <remarks>
    /// The download is about 110 MB and is not in the repository, so the test runs only by name,
    /// with the zip's path as a test-run parameter:
    /// <code>
    /// dotnet test --filter Name=ImportForMetadata_TheRealDownload_FindsEveryShippedPlatform -- TestRunParameters.Parameter(name="launchboxZip", value="path to Metadata.zip")
    /// </code>
    /// Without the parameter it fails and says so, rather than passing with nothing checked.
    /// </remarks>
    [TestFixture]
    public sealed class LaunchBoxRealDownloadTests
    {
        private const string ZipParameter = "launchboxZip";

        [Test]
        [Explicit("Reads the real 110 MB LaunchBox download, given as the launchboxZip test-run parameter.")]
        public void ImportForMetadata_TheRealDownload_FindsEveryShippedPlatform()
        {
            string? zip = TestContext.Parameters[ZipParameter];
            Assert.That(zip, Is.Not.Null.And.Not.Empty, "give the download as the " + ZipParameter + " test-run parameter");
            Assert.That(File.Exists(zip), Is.True, "no such file: " + zip);
            string cache = Path.Combine(Path.GetTempPath(), "RetroCoreLaunchBoxReal", Guid.NewGuid().ToString("N"));
            try
            {
                MediaRatingsImport result = LaunchBoxRatingsImporter.ImportForMetadata(zip!, MediaMetadata.LoadShipped(), cache);

                long total = 0;
                for (int i = 0; i < result.Platforms.Count; i++)
                {
                    MediaRatingsImport.Platform p = result.Platforms[i];
                    total += p.Bytes;
                    TestContext.Progress.WriteLine(p.Name + ": " + p.Rated.ToString(CultureInfo.InvariantCulture) + " of "
                        + p.Titles.ToString(CultureInfo.InvariantCulture) + " rated, " + (p.Bytes / 1024).ToString(CultureInfo.InvariantCulture) + " KiB");
                }
                TestContext.Progress.WriteLine("Import: " + (result.ElapsedMilliseconds / 1000.0).ToString("0.0", CultureInfo.InvariantCulture)
                    + " s, " + result.Platforms.Count.ToString(CultureInfo.InvariantCulture) + " file(s), "
                    + (total / 1024).ToString(CultureInfo.InvariantCulture) + " KiB in all");
                Assert.That(result.Missing, Is.Empty, "the shipped metadata names a LaunchBox platform that LaunchBox does not have");
                Assert.That(result.Platforms.Count, Is.GreaterThan(0));
            }
            finally
            {
                if (Directory.Exists(cache))
                {
                    Directory.Delete(cache, recursive: true);
                }
            }
        }

        [Test]
        [Explicit("Downloads the real 109 MB LaunchBox Metadata.zip over the network.")]
        public void EnsureRatings_TheRealDownload_FetchesImportsAndDeletesTheZip()
        {
            string cache = Path.Combine(Path.GetTempPath(), "RetroCoreLaunchBoxFetch", Guid.NewGuid().ToString("N"));
            try
            {
                using HttpMediaCatalogueTransport transport = new HttpMediaCatalogueTransport();
                MediaCatalogueRegistry registry = new MediaCatalogueRegistry { CacheDirectory = cache, Transport = transport };
                MediaCatalogueService service = new MediaCatalogueService(registry, typeof(C64Like), cache);
                service.Metadata = MediaMetadata.LoadShipped();
                long started = Environment.TickCount64;

                MediaRatingsFetchResult result = service.EnsureRatings(true, null);

                long ms = Environment.TickCount64 - started;
                MediaCatalogueActivity[] log = registry.Activity.Snapshot();
                for (int i = 0; i < log.Length; i++)
                {
                    TestContext.Progress.WriteLine(log[i].Level + " " + log[i].Message + (log[i].Detail.Length > 0 ? " | " + log[i].Detail : string.Empty));
                }
                TestContext.Progress.WriteLine("Fetch and import: " + (ms / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " s");
                Assert.That(result, Is.EqualTo(MediaRatingsFetchResult.Imported));
                Assert.That(service.Ratings, Is.Not.Null);
                Assert.That(service.Ratings!.Entries.Count, Is.GreaterThan(1000), "LaunchBox has thousands of C64 titles");
                string folder = MediaRatingsFetchState.DirectoryFor(cache, "launchbox");
                Assert.That(File.Exists(Path.Combine(folder, "Metadata.zip")), Is.False, "the download is not kept");
            }
            finally
            {
                if (Directory.Exists(cache))
                {
                    Directory.Delete(cache, recursive: true);
                }
            }
        }

        [RetroCore.Abstractions.Machines.Machine(Id = "c64")]
        private sealed class C64Like
        {
        }
    }
}
