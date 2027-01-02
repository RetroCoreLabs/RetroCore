//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Diagnostics;
using NUnit.Framework;

namespace RetroCore.Buses.Econet.Tests
{
    /// <summary>
    /// The Econet bus's one trace on the shared recorder: one record per routed frame, read back
    /// in words, with the station: and port: filters.
    /// </summary>
    [TestFixture]
    public class EconetBusTraceTests
    {
        private sealed class TestStation : EconetDevice
        {
            public TestStation(int stationNumber) : base(stationNumber)
            {
            }

            public void Send(byte[] frame) => SendFrame(frame);

            protected override void OnFrameReceived(ReadOnlySpan<byte> frame)
            {
            }
        }

        // Acknowledges every six-byte frame from inside the bus's frame event, the way the AUN
        // gateway acknowledges a scout locally.
        private sealed class AnsweringStation : EconetDevice
        {
            private readonly EconetBusActivity _handler;

            public AnsweringStation(int stationNumber, EconetBus bus) : base(stationNumber)
            {
                _handler = OnRouted;
                bus.OnFrameRouted += _handler;
            }

            protected override void OnFrameReceived(ReadOnlySpan<byte> frame)
            {
            }

            private void OnRouted(int sourceStation, int destStation, ReadOnlySpan<byte> frame)
            {
                if (frame.Length == 6)
                {
                    SendFrame(new byte[] { (byte)sourceStation, 0, frame[0], 0 });
                }
            }
        }

        [Test]
        public void TheBusHandsOutOneTrace_ThatIsAlsoTheWindowSource()
        {
            EconetBus bus = new EconetBus();
            IBusTraceSource first = ((IBusTraceProvider)bus).GetBusTrace("Econet", null);
            IBusTraceSource second = ((IBusTraceProvider)bus).GetBusTrace("Econet", null);

            Assert.That(second, Is.SameAs(first));
            Assert.That(first, Is.InstanceOf<IBusActivitySource>());
        }

        /// <summary>
        /// The four frames of one transfer (scout, acknowledge, data, acknowledge) are four
        /// records in order, and read as who sent what to whom.
        /// </summary>
        [Test]
        public void AFourWayHandshake_IsFourRecords_ReadInWords()
        {
            EconetBus bus = new EconetBus();
            TestStation a = new TestStation(1);
            TestStation fs = new TestStation(254);
            bus.AddDevice(a);
            bus.AddDevice(fs);
            IBusTraceSource trace = bus.GetBusTrace("Econet", () => 77);
            trace.SetTracing(true);

            a.Send(new byte[] { 254, 0, 1, 0, 0x80, 0x99 });            // scout
            fs.Send(new byte[] { 1, 0, 254, 0 });                       // acknowledge
            a.Send(new byte[] { 254, 0, 1, 0, 0x41, 0x42, 0x43 });      // data
            fs.Send(new byte[] { 1, 0, 254, 0 });                       // acknowledge
            fs.Send(new byte[] { 255, 0, 254, 0, 0x80, 0x00 });         // a broadcast

            BusTraceRecorder r = trace.Recorder;
            Assert.That(r.Count, Is.EqualTo(5));
            Assert.That(r.Get(0).Time, Is.EqualTo(77UL));
            Assert.That(trace.DescribeRecord(r.Get(0)), Is.EqualTo("station 1 to station 254: scout, 6 bytes, control 80h, port 99h"));
            Assert.That(trace.DescribeRecord(r.Get(1)), Is.EqualTo("station 254 to station 1: acknowledge, 4 bytes"));
            Assert.That(trace.DescribeRecord(r.Get(2)), Is.EqualTo("station 1 to station 254: data, 3 bytes after the address, first 41h 42h"));
            Assert.That(trace.DescribeRecord(r.Get(4)), Is.EqualTo("station 254 to every station (broadcast): broadcast, 6 bytes, control 80h, port 00h"));
        }

