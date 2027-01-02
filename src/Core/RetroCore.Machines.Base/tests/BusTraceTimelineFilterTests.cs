//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//


using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Machines.Base.Tests
{
    /// <summary>
    /// The filter for what a <see cref="BusTraceTimeline"/> gives, and the telling of a reader that waits, on two
    /// small buses made for the test.
    /// </summary>
    [TestFixture]
    public sealed class BusTraceTimelineFilterTests
    {
        private FilterBus _ports = null!;
        private FilterBus _wires = null!;
        private BusTraceTimeline _both = null!;
        private int _told;

        /// <summary>
        /// Two buses that take their record numbers from one counter. "ports" records reads (even numbers of the
        /// loop) and writes, "wires" records reads only; record 7 is a marker on both.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            BusTraceOrder order = new BusTraceOrder();
            _ports = new FilterBus("ports", "port", order);
            _wires = new FilterBus("wires", "wire", order);
            // Numbers 1 to 6: ports read 10h, wires read 20h, ports write 11h, wires read 21h, ports read 12h,
            // wires read 22h.
            _ports.Recorder.Add(1, 0x10, 1, BusActivityKind.Read, 0);
            _wires.Recorder.Add(2, 0x20, 2, BusActivityKind.Read, 0);
            _ports.Recorder.Add(3, 0x11, 3, BusActivityKind.Write, 0);
            _wires.Recorder.Add(4, 0x21, 4, BusActivityKind.Read, 0);
            _ports.Recorder.Add(5, 0x12, 5, BusActivityKind.Read, 0);
            _wires.Recorder.Add(6, 0x22, 6, BusActivityKind.Read, 0);
            long mark = order.Next();
            _ports.Recorder.AddMarker(mark, 7, "here");
            _wires.Recorder.AddMarker(mark, 7, "here");
            _ports.Recorder.Add(8, 0x13, 7, BusActivityKind.Write, 0);
            _both = new BusTraceTimeline(
                new[] { new DebugBusEntry("ports", BusKind.Isa, _ports, _ports), new DebugBusEntry("wires", BusKind.Iec, _wires, _wires) }, null);
            _told = 0;
        }

        /// <summary>Without a filter everything is given: eight entries, the marker once.</summary>
        [Test]
        public void WithoutAFilter_EverythingIsGiven()
        {
            Assert.That(Numbers(_both, 0), Is.EqualTo("1 2 3 4 5 6 7 8"));
            Assert.That(_both.ShownText, Is.Empty);
            Assert.That(_both.NewestNumber(), Is.EqualTo(8));
        }

        /// <summary>
        /// A filter both buses know picks from both; counting, reading from a number on and reading the newest all
        /// follow it; the marker always stays.
        /// </summary>
        [Test]
        public void AFilterBothBusesKnow_PicksFromBoth()
        {
            Assert.That(_both.TrySetShown(" kind:read ", out string error), Is.True, error);

            Assert.That(_both.ShownText, Is.EqualTo("kind:read"));
            Assert.That(Numbers(_both, 0), Is.EqualTo("1 2 4 5 6 7"));
            Assert.That(_both.Count(0), Is.EqualTo(6));
            List<BusTraceTimelineEntry> read = new List<BusTraceTimelineEntry>();
            _both.Read(0, false, 0, 1000, read);
            Assert.That(read[1].Trace, Is.SameAs(_wires), "a record's entry carries its bus");
            Assert.That(read[1].Record.Address, Is.EqualTo(0x20u), "and the record itself");
            Assert.That(read[5].Trace, Is.Null, "a marker carries none");
            Assert.That(Numbers(_both, 5), Is.EqualTo("5 6 7"));
            Assert.That(_both.Count(5), Is.EqualTo(3));

            List<BusTraceTimelineEntry> newest = new List<BusTraceTimelineEntry>();
            _both.ReadNewest(3, newest);
            Assert.That(Numbers(newest), Is.EqualTo("5 6 7"), "the newest three the filter shows, not the newest three kept");

            Assert.That(_both.TrySetShown("-kind:read", out error), Is.True, error);
            Assert.That(Numbers(_both, 0), Is.EqualTo("3 7 8"));
            newest.Clear();
            _both.ReadNewest(2, newest);
            Assert.That(Numbers(newest), Is.EqualTo("7 8"));

            Assert.That(_both.TrySetShown(null, out error), Is.True, error);
            Assert.That(Numbers(_both, 0), Is.EqualTo("1 2 3 4 5 6 7 8"), "no filter gives everything again");
        }

        /// <summary>
        /// A bus that does not know a word of the filter gives nothing but its markers; a filter no bus knows is
        /// refused and the old one stays.
        /// </summary>
        [Test]
        public void ABusThatDoesNotKnowTheFilter_GivesNothing_AndAFilterNoBusKnowsIsRefused()
        {
            Assert.That(_both.TrySetShown("port:11-13", out string error), Is.True, error);
            Assert.That(Numbers(_both, 0), Is.EqualTo("3 5 7 8"), "wires has no port: and gives only the marker");

            Assert.That(_both.TrySetShown("-port:11-12", out error), Is.True, error);
            Assert.That(Numbers(_both, 0), Is.EqualTo("1 2 4 6 7 8"), "a filter that only takes away leaves the bus without that word as it is");
            Assert.That(_both.TrySetShown("port:11-13", out error), Is.True, error);

            Assert.That(_both.TrySetShown("nonsense:1", out error), Is.False);
            Assert.That(error, Does.Contain("has no 'nonsense:'"));
            Assert.That(_both.ShownText, Is.EqualTo("port:11-13"));
            Assert.That(Numbers(_both, 0), Is.EqualTo("3 5 7 8"), "a refused filter leaves the old one");
        }

        /// <summary>
        /// A reader that waits is told of a new record the filter shows, not of one it leaves out, and no more once
        /// it stopped asking.
        /// </summary>
        [Test]
        public void AWaitingReader_IsToldOnlyOfWhatTheFilterShows()
        {
            Assert.That(_both.TrySetShown("kind:write", out string error), Is.True, error);
            _both.TellWhenRecorded(Told);

            _wires.Recorder.Add(9, 0x23, 0, BusActivityKind.Read, 0);
            Assert.That(_told, Is.EqualTo(0), "a read is not shown");
            _ports.Recorder.Add(10, 0x14, 0, BusActivityKind.Write, 0);
            Assert.That(_told, Is.EqualTo(1));
            Assert.That(Numbers(_both, 9), Is.EqualTo("10"));

            _both.TellWhenRecorded(null);
            _ports.Recorder.Add(11, 0x15, 0, BusActivityKind.Write, 0);
            Assert.That(_told, Is.EqualTo(1), "told no more");
        }

        private void Told() => _told++;

        private static string Numbers(BusTraceTimeline timeline, long since)
        {
            List<BusTraceTimelineEntry> entries = new List<BusTraceTimelineEntry>();
            timeline.Read(since, false, 0, 1000, entries);
            return Numbers(entries);
        }

        private static string Numbers(List<BusTraceTimelineEntry> entries)
        {
            System.Text.StringBuilder text = new System.Text.StringBuilder();
            for (int i = 0; i < entries.Count; i++)
            {
                text.Append(i > 0 ? " " : string.Empty).Append(entries[i].Number);
            }
            return text.ToString();
        }

        // A bus with two filter words: kind (read, write) and the address under a name of its own.
        private sealed class FilterBus : IBusTraceSource, IBusFilterFields
        {
            private readonly BusFilterField[] _fields;

            public FilterBus(string name, string addressKey, BusTraceOrder order)
            {
                Name = name;
                Recorder = new BusTraceRecorder(64) { Order = order };
                _fields = new[]
                {
                    BusFilterField.OfNames("kind", "what happened", new[]
                    {
                        new BusFilterValue("read", 1L << 0, "a read"),
                        new BusFilterValue("write", 1L << 1, "a write"),
                    }),
                    BusFilterField.OfHex(addressKey, "the address", 0, 0xFF),
                };
            }

            public string Name { get; }

            public bool IsTracing => true;

            public BusTraceRecorder Recorder { get; }

            public string FilterText => string.Empty;

            public string FilterHelp => string.Empty;

            public IReadOnlyList<BusFilterField> FilterFields => _fields;

            public void SetTracing(bool on)
            {
            }

            public bool TrySetFilter(string? text, out string error)
            {
                error = string.Empty;
                return true;
            }

            public string DescribeRecord(in BusTraceRecord record) => record.Kind + " " + record.Address.ToString("X2");

            public long FilterFieldValue(in BusTraceRecord record, int field)
            {
                return field == 0 ? (record.Kind == BusActivityKind.Read ? 0 : 1) : record.Address;
            }
        }
    }
}
