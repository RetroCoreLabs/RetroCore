//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Debugger.Symbols.Internal;
using NUnit.Framework;

namespace RetroCore.Debugger.Symbols.Tests.Internal
{
    /// <summary>
    /// (file, line) → PC lookups + range queries. Covers nearest-line
    /// resolution, multi-PC-per-line, and out-of-range behaviour.
    /// </summary>
    [TestFixture]
    public class SourceLineIndexTests
    {
        // File id 0 = main.c with these (line, pc) pairs:
        //   line 10 → pc 0x1000
        //   line 12 → pc 0x1004
        //   line 12 → pc 0x1010   (second basic block on same line)
        //   line 15 → pc 0x1018
        //   line 20 → pc 0x1024
        // File id 1 = empty.
        private static SourceLineIndex MakeIndex()
        {
            Dictionary<uint, SourceLineIndex.Row[]> byFile = new Dictionary<uint, SourceLineIndex.Row[]>
            {
                [0u] = new[]
                {
                    new SourceLineIndex.Row(10, 0x1000u),
                    new SourceLineIndex.Row(12, 0x1004u),
                    new SourceLineIndex.Row(12, 0x1010u),
                    new SourceLineIndex.Row(15, 0x1018u),
                    new SourceLineIndex.Row(20, 0x1024u),
                },
            };
            return new SourceLineIndex(byFile);
        }

        [Test]
        public void TryFindNearest_ExactLineMatch_ReturnsExact()
        {
            bool ok = MakeIndex().TryFindNearest(0u, 12, out uint pc, out int resolved, out int diff);
            Assert.That(ok, Is.True);
            Assert.That(pc, Is.EqualTo(0x1004u), "first row at line 12 wins (lower-bound)");
            Assert.That(resolved, Is.EqualTo(12));
            Assert.That(diff, Is.EqualTo(0));
        }

        [Test]
        public void TryFindNearest_BetweenLines_ResolvesToNext()
        {
            bool ok = MakeIndex().TryFindNearest(0u, 13, out uint pc, out int resolved, out int diff);
            Assert.That(ok, Is.True);
            Assert.That(pc, Is.EqualTo(0x1018u));
            Assert.That(resolved, Is.EqualTo(15));
            Assert.That(diff, Is.EqualTo(2));
        }

        [Test]
        public void TryFindNearest_AboveLast_ReturnsFalse()
        {
            bool ok = MakeIndex().TryFindNearest(0u, 999, out _, out _, out _);
            Assert.That(ok, Is.False);
        }

        [Test]
        public void TryFindNearest_UnknownFile_ReturnsFalse()
        {
            bool ok = MakeIndex().TryFindNearest(99u, 10, out _, out _, out _);
            Assert.That(ok, Is.False);
        }

        [Test]
        public void FindAll_LineWithSinglePc_ReturnsOne()
        {
            IReadOnlyList<uint> pcs = MakeIndex().FindAll(0u, 10);
            Assert.That(pcs, Has.Count.EqualTo(1));
            Assert.That(pcs[0], Is.EqualTo(0x1000u));
        }

        [Test]
        public void FindAll_LineWithMultiplePcs_ReturnsAll()
        {
            IReadOnlyList<uint> pcs = MakeIndex().FindAll(0u, 12);
            Assert.That(pcs, Has.Count.EqualTo(2));
            Assert.That(pcs[0], Is.EqualTo(0x1004u));
            Assert.That(pcs[1], Is.EqualTo(0x1010u));
        }

        [Test]
        public void FindAll_NoMatch_ReturnsEmpty()
        {
            Assert.That(MakeIndex().FindAll(0u, 11), Is.Empty);
        }

        [Test]
        public void GetRange_OverlapsThreeLines_ReturnsAllInRange()
        {
            System.ReadOnlySpan<SourceLineIndex.Row> rows = MakeIndex().GetRange(0u, 12, 15);
            // line 12 ×2, line 15 ×1 = 3 rows
            Assert.That(rows.Length, Is.EqualTo(3));
        }

        [Test]
        public void GetRange_OutsideRange_ReturnsEmpty()
        {
            Assert.That(MakeIndex().GetRange(0u, 30, 40).Length, Is.EqualTo(0));
        }
    }
}
