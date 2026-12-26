//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Media;
using RetroCore.Media.Catalogue.Ratings;

using NUnit.Framework;

namespace RetroCore.Media.Catalogue.Tests
{
    /// <summary>
    /// Ratings: the LaunchBox import read on a real excerpt of its download, the title-and-year
    /// lookup on the spellings that file really has, the index file round trip, and the service
    /// filling releases in from the metadata and the ratings.
    /// </summary>
    /// <remarks>
    /// <c>Fixtures/launchbox-metadata-excerpt.xml</c> is cut from the LaunchBox <c>Metadata.zip</c>
    /// downloaded 2026-10-31: 19 Commodore 64 records and one Atari ST record, with the
    /// <c>GameAlternateName</c> records that point at them. Only <c>Overview</c> was removed; every
    /// value below is as the file has it.
    /// </remarks>
    [TestFixture]
    public sealed class MediaRatingsTests
    {
        private const string C64 = "Commodore 64";

        private string _home = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _home = Path.Combine(Path.GetTempPath(), "RetroCoreRatingsTests", Guid.NewGuid().ToString("N"));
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
        public void Import_KeepsTheAskedPlatform_WithScoreVotesYearGenresAndAlternateNames()
        {
            MediaRatingIndex c64 = ImportC64();

            Assert.That(c64.Entries.Count, Is.EqualTo(19), "the Atari ST Elite is left out");
            MediaRatingEntry elite = Find(c64, "6488");
            Assert.That(elite.Title, Is.EqualTo("Elite"));
            Assert.That(elite.Year, Is.EqualTo(1985), "from ReleaseDate 1985-06-01");
            Assert.That(elite.Rating, Is.Not.Null);
            Assert.That(elite.Rating!.Votes, Is.EqualTo(31));
            Assert.That(elite.Rating.SourceScore, Is.EqualTo(4.33870967741935).Within(1e-12));
            Assert.That(elite.Rating.Score, Is.EqualTo(4.33870967741935 * 20).Within(1e-9), "0 to 5 stars is 0 to 100");
            Assert.That(elite.Genres, Is.EqualTo(new[] { "Construction and Management Simulation", "Flight Simulator", "Shooter" }));

            MediaRatingEntry deathSword = Find(c64, "6384");
            Assert.That(deathSword.Alternates.Length, Is.EqualTo(4));
            Assert.That(deathSword.Alternates, Does.Contain("Barbarian: The Ultimate Warrior"));

            Assert.That(Find(c64, "422551").Rating, Is.Null, "Last Ninja IV has 0 votes: no rating, not a rating of 0");
            Assert.That(Find(c64, "6381").Year, Is.EqualTo(1986), "from ReleaseYear");
        }

        [Test]
        public void TryFind_MatchesTheSpellingsTheSitesUse_AndRefusesWhatIsNotSafe()
        {
            MediaRatingIndex c64 = ImportC64();

            // An alternate name, a year one off.
            Assert.That(Id(c64, "Barbarian: The Ultimate Warrior", 1987), Is.EqualTo("6384"));
            // "The Last Ninja (System 3 Software)" 1987 and "(Ion International)" 1986 are both
            // "lastninja" and both within a year of 1987: the one with more votes (42 against 8) wins.
            Assert.That(Id(c64, "The Last Ninja", 1987), Is.EqualTo("6401"));
            // With no year the two cannot be told apart, so nothing is claimed.
            Assert.That(Id(c64, "Last Ninja, The", 0), Is.Null);
            // A full stop and case are not part of the title.
            Assert.That(Id(c64, "SPY VS. SPY", 1984), Is.EqualTo("6564"));
            // An apostrophe joins: "Ghosts'n Goblins" is "Ghosts 'n Goblins".
            Assert.That(Id(c64, "Ghosts'n Goblins", 0), Is.EqualTo("6381"));
            // The one Elite is 1985; a release dated 1990 is some other Elite.
            Assert.That(Id(c64, "Elite", 1990), Is.Null);
            Assert.That(Id(c64, "Elite", 1985), Is.EqualTo("6488"));
            Assert.That(Id(c64, "Not A Game At All", 1985), Is.Null);
        }

