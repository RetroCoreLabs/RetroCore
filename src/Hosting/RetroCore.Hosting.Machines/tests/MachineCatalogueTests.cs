//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Catalogue;
using RetroCore.Hosting.Machines.Tests.Samples;
using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    [TestFixture]
    public sealed class MachineCatalogueTests
    {
        [Test]
        public void Ctor_Deduplicates_Discovery_Paths()
        {
            // Same path listed twice + case-insensitive match → deduped.
            MachineCatalogue cat = new MachineCatalogue(new List<string>
            {
                @"C:\Machines",
                @"C:\machines",          // same, different case
                @"C:\Machines",          // exact duplicate
            });

            Assert.That(cat.DiscoveryPaths.Count, Is.EqualTo(1));
            Assert.That(cat.DiscoveryPaths[0], Is.EqualTo(@"C:\Machines"));
        }

        [Test]
        public void Entries_Starts_Empty_Before_Rescan()
        {
            MachineCatalogue cat = new MachineCatalogue(new List<string>());

            Assert.That(cat.Entries, Is.Empty);
        }

        [Test]
        public void Rescan_Picks_Up_Already_Loaded_Test_Assembly()
        {
            // The test assembly is already loaded into AppDomain, so the
            // catalogue should synthesise entries from it without needing any
            // discovery paths.
            MachineCatalogue cat = new MachineCatalogue(new List<string>());

            cat.Rescan();

            Assert.That(cat.FindById("fakez80"), Is.Not.Null, "FakeZ80 should appear via already-loaded scan");
            Assert.That(cat.FindById("fake6502"), Is.Not.Null, "Fake6502 should appear via already-loaded scan");
        }

        [Test]
        public void FindById_Is_CaseInsensitive()
        {
            MachineCatalogue cat = new MachineCatalogue(new List<string>());
            cat.Rescan();

            Assert.That(cat.FindById("FakeZ80"), Is.Not.Null);
            Assert.That(cat.FindById("fakez80"), Is.Not.Null);
            Assert.That(cat.FindById("FAKEZ80"), Is.Not.Null);
        }

        [Test]
        public void FindByDisplayName_Is_CaseInsensitive()
        {
            MachineCatalogue cat = new MachineCatalogue(new List<string>());
            cat.Rescan();

            Assert.That(cat.FindByDisplayName("Fake Z80 Machine"), Is.Not.Null);
            Assert.That(cat.FindByDisplayName("fake z80 machine"), Is.Not.Null);
        }

        [Test]
        public void FindById_Returns_Null_For_Unknown()
        {
            MachineCatalogue cat = new MachineCatalogue(new List<string>());
            cat.Rescan();

            Assert.That(cat.FindById("does-not-exist"), Is.Null);
            Assert.That(cat.FindById(""), Is.Null);
            Assert.That(cat.FindById("   "), Is.Null);
        }

        [Test]
        public void Rescan_With_Nonexistent_Path_Does_Not_Throw()
        {
            string nonexistent = Path.Combine(Path.GetTempPath(), "nonexistent-" + System.Guid.NewGuid().ToString("N"));

            MachineCatalogue cat = new MachineCatalogue(new List<string> { nonexistent });

            Assert.DoesNotThrow(() => cat.Rescan());
        }

        [Test]
        public void OnChanged_Fires_Only_When_Entries_Differ()
        {
            MachineCatalogue cat = new MachineCatalogue(new List<string>());

            int fired = 0;
            cat.OnChanged += _ => fired++;

            cat.Rescan();
            Assert.That(fired, Is.EqualTo(1), "First rescan produces new entries → one fire");

            cat.Rescan();
            Assert.That(fired, Is.EqualTo(1), "Second rescan yields identical set → no fire");
        }

        [Test]
        public void CreateDefault_Composes_Expected_Chain()
        {
            // No --machines-path passed; the exe-dir + user-documents entries
            // should still land (env var is hostile to test, skip its check).
            MachineCatalogue cat = MachineCatalogue.CreateDefault(null);

            Assert.That(cat.DiscoveryPaths.Count, Is.GreaterThanOrEqualTo(1),
                "Default chain should always have at least exe-dir/Machines");
        }

        [Test]
        public void CreateDefault_Respects_CommandLine_Paths_First()
        {
            string explicitPath = Path.Combine(Path.GetTempPath(), "explicit-machines");

            MachineCatalogue cat = MachineCatalogue.CreateDefault(new[] { explicitPath });

            Assert.That(cat.DiscoveryPaths[0], Is.EqualTo(explicitPath),
                "Command-line path must appear first in the chain");
        }
    }
}