        /// <summary>
        /// A station that answers a frame from inside the bus's frame event (as the AUN gateway
        /// acknowledges a scout) and was listening before the trace started: the trace still
        /// holds the frame first and the answer second, the order they crossed the bus.
        /// </summary>
        [Test]
        public void AnAnswerSentFromInsideTheFrameEvent_IsRecordedAfterTheFrame()
        {
            EconetBus bus = new EconetBus();
            TestStation a = new TestStation(1);
            AnsweringStation gw = new AnsweringStation(0, bus);
            bus.AddDevice(a);
            bus.AddDevice(gw);
            IBusTraceSource trace = bus.GetBusTrace("Econet", null);
            trace.SetTracing(true);

            a.Send(new byte[] { 254, 0, 1, 0, 0x80, 0x99 });

            Assert.That(trace.Recorder.Count, Is.EqualTo(2));
            Assert.That(trace.DescribeRecord(trace.Recorder.Get(0)), Is.EqualTo("station 1 to station 254: scout, 6 bytes, control 80h, port 99h"));
            Assert.That(trace.DescribeRecord(trace.Recorder.Get(1)), Is.EqualTo("station 0 to station 1: acknowledge, 4 bytes"));
        }

        /// <summary>
        /// A data frame with two data bytes is six bytes long, like a scout, and its byte 4 can have
        /// bit 7 set. The trace follows the handshake (Econet Advanced User Guide, "The four-way
        /// handshake"), so the frame after the acknowledge reads as data, not as a second scout, and
        /// a port: filter keeps it with its scout.
        /// </summary>
        [Test]
        public void ASixByteDataFrame_AfterTheAcknowledge_ReadsAsData()
        {
            EconetBus bus = new EconetBus();
            TestStation a = new TestStation(1);
            TestStation fs = new TestStation(254);
            bus.AddDevice(a);
            bus.AddDevice(fs);
            IBusTraceSource trace = bus.GetBusTrace("Econet", null);
            Assert.That(trace.TrySetFilter("port:99", out string error), Is.True, error);
            trace.SetTracing(true);

            a.Send(new byte[] { 254, 0, 1, 0, 0x80, 0x99 });   // scout
            fs.Send(new byte[] { 1, 0, 254, 0 });               // acknowledge (no port: filtered out)
            a.Send(new byte[] { 254, 0, 1, 0, 0xDE, 0xAD });   // data, two bytes
            fs.Send(new byte[] { 1, 0, 254, 0 });               // acknowledge

            Assert.That(trace.Recorder.Count, Is.EqualTo(2));
            Assert.That(trace.DescribeRecord(trace.Recorder.Get(1)), Is.EqualTo("station 1 to station 254: data, 2 bytes after the address, first DEh ADh"));
        }

        [Test]
        public void StationAndPortFilters_KeepOnlyThoseFrames()
        {
            EconetBus bus = new EconetBus();
            TestStation a = new TestStation(1);
            TestStation b = new TestStation(2);
            TestStation c = new TestStation(3);
            bus.AddDevice(a); bus.AddDevice(b); bus.AddDevice(c);
            IBusTraceSource trace = bus.GetBusTrace("Econet", null);
            Assert.That(trace.TrySetFilter("station:3", out string error), Is.True, error);
            trace.SetTracing(true);

            a.Send(new byte[] { 2, 0, 1, 0, 0x80, 0x99 });
            a.Send(new byte[] { 3, 0, 1, 0, 0x80, 0x99 });
            c.Send(new byte[] { 1, 0, 3, 0 });
            Assert.That(trace.Recorder.Count, Is.EqualTo(2), "station: matches either end");

            trace.Recorder.Clear();
            Assert.That(trace.TrySetFilter("port:9F", out error), Is.True, error);
            a.Send(new byte[] { 2, 0, 1, 0, 0x80, 0x99 });
            a.Send(new byte[] { 2, 0, 1, 0, 0x80, 0x9F });
            a.Send(new byte[] { 1, 0, 2, 0 });
            Assert.That(trace.Recorder.Count, Is.EqualTo(1), "port: keeps only the scout with that port");
            Assert.That(trace.DescribeRecord(trace.Recorder.Get(0)), Does.EndWith("port 9Fh"));

            Assert.That(trace.TrySetFilter("addr:12", out error), Is.False);
            Assert.That(trace.TrySetFilter("station:300", out error), Is.False);
        }