        [Test]
        public void NormaliseTitle_DropsTheLeadingOrTrailingThe_Brackets_Accents_AndPunctuation()
        {
            Assert.That(MediaRatingIndex.NormaliseTitle("The Last Ninja (System 3 Software)"), Is.EqualTo("lastninja"));
            Assert.That(MediaRatingIndex.NormaliseTitle("Last Ninja, The"), Is.EqualTo("lastninja"));
            Assert.That(MediaRatingIndex.NormaliseTitle("Spy Vs. Spy: Volume I & II"), Is.EqualTo("spyvsspyvolumeiandii"));
            Assert.That(MediaRatingIndex.NormaliseTitle("Barbarian: Der Mächtigste Krieger [cr]"), Is.EqualTo("barbariandermachtigstekrieger"));
            Assert.That(MediaRatingIndex.NormaliseTitle("The"), Is.EqualTo("the"), "a title that is only 'the' keeps it");
            Assert.That(MediaRatingIndex.NormaliseTitle("  "), Is.Empty);
        }

        [Test]
        public void SaveAndLoad_GiveTheSameEntries_AtThePathForThePlatform()
        {
            MediaRatingIndex c64 = ImportC64();
            Dictionary<string, MediaRatingIndex> all = new Dictionary<string, MediaRatingIndex> { { C64, c64 } };

            List<string> written = LaunchBoxRatingsImporter.Save(all, _home);

            string path = MediaRatingIndex.PathFor(_home, "launchbox", C64);
            Assert.That(written, Is.EqualTo(new[] { path }));
            Assert.That(path, Does.EndWith(Path.Combine("ratings", "launchbox", "commodore-64.json")));
            MediaRatingIndex back = MediaRatingIndex.Load(path);
            Assert.That(back.Database, Is.EqualTo("launchbox"));
            Assert.That(back.Platform, Is.EqualTo(C64));
            Assert.That(back.Entries.Count, Is.EqualTo(19));
            MediaRatingEntry elite = Find(back, "6488");
            Assert.That(elite.Rating!.Votes, Is.EqualTo(31));
            Assert.That(elite.Rating.Score, Is.EqualTo(86.77).Within(0.005), "scores are kept to two decimals");
            Assert.That(Find(back, "6384").Alternates.Length, Is.EqualTo(4));
            Assert.That(Find(back, "422551").Rating, Is.Null);
            Assert.That(Id(back, "Barbarian: The Ultimate Warrior", 1988), Is.EqualTo("6384"), "the alternates are keys again after loading");
        }

        [Test]
        public void Enrich_FillsInCpuFromTheEmulatorName_AndRatingFromTheIndex_AndCpuFitUsesTheMachine()
        {
            MediaCatalogueService service = new MediaCatalogueService(new MediaCatalogueRegistry(), typeof(MacClassicLike), _home);
            service.Ratings = ImportC64();
            MediaCatalogueItem colour = Item("Shufflepuck", 1989, "vmac-colormac");
            MediaCatalogueItem plus = Item("Dark Castle", 1986, "pce-macplus");
            MediaCatalogueItem rated = Item("Uridium", 1986, string.Empty);
            MediaCatalogueItem plain = Item("Nothing Known", 1990, string.Empty);

            MediaCatalogueItem[] filled = service.Enrich(new[] { colour, plus, rated, plain });

            Assert.That(service.MachineCpu, Is.EqualTo("68000"));
            Assert.That(filled[0].Details.Model, Is.EqualTo("Macintosh II"));
            Assert.That(filled[0].Details.Cpu, Is.EqualTo("68020"));
            Assert.That(service.CpuFit(filled[0]), Is.EqualTo(MediaCpuFit.NeedsLaterCpu), "a Mac II title on a 68000 Mac");
            Assert.That(service.CpuFit(filled[1]), Is.EqualTo(MediaCpuFit.Runs));
            Assert.That(filled[2].Details.Rating, Is.Not.Null);
            Assert.That(filled[2].Details.Rating!.Votes, Is.EqualTo(39));
            Assert.That(filled[2].Details.Genres, Is.EqualTo(new[] { "Shooter" }));
            Assert.That(service.CpuFit(filled[2]), Is.EqualTo(MediaCpuFit.Unknown));
            Assert.That(filled[3], Is.SameAs(plain), "a release nothing is known about is not copied");
            Assert.That(filled[0].Title, Is.EqualTo("Shufflepuck"), "the listing stays as it was");
        }

        [Test]
        public void Enrich_WithNothingToAdd_ReturnsTheSameArray()
        {
            MediaCatalogueService service = new MediaCatalogueService(new MediaCatalogueRegistry(), typeof(MacClassicLike), _home);
            service.Ratings = null;
            MediaCatalogueItem[] items = { Item("A", 1984, string.Empty), Item("B", 1985, "not-in-the-metadata") };

            Assert.That(service.Enrich(items), Is.SameAs(items));
        }

