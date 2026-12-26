//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Media.Catalogue.Tests
{
    /// <summary>
    /// The archive naming style, with the exact names seen on World of Dragon on 2026-10-31.
    /// </summary>
    [TestFixture]
    public sealed class MediaFileNameParserTests
    {
        [Test]
        public void DragonCassetteName_YieldsTitleYearPublisherAndFlags()
        {
            MediaFileNameParser.ParsedName p = MediaFileNameParser.Parse("Monsters & Magic (1983)(Dragon Data Ltd)[!].cas", stripExtension: true);

            Assert.That(p.Title, Is.EqualTo("Monsters & Magic"));
            Assert.That(p.Year, Is.EqualTo(1983));
            Assert.That(p.Publisher, Is.EqualTo("Dragon Data Ltd"));
            Assert.That(p.Flags, Is.EqualTo("[!]"));
        }

        [Test]
        public void CocoZipName_SkipsTandyCatalogueNumber_AndKeepsAlternateFlag()
        {
            MediaFileNameParser.ParsedName p = MediaFileNameParser.Parse("A Mazing World of Malcom Mortar (1987) (26-3160) (ZCT Systems) [a1].zip", stripExtension: true);

            Assert.That(p.Title, Is.EqualTo("A Mazing World of Malcom Mortar"));
            Assert.That(p.Year, Is.EqualTo(1987));
            Assert.That(p.Publisher, Is.EqualTo("ZCT Systems"));
            Assert.That(p.Flags, Is.EqualTo("[a1]"));
        }

        [Test]
        public void NameWithVersionDot_IsNotMistakenForAnExtension()
        {
            MediaFileNameParser.ParsedName p = MediaFileNameParser.Parse("CCTools 1.0 (coco 3).zip", stripExtension: true);

            Assert.That(p.Title, Is.EqualTo("CCTools 1.0"));
            Assert.That(p.Year, Is.EqualTo(0));
            Assert.That(p.Publisher, Is.EqualTo("coco 3"));
        }

        [Test]
        public void FolderName_IsTitleOnly()
        {
            MediaFileNameParser.ParsedName p = MediaFileNameParser.Parse("Monsters & Magic", stripExtension: false);

            Assert.That(p.Title, Is.EqualTo("Monsters & Magic"));
            Assert.That(p.Year, Is.EqualTo(0));
            Assert.That(p.Publisher, Is.EqualTo(string.Empty));
            Assert.That(p.Flags, Is.EqualTo(string.Empty));
        }

        [Test]
        public void TwoFlagGroups_AreBothKept()
        {
            MediaFileNameParser.ParsedName p = MediaFileNameParser.Parse("Game (1984)(Pub)[a][cr].cas", stripExtension: true);

            Assert.That(p.Flags, Is.EqualTo("[a][cr]"));
        }

        [Test]
        public void OutOfRangeNumberInParentheses_IsNotAYear()
        {
            MediaFileNameParser.ParsedName p = MediaFileNameParser.Parse("Thing (2600)(Maker).cas", stripExtension: true);

            Assert.That(p.Year, Is.EqualTo(0));
            // The first non-year group is taken as the publisher, so "2600" lands there.
            Assert.That(p.Publisher, Is.EqualTo("2600"));
        }
    }
}
