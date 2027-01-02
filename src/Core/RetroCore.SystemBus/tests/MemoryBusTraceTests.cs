//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Diagnostics;
using NUnit.Framework;

namespace RetroCore.SystemBus.Tests
{
    /// <summary>
    /// The memory bus's one trace (<see cref="MemoryBusTrace"/>): it sits in the bus's streamer
    /// slot only while it records, records what the bus carries with address and value, keeps only
    /// what its filter asks for, and shares the slot with the bus activity window.
    /// </summary>
    [TestFixture]
    public class MemoryBusTraceTests
    {
        /// <summary>
        /// Off, the trace is not in the slot, so the bus pays nothing and the CPU keeps its direct
        /// path to RAM; on, it is; off again, it is gone.
        /// </summary>
        [Test]
        public void TheTraceIsInTheSlotOnlyWhileItRecords()
        {
            SystemBus bus = NewBus();
            MemoryBusTrace trace = (MemoryBusTrace)bus.GetBusTrace("Memory", null);

            Assert.That(bus.MemoryStreamer, Is.Null, "built but off: the slot stays empty");
            Assert.That(trace.IsInSlot, Is.False);

            trace.SetTracing(true);
            Assert.That(bus.MemoryStreamer, Is.SameAs(trace));

            trace.SetTracing(false);
            Assert.That(bus.MemoryStreamer, Is.Null, "off again: the slot is empty again");
            Assert.That(trace.IsInSlot, Is.False);
            Assert.That(bus.GetBusTrace("other", null), Is.SameAs(trace), "the bus has one trace");
        }

        /// <summary>
        /// Writes, reads and port accesses are recorded in order with their address, value and
        /// kind, stamped by the clock; nothing is recorded while off.
        /// </summary>
        [Test]
        public void AccessesAreRecordedWithAddressValueAndKind()
        {
            SystemBus bus = NewBus();
            ulong now = 100;
            MemoryBusTrace trace = (MemoryBusTrace)bus.GetBusTrace("Memory", () => now++);

            bus.WriteMemory(0x1000, 0x11);   // before the trace is on: not recorded
            trace.SetTracing(true);
            bus.WriteMemory(0x1234, 0x5A);
            byte read = bus.ReadMemory(0x1234);
            bus.WriteIO(0x3F8, 0x41);

            BusTraceRecorder r = trace.Recorder;
            Assert.That(read, Is.EqualTo(0x5A));
            Assert.That(r.Count, Is.EqualTo(3));
            Assert.That(trace.DescribeRecord(r.Get(0)), Is.EqualTo("write 1234h = 5Ah"));
            Assert.That(trace.DescribeRecord(r.Get(1)), Is.EqualTo("read  1234h = 5Ah"));
            Assert.That(r.Get(2).Kind, Is.EqualTo(BusActivityKind.IoWrite));
            Assert.That(r.Get(2).Address, Is.EqualTo(0x3F8u));
            Assert.That(r.Get(2).Value, Is.EqualTo(0x41u));
            Assert.That(r.Get(0).Time, Is.EqualTo(100UL));
            Assert.That(r.Get(2).Time, Is.EqualTo(102UL));
        }

        /// <summary>
        /// A term with a minus sign takes those accesses away from what is recorded, and a keeping term on a field the
        /// bus's own test does not know (value:) limits it too; the fields pick the same accesses for what is shown.
        /// </summary>
        [Test]
        public void ATermWithMinus_TakesAccessesAway_AndTheFieldsPickThemForWhatIsShown()
        {
            SystemBus bus = NewBus();
            MemoryBusTrace trace = (MemoryBusTrace)bus.GetBusTrace("Memory", null);
            trace.SetTracing(true);

            Assert.That(trace.TrySetFilter("-addr:1000-1FFF -kind:in,out", out string error), Is.True, error);
            bus.WriteMemory(0x1234, 0x5A);   // taken away: the address
            bus.WriteMemory(0x2000, 0x11);   // record 0
            bus.ReadMemory(0x2000);          // record 1
            bus.WriteIO(0x3F8, 0x41);        // taken away: the kind
            Assert.That(trace.Recorder.Count, Is.EqualTo(2));
            Assert.That(trace.DescribeRecord(trace.Recorder.Get(0)), Is.EqualTo("write 2000h = 11h"));

            Assert.That(trace.TrySetFilter("kind:write value:41-42", out error), Is.True, error);
            bus.WriteMemory(0x2001, 0x41);   // record 2
            bus.WriteMemory(0x2002, 0x43);   // not that value
            bus.ReadMemory(0x2001);          // not a write
            Assert.That(trace.Recorder.Count, Is.EqualTo(3));

            Assert.That(trace.TrySetFilter(string.Empty, out error), Is.True, error);
            bus.WriteIO(0x3F8, 0x41);        // record 3
            Assert.That(trace.Recorder.Count, Is.EqualTo(4));

            Assert.That(Shown(trace, "kind:write"), Is.EqualTo("0 2"));
            Assert.That(Shown(trace, "kind:mem -kind:write"), Is.EqualTo("1"));
            Assert.That(Shown(trace, "kind:io"), Is.EqualTo("3"));
            Assert.That(Shown(trace, "addr:2000"), Is.EqualTo("0 1"));
            Assert.That(Shown(trace, "address:2001-3FFF"), Is.EqualTo("2"));
            Assert.That(Shown(trace, "address:3F8-2001"), Is.EqualTo("0 1 2 3"));
            Assert.That(Shown(trace, "data:41"), Is.EqualTo("2 3"));
            Assert.That(Shown(trace, "by:0"), Is.EqualTo("0 1 2 3"), "the processor made them all");
            Assert.That(Shown(trace, "-who:0"), Is.EqualTo(string.Empty));
        }

