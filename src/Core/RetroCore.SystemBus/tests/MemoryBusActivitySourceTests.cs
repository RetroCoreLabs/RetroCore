//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Diagnostics;
using NUnit.Framework;

namespace RetroCore.SystemBus.Tests
{
    /// <summary>
    /// Pins the memory bus as an activity source: reads, writes and port accesses made through the
    /// bus land in the map at their address with the right kind after a pump, the streamer slot is
    /// borrowed and given back, and nothing reaches the map before a pump.
    /// </summary>
    [TestFixture]
    public class MemoryBusActivitySourceTests
    {
        private sealed class ListSink : IBusActivityRecentSink
        {
            public readonly List<BusActivitySample> Samples = new List<BusActivitySample>();
            public void Add(BusActivitySample sample) { Samples.Add(sample); }
        }

        [Test]
        public void ReadsWritesAndPortAccessesLandInTheMapAfterAPump()
        {
            SystemBus bus = new SystemBus();
            bus.InstallFastMemory(0x0000, 0xFFFF, new byte[0x10000], isReadOnly: false, "RAM");
            MemoryBusActivitySource source = new MemoryBusActivitySource("Memory", bus, 0x10000);
            BusActivityMap map = new BusActivityMap(0x10000);
            ListSink sink = new ListSink();

            source.Attach(map);
            bus.WriteMemory(0x1234, 0x5A);
            bus.ReadMemory(0x1234);
            bus.ReadMemory(0x4000);
            bus.ReadIO(0x10);

            Assert.That(map.TotalRecords, Is.EqualTo(0), "nothing reaches the map until the viewer pumps");

            int pumped = source.Pump(sink);
            Assert.That(pumped, Is.EqualTo(4));
            Assert.That(map.HitsAt(0x1234, BusActivityKind.Write), Is.EqualTo(1U));
            Assert.That(map.HitsAt(0x1234, BusActivityKind.Read), Is.EqualTo(1U));
            Assert.That(map.HitsAt(0x4000, BusActivityKind.Read), Is.EqualTo(1U));
            Assert.That(map.HitsAt(0x10, BusActivityKind.IoRead), Is.EqualTo(1U));
            Assert.That(sink.Samples[0].Value, Is.EqualTo(0x5AU), "the written byte rides along for the recent list");

            source.Detach();
        }

        [Test]
        public void AttachBorrowsTheStreamerSlotAndDetachGivesItBack()
        {
            SystemBus bus = new SystemBus();
            MemoryStreamer other = new MemoryStreamer(16);
            bus.MemoryStreamer = other;

            MemoryBusActivitySource source = new MemoryBusActivitySource("Memory", bus, 0x10000);
            source.Attach(new BusActivityMap(0x10000));
            Assert.That(bus.MemoryStreamer, Is.Not.SameAs(other), "while attached the source's own streamer is in the slot");
            Assert.That(source.IsAttached, Is.True);

            source.Detach();
            Assert.That(bus.MemoryStreamer, Is.SameAs(other), "the earlier streamer comes back when the viewer closes");
            Assert.That(source.IsAttached, Is.False);
        }

        [Test]
        public void DetachedSourceRecordsNothing()
        {
            SystemBus bus = new SystemBus();
            bus.InstallFastMemory(0x0000, 0xFFFF, new byte[0x10000], isReadOnly: false, "RAM");
            MemoryBusActivitySource source = new MemoryBusActivitySource("Memory", bus, 0x10000);
            BusActivityMap map = new BusActivityMap(0x10000);

            source.Attach(map);
            source.Detach();
            bus.WriteMemory(0x0001, 1);
            Assert.That(source.Pump(null), Is.EqualTo(0));
            Assert.That(map.TotalRecords, Is.EqualTo(0));
        }

        [Test]
        public void DescribesAddressesWithAWidthThatFitsTheExtent()
        {
            SystemBus bus = new SystemBus();
            Assert.That(new MemoryBusActivitySource("m", bus, 0x10000).DescribePosition(0x400), Is.EqualTo("0x0400"));
            Assert.That(new MemoryBusActivitySource("m", bus, 0x1000000).DescribePosition(0x400), Is.EqualTo("0x000400"));
            Assert.That(new MemoryBusActivitySource("m", bus, 0x100000000UL).DescribePosition(0x400), Is.EqualTo("0x00000400"));
        }
    }
}