        [Test]
        public void Ratings_WithNoFileYet_IsNull_AndSaysSoInTheActivityLog()
        {
            MediaCatalogueRegistry registry = new MediaCatalogueRegistry { CacheDirectory = _home };
            MediaCatalogueService service = new MediaCatalogueService(registry, typeof(C64Like), _home);

            Assert.That(service.Ratings, Is.Null);
            MediaCatalogueActivity[] log = registry.Activity.Snapshot();
            Assert.That(log.Length, Is.EqualTo(1));
            Assert.That(log[0].Message, Does.Contain("No ratings file yet"));
            Assert.That(log[0].Message, Does.Contain("commodore-64.json"));
        }

        [Test]
        public void Ratings_ReadsTheFileForTheMachinesPlatform()
        {
            LaunchBoxRatingsImporter.Save(new Dictionary<string, MediaRatingIndex> { { C64, ImportC64() } }, _home);
            MediaCatalogueRegistry registry = new MediaCatalogueRegistry { CacheDirectory = _home };
            MediaCatalogueService service = new MediaCatalogueService(registry, typeof(C64Like), _home);

            Assert.That(service.Ratings, Is.Not.Null);
            Assert.That(service.Ratings!.Entries.Count, Is.EqualTo(19));
            MediaCatalogueItem[] filled = service.Enrich(new[] { Item("Paradroid", 1985, string.Empty) });
            Assert.That(filled[0].Details.Rating!.SourceScore, Is.EqualTo(4.1).Within(1e-4));
        }

        [Test]
        public void ImportForMetadata_WritesEachNamedPlatformOnce_CountsTheRated_AndNamesTheMissing()
        {
            string zip = FixtureZip();
            MediaMetadata metadata = MediaMetadata.Parse(
                "{ \"platforms\": [" +
                " { \"name\": \"A\", \"machines\": [ \"c64\" ], \"ratings\": { \"launchbox\": \"Commodore 64\" } }," +
                " { \"name\": \"B\", \"machines\": [ \"c64x\" ], \"ratings\": { \"launchbox\": \"Commodore 64\" } }," +
                " { \"name\": \"C\", \"machines\": [ \"atarist\" ], \"ratings\": { \"launchbox\": \"Atari ST\" } }," +
                " { \"name\": \"D\", \"machines\": [ \"x\" ], \"ratings\": { \"launchbox\": \"No Such Platform\" } }," +
                " { \"name\": \"E\", \"machines\": [ \"y\" ] } ] }");

            MediaRatingsImport result = LaunchBoxRatingsImporter.ImportForMetadata(zip, metadata, _home);

            Assert.That(result.Database, Is.EqualTo("launchbox"));
            Assert.That(result.Platforms.Count, Is.EqualTo(2), "two platforms share Commodore 64: one file");
            MediaRatingsImport.Platform? c64 = null;
            for (int i = 0; i < result.Platforms.Count; i++)
            {
                if (result.Platforms[i].Name == C64)
                {
                    c64 = result.Platforms[i];
                }
            }
            Assert.That(c64, Is.Not.Null);
            MediaRatingIndex expected = ImportC64();
            int rated = 0;
            for (int i = 0; i < expected.Entries.Count; i++)
            {
                if (expected.Entries[i].Rating != null)
                {
                    rated++;
                }
            }
            Assert.That(c64!.Titles, Is.EqualTo(19));
            Assert.That(c64.Rated, Is.EqualTo(rated));
            Assert.That(rated, Is.LessThan(19), "the excerpt holds unrated games too, so the count is not just the titles");
            Assert.That(c64.Path, Is.EqualTo(MediaRatingIndex.PathFor(_home, "launchbox", C64)));
            Assert.That(c64.Bytes, Is.EqualTo(new FileInfo(c64.Path).Length));
            Assert.That(result.Missing, Is.EqualTo(new[] { "No Such Platform" }));
        }

