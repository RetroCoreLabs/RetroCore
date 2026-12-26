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

using RetroCore.Abstractions.Media;
using RetroCore.Media.Catalogue.Tests.Fakes;

using NUnit.Framework;

namespace RetroCore.Media.Catalogue.Tests
{
    /// <summary>
    /// The activity log, and the rule that one failing site never stops the others: a search,
    /// an index build and an update check go on with the next site, and the failure is in the
    /// log with its site, root and exception.
    /// </summary>
    [TestFixture]
    public sealed class MediaCatalogueActivityTests
    {
        private const string Down = "down";

        private const string Up = "up";

        private ScriptedProvider _down = new ScriptedProvider(Down);

        private ScriptedProvider _up = new ScriptedProvider(Up);

        private MediaCatalogueService _service = null!;

        private string _home = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _home = Path.Combine(Path.GetTempPath(), "RetroCoreActivityTests", Guid.NewGuid().ToString("N"));
            _down = new ScriptedProvider(Down) { Failure = new HttpRequestException("Response status code does not indicate success: 403 (Forbidden).") };
            _up = new ScriptedProvider(Up)
            {
                Items = new[] { new MediaCatalogueItem(Up, "root-up", "a", "Alpha", "Acme", 1984, string.Empty, null) },
            };
            MediaCatalogueRegistry registry = new MediaCatalogueRegistry();
            registry.Add(_down);
            registry.Add(_up);
            registry.UseShippedSources(TestShippedSources.For(typeof(TwoSiteMachine), new MediaSourceDeclaration(Down, "root-down", string.Empty), new MediaSourceDeclaration(Up, "root-up", string.Empty)));
            _service = new MediaCatalogueService(registry, typeof(TwoSiteMachine), _home);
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
        public void Search_AFailingSite_DoesNotStopTheNext_AndIsLogged()
        {
            List<MediaCatalogueActivity> failures = new List<MediaCatalogueActivity>();

            MediaCatalogueItem[] hits = _service.Search(new MediaCatalogueQuery("alpha", 0), null, null, failures);

            Assert.That(_down.Calls, Is.EqualTo(1));
            Assert.That(_up.Calls, Is.EqualTo(1), "the site after the failing one is still asked");
            Assert.That(hits.Length, Is.EqualTo(1));
            Assert.That(failures.Count, Is.EqualTo(1));
            Assert.That(failures[0].Level, Is.EqualTo(MediaCatalogueActivityLevel.Error));
            Assert.That(failures[0].SiteId, Is.EqualTo(Down));
            Assert.That(failures[0].Root, Is.EqualTo("root-down"));
            Assert.That(failures[0].Detail, Does.StartWith("HttpRequestException: ").And.Contains("403"));
            Assert.That(_service.Activity.ErrorCount, Is.EqualTo(1));
            MediaCatalogueActivity[] lines = _service.Activity.Snapshot();
            Assert.That(lines[lines.Length - 1].SiteId, Is.EqualTo(Up));
            Assert.That(lines[lines.Length - 1].Message, Does.Contain("1 release(s)"));
        }

        [Test]
        public void BuildIndexes_AFailingSite_DoesNotStopTheNext_AndEveryNewStageIsALine()
        {
            List<MediaCatalogueActivity> failures = new List<MediaCatalogueActivity>();
            MediaCatalogueItem[] last = Array.Empty<MediaCatalogueItem>();

            _service.BuildIndexes(null, soFar => last = soFar, failures);

            Assert.That(_up.Calls, Is.EqualTo(1));
            Assert.That(last.Length, Is.EqualTo(1), "the working site's releases still reach the host");
            Assert.That(failures.Count, Is.EqualTo(1));
            int progressLines = 0;
            MediaCatalogueActivity[] lines = _service.Activity.Snapshot();
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Level == MediaCatalogueActivityLevel.Progress && lines[i].SiteId == Up)
                {
                    progressLines++;
                }
            }
            Assert.That(progressLines, Is.EqualTo(2), "page 1 is reported twice and written once; page 2 once");
        }

        [Test]
        public void CheckForUpdates_AFailingSite_DoesNotStopTheNext()
        {
            List<MediaCatalogueActivity> failures = new List<MediaCatalogueActivity>();

            int changes = _service.CheckForUpdates(false, null, failures);

            Assert.That(changes, Is.EqualTo(1));
            Assert.That(failures.Count, Is.EqualTo(1));
            Assert.That(failures[0].Message, Does.Contain("quick check"));
        }

        [Test]
        public void ResolveFiles_StillThrowsForTheCaller_AndTheLogKeepsIt()
        {
            MediaCatalogueItem item = new MediaCatalogueItem(Down, "root-down", "x", "Gone", string.Empty, 0, string.Empty, null);

            Assert.Throws<HttpRequestException>(() => _service.ResolveFiles(item));
            Assert.That(_service.Activity.ErrorCount, Is.EqualTo(1));
            Assert.That(_service.Activity.Snapshot()[0].Message, Does.Contain("Gone"));
        }

        [Test]
        public void Log_KeepsTheNewestLines_AndCountsEveryError()
        {
            MediaCatalogueActivityLog log = new MediaCatalogueActivityLog(3);
            int raised = 0;
            log.OnActivityAdded += _ => raised++;
            for (int i = 0; i < 5; i++)
            {
                log.Add(MediaCatalogueActivityLevel.Error, "s", "r", "line " + i);
            }

            MediaCatalogueActivity[] lines = log.Snapshot();
            Assert.That(lines.Length, Is.EqualTo(3));
            Assert.That(lines[0].Message, Is.EqualTo("line 2"), "oldest kept first");
            Assert.That(lines[2].Message, Is.EqualTo("line 4"));
            Assert.That(log.ErrorCount, Is.EqualTo(5), "dropped errors still count");
            Assert.That(raised, Is.EqualTo(5));
            log.Clear();
            Assert.That(log.Count, Is.EqualTo(0));
            Assert.That(log.ErrorCount, Is.EqualTo(0));
        }

        [Test]
        public void Describe_WalksTheInnerExceptions()
        {
            Exception e = new InvalidOperationException("outer", new IOException("inner"));
            Assert.That(MediaCatalogueActivityLog.Describe(e), Is.EqualTo("InvalidOperationException: outer <- IOException: inner"));
        }

        [Test]
        public void TheAppRegistry_WritesToTheSharedLog_ATestRegistryToItsOwn()
        {
            MediaCatalogueRegistry own = MediaCatalogueRegistry.CreateDefault(new FakeTransport(), Path.Combine(_home, "Cache"));
            Assert.That(own.Activity, Is.Not.SameAs(MediaCatalogueActivityLog.Shared));
            own.UseActivityLog(MediaCatalogueActivityLog.Shared);
            Assert.That(own.Activity, Is.SameAs(MediaCatalogueActivityLog.Shared));
        }

        /// <summary>
        /// A machine type the test gives a failing site first and a working site second.
        /// </summary>
        private sealed class TwoSiteMachine
        {
        }
    }
}
