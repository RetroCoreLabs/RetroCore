//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Memory;
using NUnit.Framework;

namespace RetroCore.SystemBus.Tests
{
    /// <summary>
    /// The memory trace keeps the memory space an access went to (bus tracing design, phase 0
    /// item 3). On a bus with spaces the same address in two spaces is two different places; before,
    /// the space number was dropped, so on-board I/O address 0 and on-board memory address 0 looked
    /// the same in every trace.
    /// </summary>
    [TestFixture]
    public class MemorySpaceTraceTests
    {
        private const int Obmem = 0;
        private const int Obio = 1;

        private sealed class ListSink : IBusActivityRecentSink
        {
            public readonly List<BusActivitySample> Samples = new List<BusActivitySample>();
            public void Add(BusActivitySample sample) { Samples.Add(sample); }
        }

        [Test]
        public void EveryPhysicalAccess_RecordsItsSpace()
        {
            SystemBus bus = TwoSpaceBus();
            MemoryStreamer streamer = new MemoryStreamer(64);
            List<MemoryAccessEvent> seen = new List<MemoryAccessEvent>();
            streamer.OnEventsBatch = events =>
            {
                for (int i = 0; i < events.Length; i++) seen.Add(events[i]);
            };
            bus.MemoryStreamer = streamer;

            bus.WritePhysical(0x10, Obio, 0xAB);
            bus.ReadPhysical(0x10, Obmem);
            bus.WritePhysical16(0x20, Obio, 0x1234);
            bus.ReadPhysical16(0x20, Obmem);
            bus.WritePhysical32(0x40, Obio, 0xCAFEF00Du);
            bus.ReadPhysical32(0x40, Obmem);
            streamer.ProcessEvents();

            Assert.That(seen.Count, Is.EqualTo(6));
            int[] expected = { Obio, Obmem, Obio, Obmem, Obio, Obmem };
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.That(seen[i].Space, Is.EqualTo(expected[i]), "access " + i.ToString());
            }
            Assert.That(seen[0].AccessType, Is.EqualTo(MemoryAccessType.Write));
            Assert.That(seen[0].Value, Is.EqualTo(0xABu));
            streamer.Dispose();
        }

        [Test]
        public void FlatBusAccess_RecordsNoSpace()
        {
            SystemBus bus = new SystemBus();
            bus.InstallFastMemory(0x0000, 0xFFFF, new byte[0x10000], isReadOnly: false, "RAM");
            MemoryStreamer streamer = new MemoryStreamer(16);
            List<MemoryAccessEvent> seen = new List<MemoryAccessEvent>();
            streamer.OnEventsBatch = events =>
            {
                for (int i = 0; i < events.Length; i++) seen.Add(events[i]);
            };
            bus.MemoryStreamer = streamer;

            bus.WriteMemory(0x1234, 0x5A);
            bus.ReadIO(0x10);
            streamer.ProcessEvents();

            Assert.That(seen.Count, Is.EqualTo(2));
            Assert.That(seen[0].Space, Is.EqualTo(MemoryAccessEvent.NoSpace));
            Assert.That(seen[1].Space, Is.EqualTo(MemoryAccessEvent.NoSpace));
            streamer.Dispose();
        }

        [Test]
        public void ActivitySource_CarriesTheSpace_AndNamesItInTheRecentList()
        {
            SystemBus bus = TwoSpaceBus();
            MemoryBusActivitySource source = new MemoryBusActivitySource("Memory", bus, 0x1_0000_0000UL);
            BusActivityMap map = new BusActivityMap(0x1_0000_0000UL);
            ListSink sink = new ListSink();
            source.Attach(map);

            bus.WritePhysical(0x10, Obio, 0x7E);
            bus.ReadPhysical(0x10, Obmem);
            source.Pump(sink);
            source.Detach();

            Assert.That(sink.Samples.Count, Is.EqualTo(2));
            Assert.That(sink.Samples[0].Space, Is.EqualTo(Obio));
            Assert.That(sink.Samples[1].Space, Is.EqualTo(Obmem));
            Assert.That(source.DescribeSample(sink.Samples[0]), Does.Contain("OBIO 0x00000010"));
            Assert.That(source.DescribeSample(sink.Samples[1]), Does.Contain("OBMEM 0x00000010"));
        }

        [Test]
        public void ActivitySource_FlatSample_HasNoSpaceName()
        {
            SystemBus bus = new SystemBus();
            bus.InstallFastMemory(0x0000, 0xFFFF, new byte[0x10000], isReadOnly: false, "RAM");
            MemoryBusActivitySource source = new MemoryBusActivitySource("Memory", bus, 0x10000);
            ListSink sink = new ListSink();
            source.Attach(new BusActivityMap(0x10000));

            bus.WriteMemory(0x1234, 0x5A);
            source.Pump(sink);
            source.Detach();

            Assert.That(sink.Samples[0].Space, Is.EqualTo(MemoryAccessEvent.NoSpace));
            Assert.That(source.DescribeSample(sink.Samples[0]), Is.EqualTo("write 0x1234 = 0x5A"));
        }

        /// <summary>
        /// A bus with two spaces, OBMEM and OBIO, each with 64 KB of RAM at 0.
        /// </summary>
        private static SystemBus TwoSpaceBus()
        {
            SystemBus bus = new SystemBus();
            bus.ConfigureMemorySpaces("OBMEM", "OBIO");
            bus.InstallSpaceFastMemory(Obmem, 0x0000, 0xFFFF, new byte[0x10000], isReadOnly: false, "OBMEM RAM");
            bus.InstallSpaceFastMemory(Obio, 0x0000, 0xFFFF, new byte[0x10000], isReadOnly: false, "OBIO RAM");
            return bus;
        }
    }
}