        [Test]
        public void ImportLaunchBoxRatings_LogsEachPlatform_AndTheServiceReadsTheNewFile()
        {
            string zip = FixtureZip();
            MediaCatalogueRegistry registry = new MediaCatalogueRegistry { CacheDirectory = _home };
            MediaCatalogueService service = new MediaCatalogueService(registry, typeof(C64Like), _home);
            service.Metadata = MediaMetadata.Parse(
                "{ \"platforms\": [ { \"name\": \"C64\", \"machines\": [ \"c64\" ], \"cpu\": \"6510\", \"ratings\": { \"launchbox\": \"Commodore 64\" } }," +
                " { \"name\": \"Gone\", \"machines\": [ \"x\" ], \"ratings\": { \"launchbox\": \"No Such Platform\" } } ] }");
            Assert.That(service.Ratings, Is.Null, "nothing imported yet");

            MediaRatingsImport result = service.ImportLaunchBoxRatings(zip);

            Assert.That(result.Platforms.Count, Is.EqualTo(1));
            Assert.That(service.Ratings, Is.Not.Null, "the service reads the file the import wrote, without being made again");
            Assert.That(service.Ratings!.Entries.Count, Is.EqualTo(19));
            Assert.That(service.MachineCpu, Is.EqualTo("6510"), "the metadata the host set is kept");
            MediaCatalogueActivity[] log = registry.Activity.Snapshot();
            bool platformLine = false;
            bool missingLine = false;
            bool doneLine = false;
            for (int i = 0; i < log.Length; i++)
            {
                platformLine |= log[i].Level == MediaCatalogueActivityLevel.Info && log[i].Root == C64 && log[i].Message.Contains("of 19 title(s) rated");
                missingLine |= log[i].Level == MediaCatalogueActivityLevel.Warning && log[i].Root == "No Such Platform";
                doneLine |= log[i].Message.StartsWith("Ratings imported: 1 platform file(s)", StringComparison.Ordinal);
            }
            Assert.That(platformLine, Is.True, "one line per platform written");
            Assert.That(missingLine, Is.True, "a warning for the name LaunchBox does not have");
            Assert.That(doneLine, Is.True);
        }

        [Test]
        public void ImportLaunchBoxRatings_NotTheLaunchBoxZip_IsAnErrorLine_AndThrows()
        {
            string zip = Path.Combine(_home, "other.zip");
            using (System.IO.Compression.ZipArchive z = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
            {
                z.CreateEntry("readme.txt");
            }
            MediaCatalogueRegistry registry = new MediaCatalogueRegistry { CacheDirectory = _home };
            MediaCatalogueService service = new MediaCatalogueService(registry, typeof(C64Like), _home);
            service.Metadata = MediaMetadata.Parse("{ \"platforms\": [ { \"name\": \"C64\", \"machines\": [ \"c64\" ], \"ratings\": { \"launchbox\": \"Commodore 64\" } } ] }");

            Assert.Throws<InvalidDataException>(() => service.ImportLaunchBoxRatings(zip));
            MediaCatalogueActivity[] log = registry.Activity.Snapshot();
            Assert.That(log[log.Length - 1].Level, Is.EqualTo(MediaCatalogueActivityLevel.Error));
            Assert.That(log[log.Length - 1].Message, Is.EqualTo("Importing ratings failed"));
            Assert.That(log[log.Length - 1].Detail, Does.Contain("Metadata.xml"));
        }

        private string FixtureZip()
        {
            string xml = Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "launchbox-metadata-excerpt.xml");
            string zip = Path.Combine(_home, "Metadata.zip");
            using (System.IO.Compression.ZipArchive z = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
            {
                System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(z, xml, "Metadata.xml");
            }
            return zip;
        }

        private static MediaRatingIndex ImportC64()
        {
            string path = Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "launchbox-metadata-excerpt.xml");
            using FileStream xml = File.OpenRead(path);
            Dictionary<string, MediaRatingIndex> all = LaunchBoxRatingsImporter.Import(xml, new[] { C64 });
            Assert.That(all.Count, Is.EqualTo(1));
            return all[C64];
        }

        private static MediaRatingEntry Find(MediaRatingIndex index, string id)
        {
            for (int i = 0; i < index.Entries.Count; i++)
            {
                if (index.Entries[i].SourceId == id)
                {
                    return index.Entries[i];
                }
            }
            throw new AssertionException("no entry " + id);
        }

        private static string? Id(MediaRatingIndex index, string title, int year)
        {
            return index.TryFind(title, year, out MediaRatingEntry? e) ? e!.SourceId : null;
        }

        private static MediaCatalogueItem Item(string title, int year, string emulator)
        {
            MediaReleaseDetails details = new MediaReleaseDetails(emulator, string.Empty, string.Empty, null, null);
            return new MediaCatalogueItem("test", "root", title, title, string.Empty, year, string.Empty, null, null, null, "Games", details);
        }

        [Machine(Id = "macclassic")]
        private sealed class MacClassicLike
        {
        }

        [Machine(Id = "c64")]
        private sealed class C64Like
        {
        }
    }
}
