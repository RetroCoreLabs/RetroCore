//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Media;

using NUnit.Framework;

namespace RetroCore.Media.Catalogue.Tests
{
    /// <summary>
    /// The picker filters: the kind word each release gets, the counted values per group, and
    /// which releases pass when values are ticked.
    /// </summary>
    [TestFixture]
    public sealed class MediaReleaseFilterTests
    {
        private static MediaPickRequest TapeRow()
        {
            Dictionary<string, MachineMediaType> map = new Dictionary<string, MachineMediaType>
            {
                { "cas", MachineMediaType.Tapes },
                { "dsk", MachineMediaType.Disks },
                { "rom", MachineMediaType.Cartridges },
            };
            return new MediaPickRequest(MachineMediaType.Tapes, new[] { ".cas" }, "Cassette tape", new MediaTypeMap(map));
        }

        private static MediaCatalogueItem Item(string title, string publisher, int year, string category, string[]? ext)
        {
            return new MediaCatalogueItem("site", "root", "root/" + title, title, publisher, year, string.Empty, null, ext, null, category);
        }

        private static MediaCatalogueItem[] Sample()
        {
            return new[]
            {
                Item("Tape One", "Microdeal", 1983, "Games", new[] { "cas" }),
                Item("Tape Two", "Microdeal", 1984, "Games", new[] { "cas" }),
                Item("Disk One", "Dragon Data", 1983, "Applications", new[] { "dsk" }),
                Item("Cart One", "Dragon Data", 1982, "Games", new[] { "rom" }),
                Item("Zip One", "", 1991, "", new[] { "zip" }),
                Item("Unknown", "", 0, "", null),
            };
        }

        [Test]
        public void KindOf_NamesTheKindFromTheMachineAndSaysWhetherTheRowTakesIt()
        {
            MediaPickRequest row = TapeRow();
            MediaCatalogueItem[] items = Sample();
            Assert.That(MediaReleaseFilter.KindOf(row, items[0], out bool f0), Is.EqualTo("Tape"));
            Assert.That(f0, Is.True);
            Assert.That(MediaReleaseFilter.KindOf(row, items[2], out bool f2), Is.EqualTo("Disk"));
            Assert.That(f2, Is.False, "a disk on a tape row");
            Assert.That(MediaReleaseFilter.KindOf(row, items[3], out bool f3), Is.EqualTo("Cartridge"));
            Assert.That(f3, Is.False);
            Assert.That(MediaReleaseFilter.KindOf(row, items[4], out bool f4), Is.EqualTo(MediaReleaseFilter.KindZip));
            Assert.That(f4, Is.True, "a zip might hold a tape");
            Assert.That(MediaReleaseFilter.KindOf(row, items[5], out bool f5), Is.EqualTo(MediaReleaseFilter.KindNotLookedAt));
            Assert.That(f5, Is.False);
        }

        [Test]
        public void Count_GivesEveryGroupItsValuesWithCounts_InTheDisplayOrder()
        {
            MediaReleaseFilter filter = new MediaReleaseFilter(TapeRow());
            MediaReleaseFacets facets = filter.Count(Sample());

            Assert.That(Values(facets.Kinds), Is.EqualTo(new[] { "Disk", "Tape", "Cartridge", "zip", "?" }), "kinds in the fixed order");
            Assert.That(facets.Kinds[1].Count, Is.EqualTo(2));
            Assert.That(facets.Kinds[4].Label, Is.EqualTo("Not looked at yet"));

            Assert.That(Values(facets.Categories), Is.EqualTo(new[] { "Games", "Applications", "" }), "most first, not stated last");
            Assert.That(facets.Categories[0].Count, Is.EqualTo(3));
            Assert.That(facets.Categories[2].Label, Is.EqualTo("Not stated"));

            Assert.That(Values(facets.Publishers), Is.EqualTo(new[] { "Dragon Data", "Microdeal", "" }), "equal counts alphabetical, not stated last");

            Assert.That(Values(facets.Decades), Is.EqualTo(new[] { "1980", "1990", "0" }), "oldest first, unknown year last");
            Assert.That(facets.Decades[0].Label, Is.EqualTo("1980s"));
            Assert.That(facets.Decades[0].Count, Is.EqualTo(4));
        }

        [Test]
        public void Apply_OrInsideAGroup_AndBetweenGroups()
        {
            MediaReleaseFilter filter = new MediaReleaseFilter(TapeRow());
            MediaCatalogueItem[] items = Sample();
            Assert.That(filter.IsEmpty, Is.True);
            Assert.That(filter.Apply(items), Is.SameAs(items), "nothing ticked passes the list through");

            filter.SetKind("Tape", true);
            filter.SetKind("Cartridge", true);
            Assert.That(Titles(filter.Apply(items)), Is.EqualTo(new[] { "Tape One", "Tape Two", "Cart One" }), "Tape or Cartridge");

            filter.SetPublisher("Microdeal", true);
            Assert.That(Titles(filter.Apply(items)), Is.EqualTo(new[] { "Tape One", "Tape Two" }), "and Microdeal");

            filter.Set(MediaReleaseFacetGroup.Decade, "1980", true);
            filter.SetDecade(1980, false);
            filter.SetDecade(1990, true);
            Assert.That(filter.Apply(items).Length, Is.EqualTo(0), "and the 1990s: none");
            Assert.That(filter.IsSet(MediaReleaseFacetGroup.Decade, "1990"), Is.True);

            filter.Clear();
            Assert.That(filter.IsEmpty, Is.True);
            filter.SetCategory(string.Empty, true);
            Assert.That(Titles(filter.Apply(items)), Is.EqualTo(new[] { "Zip One", "Unknown" }), "the empty value picks releases with no category");
        }

        private static string[] Values(MediaReleaseFacet[] facets)
        {
            string[] v = new string[facets.Length];
            for (int i = 0; i < facets.Length; i++)
            {
                v[i] = facets[i].Value;
            }
            return v;
        }

        private static string[] Titles(MediaCatalogueItem[] items)
        {
            string[] t = new string[items.Length];
            for (int i = 0; i < items.Length; i++)
            {
                t[i] = items[i].Title;
            }
            return t;
        }
    }
}
