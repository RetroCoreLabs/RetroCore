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
    /// Name → entry-index lookups: ordinal comparison, first-add-wins on
    /// duplicate, empty index behaviour.
    /// </summary>
    [TestFixture]
    public class NameIndexTests
    {
        [Test]
        public void TryGet_KnownName_ReturnsCorrectIndex()
        {
            NameIndex ni = new NameIndex();
            ni.Add("main", 42);
            Assert.That(ni.TryGet("main", out int idx), Is.True);
            Assert.That(idx, Is.EqualTo(42));
        }

        [Test]
        public void TryGet_UnknownName_ReturnsFalse()
        {
            NameIndex ni = new NameIndex();
            ni.Add("main", 42);
            Assert.That(ni.TryGet("nope", out int idx), Is.False);
            Assert.That(idx, Is.EqualTo(0));
        }

        [Test]
        public void Add_DuplicateName_FirstAddWins()
        {
            NameIndex ni = new NameIndex();
            ni.Add("main", 1);
            ni.Add("main", 2);
            Assert.That(ni.TryGet("main", out int idx), Is.True);
            Assert.That(idx, Is.EqualTo(1), "first add wins (libdap reader-priority parity)");
        }

        [Test]
        public void NameCompare_IsCaseSensitive()
        {
            NameIndex ni = new NameIndex();
            ni.Add("Main", 1);
            Assert.That(ni.TryGet("Main", out int hit), Is.True);
            Assert.That(hit, Is.EqualTo(1));
            Assert.That(ni.TryGet("main", out _), Is.False, "ordinal comparison — case-sensitive");
            Assert.That(ni.TryGet("MAIN", out _), Is.False);
        }

        [Test]
        public void Empty_ReturnsFalseForAnyName()
        {
            Assert.That(NameIndex.Empty.TryGet("anything", out int idx), Is.False);
            Assert.That(idx, Is.EqualTo(0));
            Assert.That(NameIndex.Empty.Count, Is.EqualTo(0));
        }
    }
}
