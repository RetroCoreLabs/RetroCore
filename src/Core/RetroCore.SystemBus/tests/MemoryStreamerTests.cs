//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Memory;
using NUnit.Framework;

namespace RetroCore.SystemBus.Tests
{
    /// <summary>
    /// Basic streaming tests — the ring buffer records, batches, and drops
    /// events as designed. Throughput benchmarks live alongside the CPU perf
    /// gates, not here.
    /// </summary>
    [TestFixture]
    public class MemoryStreamerTests
    {
        [Test]
        public void Record_ThenProcess_DeliversEventsInOrder()
        {
            using MemoryStreamer streamer = new MemoryStreamer(bufferSize: 64);
            streamer.RecordMemoryAccess(0x1000, 0x11, MemoryAccessType.Read);
            streamer.RecordMemoryAccess(0x2000, 0x22, MemoryAccessType.Write);

            int seen = 0;
            streamer.OnEventsBatch = events =>
            {
                Assert.That(events.Length, Is.EqualTo(2));
                Assert.That(events[0].Address, Is.EqualTo(0x1000u));
                Assert.That(events[1].Value, Is.EqualTo(0x22u));
                seen++;
            };

            int processed = streamer.ProcessEvents();
            Assert.That(processed, Is.EqualTo(2));
            Assert.That(seen, Is.EqualTo(1));
        }

        [Test]
        public void AttachedToBus_RecordsAccessesFromReadWrite()
        {
            byte[] ram = new byte[0x10000];
            SystemBus bus = new SystemBus();
            bus.InstallFastMemory(0x0000, 0xFFFF, ram, false, "RAM");

            using MemoryStreamer streamer = new MemoryStreamer(bufferSize: 64);
            bus.MemoryStreamer = streamer;

            bus.WriteMemory(0x1234, 0xAA);
            bus.ReadMemory(0x1234);

            Assert.That(streamer.TotalEventsRecorded, Is.GreaterThanOrEqualTo(2));
        }

        // The streamer's contract (IMemoryStreamer): one record per CPU access, at its own width,
        // with the whole value. With a streamer attached the bus takes its slow path, and a 16- or
        // 32-bit access used to report itself whole and then again as the bytes (or halves) it was
        // made of: "write 0400h = 3F8h", "write 0400h = F8h", "write 0401h = 03h" for one 16-bit
        // write by the Award 286 BIOS (BUGS.md, seen 2026-11-21).
        [TestCase(false)]
        [TestCase(true)]
        public void AWideAccess_IsOneRecord_WithTheWholeValue(bool bigEndian)
        {
            byte[] ram = new byte[0x10000];
            SystemBus bus = new SystemBus();
            bus.SetEndian(bigEndian ? Endian.BigEndian : Endian.LittleEndian);
            bus.InstallFastMemory(0x0000, 0xFFFF, ram, false, "RAM");
            using MemoryStreamer streamer = new MemoryStreamer(bufferSize: 64);
            bus.MemoryStreamer = streamer;

            bus.WriteMemory16(0x0400, 0x03F8);
            ushort half = bus.ReadMemory16(0x0400);
            bus.WriteMemory32(0x0500, 0x11223344);
            uint word = bus.ReadMemory32(0x0500);

            System.Collections.Generic.List<MemoryAccessEvent> seen = new System.Collections.Generic.List<MemoryAccessEvent>();
            streamer.OnEventsBatch = events =>
            {
                for (int i = 0; i < events.Length; i++)
                {
                    seen.Add(events[i]);
                }
            };
            streamer.ProcessEvents();

            Assert.That(half, Is.EqualTo(0x03F8));
            Assert.That(word, Is.EqualTo(0x11223344u));
            Assert.That(seen.Count, Is.EqualTo(4), "one record per access");
            Assert.That(seen[0].Address, Is.EqualTo(0x0400u));
            Assert.That(seen[0].Value, Is.EqualTo(0x03F8u));
            Assert.That(seen[0].AccessType, Is.EqualTo(MemoryAccessType.Write));
            Assert.That(seen[1].Value, Is.EqualTo(0x03F8u));
            Assert.That(seen[1].AccessType, Is.EqualTo(MemoryAccessType.Read));
            Assert.That(seen[2].Address, Is.EqualTo(0x0500u));
            Assert.That(seen[2].Value, Is.EqualTo(0x11223344u));
            Assert.That(seen[3].Value, Is.EqualTo(0x11223344u));
            Assert.That(seen[3].AccessType, Is.EqualTo(MemoryAccessType.Read));
        }

        // More events than the ring holds came since the last drain: the oldest were written over
        // and counted as dropped, so the drain hands over only the newest ring-full, each once,
        // oldest first. (It used to walk the whole distance and so deliver every slot several
        // times.)
        [Test]
        public void Overrun_DeliversOnlyTheNewestRingFull_EachOnce()
        {
            using MemoryStreamer streamer = new MemoryStreamer(bufferSize: 64);
            const int Recorded = 64 * 3 + 5;
            for (uint i = 0; i < Recorded; i++)
            {
                streamer.RecordMemoryAccess(i, i & 0xFF, MemoryAccessType.Read);
            }

            uint[] seen = new uint[256];
            int count = 0;
            streamer.OnEventsBatch = events =>
            {
                for (int i = 0; i < events.Length && count < seen.Length; i++)
                {
                    seen[count++] = events[i].Address;
                }
            };

            Assert.That(streamer.ProcessEvents(), Is.EqualTo(64));
            Assert.That(count, Is.EqualTo(64));
            for (int i = 0; i < 64; i++)
            {
                Assert.That(seen[i], Is.EqualTo((uint)(Recorded - 64 + i)), "event " + i);
            }
            Assert.That(streamer.TotalEventsDropped, Is.EqualTo(Recorded - 64), "delivered plus dropped is what was recorded");
            Assert.That(streamer.ProcessEvents(), Is.EqualTo(0), "nothing left");
        }

        [Test]
        public void NonPowerOfTwoBufferSize_Throws()
        {
            Assert.That(() => new MemoryStreamer(bufferSize: 100),
                Throws.ArgumentException.With.Message.Contains("power of 2"));
        }

        [Test]
        public void Disabled_StreamerSkipsRecording()
        {
            using MemoryStreamer streamer = new MemoryStreamer();
            streamer.IsEnabled = false;
            streamer.RecordMemoryAccess(0x1, 0x2, MemoryAccessType.Read);
            Assert.That(streamer.TotalEventsRecorded, Is.EqualTo(0));
        }

        [Test]
        public void Clear_ResetsCounters()
        {
            using MemoryStreamer streamer = new MemoryStreamer(bufferSize: 64);
            streamer.RecordMemoryAccess(0x1, 0x2, MemoryAccessType.Read);
            Assert.That(streamer.TotalEventsRecorded, Is.EqualTo(1));
            streamer.Clear();
            Assert.That(streamer.TotalEventsRecorded, Is.EqualTo(0));
            Assert.That(streamer.AvailableEvents, Is.EqualTo(0));
        }
    }
}