        // The indexes of the recorded accesses a filter for what is shown lets through, as "0 2".
        private static string Shown(MemoryBusTrace trace, string text)
        {
            Assert.That(BusRecordFilter.TryCompile(text, trace, trace.DescribeRecord, out BusRecordFilter? filter, out string error), Is.True, error);
            System.Text.StringBuilder shown = new System.Text.StringBuilder();
            for (int i = 0; i < trace.Recorder.Count; i++)
            {
                if (filter!.Shows(trace.Recorder.Get(i)))
                {
                    shown.Append(shown.Length > 0 ? " " : string.Empty).Append(i);
                }
            }
            return shown.ToString();
        }

        /// <summary>
        /// The filter limits what is recorded: only writes inside the range given.
        /// </summary>
        [Test]
        public void TheFilterKeepsOnlyWritesInTheRange()
        {
            SystemBus bus = NewBus();
            MemoryBusTrace trace = (MemoryBusTrace)bus.GetBusTrace("Memory", null);
            Assert.That(trace.TrySetFilter("addr:2000-20FF kind:write", out string error), Is.True, error);
            trace.SetTracing(true);

            bus.WriteMemory(0x1FFF, 1);      // below the range
            bus.WriteMemory(0x2000, 2);      // in
            bus.ReadMemory(0x2000);          // in, but a read
            bus.WriteMemory(0x20FF, 3);      // in
            bus.WriteMemory(0x2100, 4);      // above

            BusTraceRecorder r = trace.Recorder;
            Assert.That(r.Count, Is.EqualTo(2));
            Assert.That(r.Get(0).Address, Is.EqualTo(0x2000u));
            Assert.That(r.Get(0).Value, Is.EqualTo(2u));
            Assert.That(r.Get(1).Address, Is.EqualTo(0x20FFu));
            Assert.That(r.Get(1).Value, Is.EqualTo(3u));
        }

        /// <summary>
        /// A term the memory bus does not know, a bad range and a space a flat bus does not have
        /// are refused in plain words, and the old filter stays.
        /// </summary>
        /// <param name="text">
        /// The filter typed.
        /// </param>
        /// <param name="expected">
        /// Words the error must contain.
        /// </param>
        [TestCase("port:3F8", "has no 'port:'. It knows: kind:, addr:, value:, space:, by:")]
        [TestCase("-kind:irq", "is not a value for kind:")]
        [TestCase("addr:zz", "is not an address")]
        [TestCase("kind:irq", "is not a kind the memory bus records")]
        [TestCase("space:obio", "one flat map")]
        public void BadFiltersAreRefused(string text, string expected)
        {
            SystemBus bus = NewBus();
            MemoryBusTrace trace = (MemoryBusTrace)bus.GetBusTrace("Memory", null);
            Assert.That(trace.TrySetFilter("kind:write", out _), Is.True);

            Assert.That(trace.TrySetFilter(text, out string error), Is.False);
            Assert.That(error, Does.Contain(expected));
            Assert.That(trace.FilterText, Is.EqualTo("kind:write"), "the old filter stays");
        }

        /// <summary>
        /// A window that opens while the trace records goes above it in the slot and hands it
        /// every access, so the trace keeps recording; when the window closes the trace is back
        /// in the slot.
        /// </summary>
        [Test]
        public void AWindowOpenedOnTopDoesNotPauseTheTrace()
        {
            SystemBus bus = NewBus();
            MemoryBusTrace trace = (MemoryBusTrace)bus.GetBusTrace("Memory", null);
            trace.SetTracing(true);

            MemoryBusActivitySource window = new MemoryBusActivitySource("Memory", bus, 0x10000);
            window.Attach(new BusActivityMap(0x10000));
            Assert.That(bus.MemoryStreamer, Is.Not.SameAs(trace), "the window's streamer is on top");
            bus.WriteMemory(0x0300, 0x77);
            Assert.That(window.Pump(null), Is.EqualTo(1), "the window saw the write");
            Assert.That(trace.Recorder.Count, Is.EqualTo(1), "and so did the trace below it");

            window.Detach();
            Assert.That(bus.MemoryStreamer, Is.SameAs(trace));
        }

        /// <summary>
        /// The trace switched off while a window sits above it leaves the chain when the window
        /// closes, so the slot is empty again and the CPU's direct path to RAM comes back.
        /// </summary>
        [Test]
        public void ATraceSwitchedOffUnderAWindowLeavesWhenTheWindowCloses()
        {
            SystemBus bus = NewBus();
            MemoryBusTrace trace = (MemoryBusTrace)bus.GetBusTrace("Memory", null);
            trace.SetTracing(true);
            MemoryBusActivitySource window = new MemoryBusActivitySource("Memory", bus, 0x10000);
            window.Attach(new BusActivityMap(0x10000));

            trace.SetTracing(false);
            bus.WriteMemory(0x0300, 0x77);
            Assert.That(trace.Recorder.Count, Is.EqualTo(0), "off: nothing recorded, though still in the chain");

            window.Detach();
            Assert.That(bus.MemoryStreamer, Is.Null);
            Assert.That(trace.IsInSlot, Is.False);
        }

        // 64 KB of RAM.
        private static SystemBus NewBus()
        {
            SystemBus bus = new SystemBus();
            bus.InstallFastMemory(0x0000, 0xFFFF, new byte[0x10000], isReadOnly: false, "RAM");
            return bus;
        }
    }
}
