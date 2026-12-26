//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Diagnostics;
using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// Pins the bus-neutral activity model every bus activity viewer paints from: how positions
    /// fold into cells, what a record does, how heat fades, which kind dominates, and that the
    /// hand-off ring drops the oldest samples rather than blocking the bus.
    /// </summary>
    [TestFixture]
    public class BusActivityMapTests
    {
        private sealed class ListSink : IBusActivityRecentSink
        {
            public readonly List<BusActivitySample> Samples = new List<BusActivitySample>();
            public void Add(BusActivitySample sample) { Samples.Add(sample); }
        }

        [Test]
        public void SmallExtentGetsOneCellPerPosition()
        {
            BusActivityMap map = new BusActivityMap(0x10000);
            Assert.That(map.CellCount, Is.EqualTo(65536));
            Assert.That(map.Shift, Is.EqualTo(0));
            Assert.That(map.PositionsPerCell, Is.EqualTo(1UL));
        }

        [Test]
        public void LargeExtentFoldsByAPowerOfTwo()
        {
            BusActivityMap map = new BusActivityMap(0x1000000);
            Assert.That(map.Shift, Is.EqualTo(8), "16 MB into 64 K cells is 256 bytes per cell");
            Assert.That(map.CellCount, Is.EqualTo(65536));
            Assert.That(map.CellOf(0x1234), Is.EqualTo(0x12));
            Assert.That(map.FirstPositionOf(0x12), Is.EqualTo(0x1200UL));
            Assert.That(map.CellOf(0xFFFFFFFF), Is.EqualTo(65535), "positions past the extent land in the last cell");
        }

        [Test]
        public void TinyExtentHasAsManyCellsAsPositions()
        {
            BusActivityMap map = new BusActivityMap(8);
            Assert.That(map.CellCount, Is.EqualTo(8));
            Assert.That(map.Shift, Is.EqualTo(0));
        }

        [Test]
        public void RecordCountsHitsSetsHeatAndTotals()
        {
            BusActivityMap map = new BusActivityMap(0x100);
            map.Record(0x40, BusActivityKind.Read);
            map.Record(0x40, BusActivityKind.Read);
            map.Record(0x40, BusActivityKind.Write);

            Assert.That(map.HitsAt(0x40, BusActivityKind.Read), Is.EqualTo(2U));
            Assert.That(map.HitsAt(0x40, BusActivityKind.Write), Is.EqualTo(1U));
            Assert.That(map.HitsAt(0x40, (int)(BusActivityKind.Read | BusActivityKind.Write)), Is.EqualTo(3UL));
            Assert.That(map.Heat[0x40], Is.EqualTo(BusActivityMap.FullHeat));
            Assert.That(map.Heat[0x41], Is.EqualTo(0));
            Assert.That(map.TotalOf(BusActivityKind.Read), Is.EqualTo(2));
            Assert.That(map.TotalRecords, Is.EqualTo(3));
            Assert.That(map.LastKind(0x40), Is.EqualTo(BusActivityKind.Write));
        }

        [Test]
        public void AMultiBitMaskRecordsNothing()
        {
            BusActivityMap map = new BusActivityMap(0x100);
            map.Record(0, BusActivityKind.Read | BusActivityKind.Write);
            Assert.That(map.TotalRecords, Is.EqualTo(0));
        }

        [Test]
        public void DecayFadesToZeroAndNoLower()
        {
            BusActivityMap map = new BusActivityMap(0x100);
            map.Record(5, BusActivityKind.Execute);
            map.Decay(100);
            Assert.That(map.Heat[5], Is.EqualTo(155));
            map.Decay(200);
            Assert.That(map.Heat[5], Is.EqualTo(0));
            Assert.That(map.HitsAt(5, BusActivityKind.Execute), Is.EqualTo(1U), "decay fades the glow, not the count");
        }

        [Test]
        public void DominantKindHonoursTheMaskAndBreaksTiesOnTheLastKind()
        {
            BusActivityMap map = new BusActivityMap(0x100);
            map.Record(7, BusActivityKind.Read);
            map.Record(7, BusActivityKind.Read);
            map.Record(7, BusActivityKind.Write);

            Assert.That(map.DominantKind(7, (int)(BusActivityKind.Read | BusActivityKind.Write)), Is.EqualTo(BusActivityKind.Read));
            Assert.That(map.DominantKind(7, (int)BusActivityKind.Write), Is.EqualTo(BusActivityKind.Write), "a mask that hides reads leaves the write");
            Assert.That(map.DominantKind(7, (int)BusActivityKind.Execute), Is.EqualTo(BusActivityKind.None));

            map.Record(7, BusActivityKind.Write);
            Assert.That(map.DominantKind(7, (int)(BusActivityKind.Read | BusActivityKind.Write)), Is.EqualTo(BusActivityKind.Write),
                "two reads, two writes: the kind recorded last wins the tie");
        }

        [Test]
        public void ClearForgetsEverything()
        {
            BusActivityMap map = new BusActivityMap(0x100);
            map.Record(1, BusActivityKind.Dma);
            map.Clear();
            Assert.That(map.TotalRecords, Is.EqualTo(0));
            Assert.That(map.Heat[1], Is.EqualTo(0));
            Assert.That(map.LastKind(1), Is.EqualTo(BusActivityKind.None));
        }

        [Test]
        public void KindIndexRoundTrips()
        {
            for (int i = 0; i < BusActivityKinds.Count; i++)
            {
                Assert.That(BusActivityKinds.IndexOf(BusActivityKinds.All[i]), Is.EqualTo(i));
            }

            Assert.That(BusActivityKinds.IndexOf(BusActivityKind.None), Is.EqualTo(-1));
            Assert.That(BusActivityKinds.IndexOf(BusActivityKind.Read | BusActivityKind.Data), Is.EqualTo(-1));
        }

        [Test]
        public void RingDrainsIntoTheMapInOrderAndHandsSamplesToTheSink()
        {
            BusActivityRing ring = new BusActivityRing(16);
            BusActivityMap map = new BusActivityMap(0x100);
            ListSink sink = new ListSink();

            ring.Push(0x10, BusActivityKind.Read, 0xAA);
            ring.Push(0x20, BusActivityKind.Write, 0xBB);
            Assert.That(ring.Available, Is.EqualTo(2));

            int drained = ring.Drain(map, sink);
            Assert.That(drained, Is.EqualTo(2));
            Assert.That(ring.Available, Is.EqualTo(0));
            Assert.That(map.HitsAt(0x10, BusActivityKind.Read), Is.EqualTo(1U));
            Assert.That(map.HitsAt(0x20, BusActivityKind.Write), Is.EqualTo(1U));
            Assert.That(sink.Samples.Count, Is.EqualTo(2));
            Assert.That(sink.Samples[0].Value, Is.EqualTo(0xAAU));
            Assert.That(sink.Samples[1].Value, Is.EqualTo(0xBBU));
        }

        [Test]
        public void RingOverrunKeepsTheNewestSamplesAndCountsTheDrop()
        {
            BusActivityRing ring = new BusActivityRing(16);
            BusActivityMap map = new BusActivityMap(0x100);
            ListSink sink = new ListSink();

            for (uint i = 0; i < 40; i++)
            {
                ring.Push(i, BusActivityKind.Read, i);
            }

            Assert.That(ring.Dropped, Is.EqualTo(24), "40 pushed into 16 slots: the oldest 24 were overwritten");
            int drained = ring.Drain(map, sink);
            Assert.That(drained, Is.EqualTo(16));
            Assert.That(sink.Samples[0].Position, Is.EqualTo(24UL), "the drain starts at the oldest sample still in the ring");
            Assert.That(sink.Samples[15].Position, Is.EqualTo(39UL));
            Assert.That(map.TotalRecords, Is.EqualTo(16));
        }
    }
}