        /// <summary>
        /// The fields the bus hands out give the right numbers for a recorded frame, for what is shown; and a term
        /// with a minus sign takes frames away from what is recorded.
        /// </summary>
        [Test]
        public void Fields_PickTheFrames_AndATermWithMinusTakesFramesAway()
        {
            EconetBus bus = new EconetBus();
            TestStation a = new TestStation(1);
            TestStation b = new TestStation(2);
            TestStation c = new TestStation(3);
            bus.AddDevice(a); bus.AddDevice(b); bus.AddDevice(c);
            EconetBusActivitySource trace = (EconetBusActivitySource)bus.GetBusTrace("Econet", null);
            trace.SetTracing(true);

            a.Send(new byte[] { 2, 0, 1, 0, 0x80, 0x99 });   // 0: scout 1 -> 2, port 99
            b.Send(new byte[] { 1, 0, 2, 0 });               // 1: acknowledge 2 -> 1
            a.Send(new byte[] { 2, 0, 1, 0, 0xDE, 0xAD });   // 2: data 1 -> 2
            b.Send(new byte[] { 1, 0, 2, 0 });               // 3: acknowledge 2 -> 1
            c.Send(new byte[] { 1, 0, 3, 0, 0x80, 0x9F });   // 4: scout 3 -> 1, port 9F
            Assert.That(trace.Recorder.Count, Is.EqualTo(5));

            Assert.That(Shown(trace, "kind:scout"), Is.EqualTo("0 4"));
            Assert.That(Shown(trace, "kind:data"), Is.EqualTo("2"));
            Assert.That(Shown(trace, "kind:ack"), Is.EqualTo("1 3"));
            Assert.That(Shown(trace, "from:1"), Is.EqualTo("0 2"));
            Assert.That(Shown(trace, "to:1"), Is.EqualTo("1 3 4"));
            Assert.That(Shown(trace, "station:3"), Is.EqualTo("4"));
            Assert.That(Shown(trace, "who:2"), Is.EqualTo("0 1 2 3"));
            Assert.That(Shown(trace, "-station:2"), Is.EqualTo("4"));
            Assert.That(Shown(trace, "kind:scout port:9F"), Is.EqualTo("4"));
            Assert.That(Shown(trace, "-kind:ack"), Is.EqualTo("0 2 4"));

            trace.Recorder.Clear();
            Assert.That(trace.TrySetFilter("-kind:ack -from:3", out string error), Is.True, error);
            a.Send(new byte[] { 2, 0, 1, 0, 0x80, 0x99 });
            b.Send(new byte[] { 1, 0, 2, 0 });
            c.Send(new byte[] { 1, 0, 3, 0, 0x80, 0x9F });
            Assert.That(trace.Recorder.Count, Is.EqualTo(1), "only the scout of station 1 is left");
            Assert.That(trace.DescribeRecord(trace.Recorder.Get(0)), Does.StartWith("station 1 to station 2: scout"));
        }

        // The indexes of the recorded frames a filter for what is shown lets through, as "0 2".
        private static string Shown(EconetBusActivitySource trace, string text)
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

        [Test]
        public void Off_RecordsNothing_AndLeavesTheBusEvent()
        {
            EconetBus bus = new EconetBus();
            TestStation a = new TestStation(1);
            bus.AddDevice(a);
            bus.AddDevice(new TestStation(2));
            TracedBusActivitySourceBase trace = (TracedBusActivitySourceBase)bus.GetBusTrace("Econet", null);

            a.Send(new byte[] { 2, 0, 1, 0, 0x80, 0x99 });
            Assert.That(trace.Recorder.Count, Is.EqualTo(0));
            Assert.That(trace.IsHooked, Is.False);

            trace.SetTracing(true);
            Assert.That(trace.IsHooked, Is.True);
            trace.SetTracing(false);
            Assert.That(trace.IsHooked, Is.False);
        }
    }
}
