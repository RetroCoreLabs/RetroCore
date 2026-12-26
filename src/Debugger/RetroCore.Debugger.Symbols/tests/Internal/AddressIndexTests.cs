//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Symbols.Internal;
using NUnit.Framework;

namespace RetroCore.Debugger.Symbols.Tests.Internal
{
    /// <summary>
    /// Binary-search correctness for <see cref="AddressIndex"/>. Edge
    /// cases: empty, single-entry, query below first / above last /
    /// between entries / exact match at boundaries.
    /// </summary>
    [TestFixture]
    public class AddressIndexTests
    {
        // Three symbols at 0x1000, 0x2000, 0x3000 with entry indices 0, 1, 2.
        private static AddressIndex MakeIndex()
            => new AddressIndex(new uint[] { 0x1000u, 0x2000u, 0x3000u }, new int[] { 0, 1, 2 });

        [Test]
        public void Empty_FindNearest_ReturnsMinusOne()
        {
            Assert.That(AddressIndex.Empty.FindNearest(0x1000u), Is.EqualTo(-1));
        }

        [Test]
        public void Empty_TryFindExact_ReturnsFalse()
        {
            Assert.That(AddressIndex.Empty.TryFindExact(0x1000u, out int idx), Is.False);
            Assert.That(idx, Is.EqualTo(-1));
        }

        [Test]
        public void FindNearest_BelowFirstAddress_ReturnsMinusOne()
        {
            AddressIndex i = MakeIndex();
            Assert.That(i.FindNearest(0x0FFFu), Is.EqualTo(-1));
        }

        [Test]
        public void FindNearest_ExactMatchAtFirst_ReturnsFirstEntry()
        {
            Assert.That(MakeIndex().FindNearest(0x1000u), Is.EqualTo(0));
        }

        [Test]
        public void FindNearest_BetweenEntries_ReturnsPrecedingEntry()
        {
            Assert.That(MakeIndex().FindNearest(0x1500u), Is.EqualTo(0));
            Assert.That(MakeIndex().FindNearest(0x2FFFu), Is.EqualTo(1));
        }

        [Test]
        public void FindNearest_AboveLast_ReturnsLastEntry()
        {
            Assert.That(MakeIndex().FindNearest(0xFFFF_FFFFu), Is.EqualTo(2));
        }

        [Test]
        public void TryFindExact_HitAndMiss_BothCorrect()
        {
            AddressIndex i = MakeIndex();
            Assert.That(i.TryFindExact(0x2000u, out int idx), Is.True);
            Assert.That(idx, Is.EqualTo(1));
            Assert.That(i.TryFindExact(0x2001u, out idx), Is.False);
            Assert.That(idx, Is.EqualTo(-1));
        }

        [Test]
        public void Count_MatchesAddressCount()
        {
            Assert.That(MakeIndex().Count, Is.EqualTo(3));
            Assert.That(AddressIndex.Empty.Count, Is.EqualTo(0));
        }
    }
}
