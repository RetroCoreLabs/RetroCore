//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Media;

using NUnit.Framework;

namespace RetroCore.Media.Catalogue.Tests
{
    /// <summary>
    /// The shared sort orders, and the CPU, rating and genre filter groups.
    /// </summary>
    [TestFixture]
    public sealed class MediaReleaseOrderTests
    {
        private static readonly MediaCatalogueItem s_good = Rated("Good", "Games", 1985, 80, 10, "Action");

        private static readonly MediaCatalogueItem s_best = Rated("Best", "Games", 1984, 92, 3, "Action; Puzzle");

        private static readonly MediaCatalogueItem s_goodMoreVotes = Rated("Good Too", "Games", 0, 80, 50, null);

        private static readonly MediaCatalogueItem s_demo = Rated("Demo", "Demos", 1990, 60, 5, null);

        private static readonly MediaCatalogueItem s_unrated = new MediaCatalogueItem("t", "r", "u", "Unrated", string.Empty, 1983, string.Empty, null, null, null, "Games");

        [Test]
        public void Rating_BestFirst_MoreVotesBreaksATie_UnratedLast()
        {
            MediaCatalogueItem[] sorted = MediaReleaseOrder.Sort(new[] { s_unrated, s_good, s_demo, s_best, s_goodMoreVotes }, MediaReleaseSort.Rating);

            Assert.That(Titles(sorted), Is.EqualTo(new[] { "Best", "Good Too", "Good", "Demo", "Unrated" }));
        }

        [Test]
        public void CategoryThenRating_GroupsByCategory_BestFirstInsideEach()
        {
            MediaCatalogueItem[] sorted = MediaReleaseOrder.Sort(new[] { s_good, s_demo, s_unrated, s_best }, MediaReleaseSort.CategoryThenRating);

            Assert.That(Titles(sorted), Is.EqualTo(new[] { "Demo", "Best", "Good", "Unrated" }));
        }

        [Test]
        public void Year_OldestFirst_NoYearLast_AndEqualsKeepTheirOrder()
        {
            MediaCatalogueItem a = Rated("A", "Games", 1985, 10, 1, null);
            MediaCatalogueItem b = Rated("B", "Games", 1985, 10, 1, null);
            MediaCatalogueItem[] sorted = MediaReleaseOrder.Sort(new[] { s_goodMoreVotes, b, s_unrated, a }, MediaReleaseSort.Year);

            Assert.That(Titles(sorted), Is.EqualTo(new[] { "Unrated", "B", "A", "Good Too" }));
        }

        [Test]
        public void AsListed_IsTheSameArray()
        {
            MediaCatalogueItem[] items = { s_good, s_best };

            Assert.That(MediaReleaseOrder.Sort(items, MediaReleaseSort.AsListed), Is.SameAs(items));
        }

        [Test]
        public void Facets_RatingAndGenre_AreCounted_AndFilter_CpuIsLeftOutWhenNoReleaseNamesOne()
        {
            MediaReleaseFilter filter = new MediaReleaseFilter(Row());
            MediaCatalogueItem[] items = { s_good, s_best, s_goodMoreVotes, s_demo, s_unrated };

            MediaReleaseFacets f = filter.Count(items);

            Assert.That(f.Cpus, Is.Empty, "no release names a CPU, so a host shows no CPU group");
            Assert.That(Values(f.Ratings), Is.EqualTo(new[] { "4", "3", "" }));
            Assert.That(f.Ratings[0].Count, Is.EqualTo(3), "80, 80 and 92 are all 4 stars");
            Assert.That(f.Ratings[2].Label, Is.EqualTo("Not rated"));
            Assert.That(f.Genres[0].Value, Is.EqualTo("Action"));
            Assert.That(f.Genres[0].Count, Is.EqualTo(2));

            filter.Set(MediaReleaseFacetGroup.Genre, "Puzzle", true);
            Assert.That(Titles(filter.Apply(items)), Is.EqualTo(new[] { "Best" }));
            filter.Clear();
            filter.Set(MediaReleaseFacetGroup.Rating, "4", true);
            Assert.That(Titles(filter.Apply(items)), Is.EqualTo(new[] { "Good", "Best", "Good Too" }));
            Assert.That(filter.IsSet(MediaReleaseFacetGroup.Rating, "4"), Is.True);
        }

        [Test]
        public void Facets_Cpu_IsCounted_AndFilters()
        {
            MediaReleaseFilter filter = new MediaReleaseFilter(Row());
            MediaCatalogueItem m68000 = WithCpu("Plus", "68000");
            MediaCatalogueItem m68020 = WithCpu("Colour", "68020");
            MediaCatalogueItem[] items = { m68000, m68020, WithCpu("Other", "68000"), s_unrated };

            MediaReleaseFacets f = filter.Count(items);

            Assert.That(Values(f.Cpus), Is.EqualTo(new[] { "68000", "68020", "" }));
            Assert.That(f.Cpus[2].Label, Is.EqualTo("CPU not stated"));
            filter.Set(MediaReleaseFacetGroup.Cpu, "68020", true);
            Assert.That(Titles(filter.Apply(items)), Is.EqualTo(new[] { "Colour" }));
        }

        private static MediaPickRequest Row()
        {
            return new MediaPickRequest(MachineMediaType.Disks, new[] { ".dsk" }, "Floppy disk");
        }

        private static MediaCatalogueItem Rated(string title, string category, int year, double score, int votes, string? genres)
        {
            string[] g = genres == null ? System.Array.Empty<string>() : genres.Split("; ");
            MediaReleaseDetails d = new MediaReleaseDetails(string.Empty, string.Empty, string.Empty, new MediaRating(score, votes, "test", score / 20, title), g);
            return new MediaCatalogueItem("t", "r", title, title, string.Empty, year, string.Empty, null, null, null, category, d);
        }

        private static MediaCatalogueItem WithCpu(string title, string cpu)
        {
            MediaReleaseDetails d = new MediaReleaseDetails("emu", "model", cpu, null, null);
            return new MediaCatalogueItem("t", "r", title, title, string.Empty, 1987, string.Empty, null, null, null, "Games", d);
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

        private static string[] Values(MediaReleaseFacet[] facets)
        {
            string[] v = new string[facets.Length];
            for (int i = 0; i < facets.Length; i++)
            {
                v[i] = facets[i].Value;
            }
            return v;
        }
    }
}
