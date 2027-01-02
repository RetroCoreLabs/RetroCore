//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Reflection;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.SystemBus;
using NUnit.Framework;

namespace RetroCore.Buses.Isa.Tests
{
    using SystemBus = RetroCore.SystemBus.SystemBus;
    /// <summary>
    /// The ISA bus trace (<see cref="IsaBusActivitySource"/>): what it records of the cards' port
    /// traffic, interrupt lines and DMA requests, the filters that limit what is recorded, the
    /// keep-first and keep-newest stores, and that it costs the system bus nothing while off.
    /// Traffic goes through a real <see cref="SystemBus"/>, the way a CPU's IN and OUT do.
    /// </summary>
    [TestFixture]
    public class IsaBusTraceTests
    {
        /// <summary>
        /// While off, the trace is not on the system bus's I/O hook at all, so a port access pays
        /// nothing for it; on, it is; off again, it is gone. Nothing is recorded while off.
        /// </summary>
        [Test]
        public void Off_IsNotOnTheSystemBus_AndRecordsNothing()
        {
            (IsaBus bus, IsaBusTests.TestBoard board, TestCard8 card) = OneCard();
            IsaBusActivitySource trace = bus.Activity;

            Assert.That(IoHookOf(board.RealBus), Is.Null, "nothing on the I/O hook before the trace is switched on");
            board.Bus.WriteIO(0x300, 0x11);
            card.Drive(true);
            card.Drive(false);
            Assert.That(trace.Recorder.Count, Is.EqualTo(0), "nothing recorded while off");

            trace.SetTracing(true);
            Assert.That(IoHookOf(board.RealBus), Is.Not.Null, "on: the trace listens on the I/O hook");

            trace.SetTracing(false);
            Assert.That(IoHookOf(board.RealBus), Is.Null, "off again: the hook is handed back");
            board.Bus.WriteIO(0x300, 0x22);
            Assert.That(trace.Recorder.Count, Is.EqualTo(0));
        }

        /// <summary>
        /// On, every read and write of a port the card claimed is recorded with its slot, port,
        /// value and direction, and named by card when read back. A port no card claimed is not.
        /// </summary>
        [Test]
        public void On_RecordsTheCardsPorts_NamedBySlotAndCard_AndNoOtherPort()
        {
            (IsaBus bus, IsaBusTests.TestBoard board, TestCard8 _) = OneCard();
            IsaBusActivitySource trace = bus.Activity;
            trace.SetTracing(true);

            board.Bus.WriteIO(0x302, 0x5A);
            byte read = board.Bus.ReadIO(0x302);
            board.Bus.WriteIO(0x060, 0x01);   // no card claimed it
            board.Bus.WriteIO(0x304, 0x01);   // just past the card's four ports

            BusTraceRecorder r = trace.Recorder;
            Assert.That(read, Is.EqualTo(0x5A));
            Assert.That(r.Count, Is.EqualTo(2), Lines(trace));
            Assert.That(r.Get(0).Kind, Is.EqualTo(BusActivityKind.IoWrite));
            Assert.That(r.Get(0).Address, Is.EqualTo(0x302u));
            Assert.That(r.Get(0).Value, Is.EqualTo(0x5Au));
            Assert.That(r.Get(0).Member, Is.EqualTo(1), "slot 1");
            Assert.That(r.Get(1).Kind, Is.EqualTo(BusActivityKind.IoRead));
            Assert.That(trace.DescribeRecord(r.Get(0)), Is.EqualTo("slot 1 (Test 8-bit card): I/O write 0302h = 5Ah"));
            Assert.That(trace.DescribeRecord(r.Get(1)), Is.EqualTo("slot 1 (Test 8-bit card): I/O read  0302h = 5Ah"));
        }

        /// <summary>
        /// A card's interrupt line is recorded when the card's level changes, not when it says
        /// the same level again.
        /// </summary>
        [Test]
        public void IrqLine_IsRecordedWhenTheCardsLevelChanges()
        {
            (IsaBus bus, IsaBusTests.TestBoard _, TestCard8 card) = OneCard();
            IsaBusActivitySource trace = bus.Activity;
            trace.SetTracing(true);

            card.Drive(true);
            card.Drive(true);
            card.Drive(false);

            BusTraceRecorder r = trace.Recorder;
            Assert.That(r.Count, Is.EqualTo(2), Lines(trace));
            Assert.That(trace.DescribeRecord(r.Get(0)), Is.EqualTo("slot 1 (Test 8-bit card): IRQ 5 raised"));
            Assert.That(trace.DescribeRecord(r.Get(1)), Is.EqualTo("slot 1 (Test 8-bit card): IRQ 5 lowered"));
        }

        /// <summary>
        /// A card taken out while it drives its line lets go of it, and the trace shows the line
        /// drop.
        /// </summary>
        [Test]
        public void CardTakenOut_WhileDrivingItsLine_RecordsTheLineDropping()
        {
            (IsaBus bus, IsaBusTests.TestBoard board, TestCard8 card) = OneCard();
            IsaBusActivitySource trace = bus.Activity;
            trace.SetTracing(true);
            card.Drive(true);

            bus.Remove(1);

            Assert.That(board.Lines[5], Is.False);
            Assert.That(trace.Recorder.Count, Is.EqualTo(2), Lines(trace));
            Assert.That(trace.DescribeRecord(trace.Recorder.Get(1)), Is.EqualTo("slot 1 (Test 8-bit card): IRQ 5 lowered"),
                "the card's name stays with the slot for its records");
        }

        /// <summary>
        /// A DMA request is recorded when the card's request changes, with its channel.
        /// </summary>
        [Test]
        public void DmaRequest_IsRecordedWhenItChanges()
        {
            IsaBusTests.TestBoard board = new IsaBusTests.TestBoard();
            IsaBus bus = new IsaBus(board, new[] { IsaSlotWidth.Bits8 });
            TestDmaCard card = new TestDmaCard();
            bus.Insert(1, card, IsaJumperSettings.Defaults(typeof(TestDmaCard)), IsaCardRoms.Empty);
            bus.Activity.SetTracing(true);

            card.Request(true);
            card.Request(true);
            card.Request(false);

            BusTraceRecorder r = bus.Activity.Recorder;
            Assert.That(board.DmaRequests[1], Is.False, "the request still reaches the board");
            Assert.That(r.Count, Is.EqualTo(2), Lines(bus.Activity));
            Assert.That(bus.Activity.DescribeRecord(r.Get(0)), Is.EqualTo("slot 1 (Test DMA card): DMA 1 request on"));
            Assert.That(bus.Activity.DescribeRecord(r.Get(1)), Is.EqualTo("slot 1 (Test DMA card): DMA 1 request off"));
        }

        /// <summary>
        /// A card filter, by slot number or by card id, limits what is recorded to that card.
        /// </summary>
        [Test]
        public void CardFilter_RecordsOnlyThatCard()
        {
            (IsaBus bus, IsaBusTests.TestBoard board) = TwoCards();
            IsaBusActivitySource trace = bus.Activity;
            trace.SetTracing(true);

            Assert.That(trace.TrySetFilter("card:2", out string error), Is.True, error);
            board.Bus.WriteIO(0x300, 0x01);
            board.Bus.WriteIO(0x310, 0x02);
            Assert.That(trace.Recorder.Count, Is.EqualTo(1), Lines(trace));
            Assert.That(trace.Recorder.Get(0).Address, Is.EqualTo(0x310u));

            Assert.That(trace.TrySetFilter("card:test8", out error), Is.True, error);
            board.Bus.WriteIO(0x300, 0x03);
            board.Bus.WriteIO(0x310, 0x04);
            Assert.That(trace.Recorder.Count, Is.EqualTo(3), "the card id matches both cards: " + Lines(trace));
        }

        /// <summary>
        /// A port filter limits the I/O records to those ports.
        /// </summary>
        [Test]
        public void PortFilter_RecordsOnlyThosePorts()
        {
            (IsaBus bus, IsaBusTests.TestBoard board) = TwoCards();
            IsaBusActivitySource trace = bus.Activity;
            Assert.That(trace.TrySetFilter("port:301,312-313", out string error), Is.True, error);
            trace.SetTracing(true);

            for (uint port = 0x300; port <= 0x313; port++)
            {
                board.Bus.WriteIO((ushort)port, 0x00);
            }

            BusTraceRecorder r = trace.Recorder;
            Assert.That(r.Count, Is.EqualTo(3), Lines(trace));
            Assert.That(r.Get(0).Address, Is.EqualTo(0x301u));
            Assert.That(r.Get(1).Address, Is.EqualTo(0x312u));
            Assert.That(r.Get(2).Address, Is.EqualTo(0x313u));
        }

        /// <summary>
        /// A kind filter limits what is recorded to those kinds: interrupts only, then writes only.
        /// </summary>
        [Test]
        public void KindFilter_RecordsOnlyThoseKinds()
        {
            (IsaBus bus, IsaBusTests.TestBoard board, TestCard8 card) = OneCard();
            IsaBusActivitySource trace = bus.Activity;
            trace.SetTracing(true);

            Assert.That(trace.TrySetFilter("kind:irq", out string error), Is.True, error);
            board.Bus.WriteIO(0x300, 0x01);
            card.Drive(true);
            Assert.That(trace.Recorder.Count, Is.EqualTo(1), Lines(trace));
            Assert.That(trace.Recorder.Get(0).Kind, Is.EqualTo(BusActivityKind.Control));

            Assert.That(trace.TrySetFilter("kind:out", out error), Is.True, error);
            board.Bus.ReadIO(0x300);
            board.Bus.WriteIO(0x300, 0x02);
            card.Drive(false);
            Assert.That(trace.Recorder.Count, Is.EqualTo(2), Lines(trace));
            Assert.That(trace.Recorder.Get(1).Kind, Is.EqualTo(BusActivityKind.IoWrite));
        }

        /// <summary>
        /// A term with a minus sign takes those events away from what is recorded: the port, then the interrupts.
        /// </summary>
        [Test]
        public void TermWithMinus_TakesThoseEventsAwayFromWhatIsRecorded()
        {
            (IsaBus bus, IsaBusTests.TestBoard board, TestCard8 card) = OneCard();
            IsaBusActivitySource trace = bus.Activity;
            trace.SetTracing(true);

            Assert.That(trace.TrySetFilter("-port:300", out string error), Is.True, error);
            board.Bus.WriteIO(0x300, 0x01);
            board.Bus.WriteIO(0x301, 0x02);
            card.Drive(true);
            Assert.That(trace.Recorder.Count, Is.EqualTo(2), Lines(trace));
            Assert.That(trace.Recorder.Get(0).Address, Is.EqualTo(0x301u));
            Assert.That(trace.Recorder.Get(1).Kind, Is.EqualTo(BusActivityKind.Control), "an interrupt has no port, so -port: leaves it");

            Assert.That(trace.TrySetFilter("kind:io,irq -kind:irq", out error), Is.True, error);
            card.Drive(false);
            board.Bus.ReadIO(0x300);
            Assert.That(trace.Recorder.Count, Is.EqualTo(3), Lines(trace));
            Assert.That(trace.Recorder.Get(2).Kind, Is.EqualTo(BusActivityKind.IoRead));

            Assert.That(trace.TrySetFilter(string.Empty, out error), Is.True, error);
            card.Drive(true);
            Assert.That(trace.Recorder.Count, Is.EqualTo(4), "an empty filter takes nothing away any more");
        }

        /// <summary>
        /// A watch on this bus (bus.wait, bus.stop) takes the bus's filter words, a minus sign too: it is hit by the
        /// interrupt it asks for and not by a port access; no words at all are refused with the list of words.
        /// </summary>
        [Test]
        public void Watch_TakesTheFilterWordsOfTheBus()
        {
            (IsaBus bus, IsaBusTests.TestBoard board, TestCard8 card) = OneCard();
            IsaBusActivitySource trace = bus.Activity;
            trace.SetTracing(true);
            List<BusActivityKind> hits = new List<BusActivityKind>();
            Assert.That(BusTraceWatch.TryCreate(trace, "kind:irq,io -kind:io", (BusTraceWatch w, in BusTraceRecord r) => hits.Add(r.Kind), out BusTraceWatch? watch, out string error), Is.True, error);
            watch!.Start();

            board.Bus.WriteIO(0x300, 0x01);
            Assert.That(hits, Is.Empty, "a port access is taken away");
            card.Drive(true);
            Assert.That(hits, Is.EqualTo(new[] { BusActivityKind.Control }));
            watch.Stop();
            card.Drive(false);
            Assert.That(hits, Has.Count.EqualTo(1), "a stopped watch is hit no more");

            Assert.That(BusTraceWatch.TryCreate(trace, "  ", (BusTraceWatch w, in BusTraceRecord r) => { }, out _, out error), Is.False);
            Assert.That(error, Does.Contain("Say which event"));
            Assert.That(BusTraceWatch.TryCreate(trace, "addr:300", (BusTraceWatch w, in BusTraceRecord r) => { }, out _, out error), Is.False);
            Assert.That(error, Does.Contain("addr"));
            Assert.That(BusTraceWatch.HelpFor(trace), Does.EndWith("the filter words of the bus, a minus sign in front to leave events out: kind:, port:, card:, irq:, dma:, value:, text:\"words\""));
        }

        /// <summary>
        /// The bus hands out its fields, and each gives the right number for a recorded event: a filter for what is
        /// shown picks the events by kind, port, card, interrupt line and value.
        /// </summary>
        [Test]
        public void Fields_GiveTheNumbersOfARecordedEvent()
        {
            (IsaBus bus, IsaBusTests.TestBoard board, TestCard8 card) = OneCard();
            IsaBusActivitySource trace = bus.Activity;
            trace.SetTracing(true);
            board.Bus.WriteIO(0x302, 0x5A);   // record 0
            board.Bus.ReadIO(0x301);          // record 1
            card.Drive(true);                 // record 2: the card's interrupt line
            BusTraceRecorder r = trace.Recorder;
            Assert.That(r.Count, Is.EqualTo(3), Lines(trace));
            long irqLine = r.Get(2).Address;

            Assert.That(Shown(trace, "kind:out"), Is.EqualTo("0"));
            Assert.That(Shown(trace, "kind:in"), Is.EqualTo("1"));
            Assert.That(Shown(trace, "kind:io"), Is.EqualTo("0 1"));
            Assert.That(Shown(trace, "kind:irq"), Is.EqualTo("2"));
            Assert.That(Shown(trace, "kind:io port:302"), Is.EqualTo("0"));
            Assert.That(Shown(trace, "kind:io value:5A"), Is.EqualTo("0"));
            Assert.That(Shown(trace, "who:1"), Is.EqualTo("0 1 2"));
            Assert.That(Shown(trace, "slot:2"), Is.EqualTo(string.Empty));
            Assert.That(Shown(trace, "kind:irq irq:" + irqLine), Is.EqualTo("2"));
            Assert.That(Shown(trace, "-irq:" + irqLine), Is.EqualTo("0 1"));
            Assert.That(Shown(trace, "text:\"write 0302h\""), Is.EqualTo("0"));
        }

        /// <summary>
        /// A filter the bus cannot use is refused in plain words, and the old one stays.
        /// </summary>
        /// <param name="text">
        /// The refused filter.
        /// </param>
        /// <param name="expected">
        /// Words the refusal must contain.
        /// </param>
        [TestCase("addr:300", "has no 'addr:'. It knows: kind:, port:, card:, irq:, dma:, value:")]
        [TestCase("-kind:fetch", "It takes in, out, io, irq, dma")]
        [TestCase("port:3F8-3F0", "is not a port or port range")]
        [TestCase("port:10000", "is not a port or port range")]
        [TestCase("kind:fetch", "is not a kind the ISA bus records")]
        [TestCase("card:7", "No card in the ISA slots is '7'")]
        [TestCase("card:sound", "No card in the ISA slots is 'sound'")]
        [TestCase("port", "is not a filter term")]
        public void BadFilter_IsRefused_AndTheOldOneStays(string text, string expected)
        {
            (IsaBus bus, IsaBusTests.TestBoard _, TestCard8 _) = OneCard();
            IsaBusActivitySource trace = bus.Activity;
            Assert.That(trace.TrySetFilter("kind:irq", out string error), Is.True, error);

            Assert.That(trace.TrySetFilter(text, out error), Is.False);
            Assert.That(error, Does.Contain(expected));
            Assert.That(trace.FilterText, Is.EqualTo("kind:irq"));
        }

        /// <summary>
        /// A card put in while the trace is on is recorded at once: the port table follows the
        /// cards.
        /// </summary>
        [Test]
        public void CardPutInWhileOn_IsRecorded()
        {
            IsaBusTests.TestBoard board = new IsaBusTests.TestBoard();
            IsaBus bus = new IsaBus(board, new[] { IsaSlotWidth.Bits8 });
            bus.Activity.SetTracing(true);
            bus.Insert(1, new TestCard8("latch"), IsaJumperSettings.Defaults(typeof(TestCard8)), IsaCardRoms.Empty);

            board.Bus.WriteIO(0x300, 0x01);

            Assert.That(bus.Activity.Recorder.Count, Is.EqualTo(1));
        }

        /// <summary>
        /// Full, keeping the first: later events are refused and counted as lost. Keeping the
        /// newest: the oldest go, and the record numbers show the gap.
        /// </summary>
        [Test]
        public void FullStore_KeepsTheFirst_OrTheNewest()
        {
            (IsaBus bus, IsaBusTests.TestBoard board, TestCard8 _) = OneCard();
            IsaBusActivitySource trace = bus.Activity;
            trace.Recorder.Resize(2);
            trace.SetTracing(true);
            for (int i = 1; i <= 3; i++)
            {
                board.Bus.WriteIO(0x300, (byte)i);
            }
            Assert.That(trace.Recorder.Count, Is.EqualTo(2));
            Assert.That(trace.Recorder.Lost, Is.EqualTo(1));
            Assert.That(trace.Recorder.Get(0).Value, Is.EqualTo(1u));
            Assert.That(trace.Recorder.Get(1).Value, Is.EqualTo(2u));

            trace.Recorder.Clear();
            trace.Recorder.Mode = BusTraceFullMode.KeepNewest;
            for (int i = 1; i <= 3; i++)
            {
                board.Bus.WriteIO(0x300, (byte)i);
            }
            Assert.That(trace.Recorder.Count, Is.EqualTo(2));
            Assert.That(trace.Recorder.Lost, Is.EqualTo(1));
            Assert.That(trace.Recorder.Get(0).Value, Is.EqualTo(2u));
            Assert.That(trace.Recorder.Get(0).Number, Is.EqualTo(2L));
            Assert.That(trace.Recorder.Get(1).Value, Is.EqualTo(3u));
        }

        /// <summary>
        /// Each record carries the time the clock gave when it was recorded.
        /// </summary>
        [Test]
        public void Records_CarryTheClocksTime()
        {
            (IsaBus bus, IsaBusTests.TestBoard board, TestCard8 _) = OneCard();
            ulong now = 1000;
            bus.Activity.Clock = () => now;
            bus.Activity.SetTracing(true);

            board.Bus.WriteIO(0x300, 0x01);
            now = 2500;
            board.Bus.WriteIO(0x300, 0x02);

            Assert.That(bus.Activity.Recorder.Get(0).Time, Is.EqualTo(1000UL));
            Assert.That(bus.Activity.Recorder.Get(1).Time, Is.EqualTo(2500UL));
        }

        /// <summary>
        /// While a window watches, the recorded events also reach its heat map, named by card in
        /// the recent-events list; what the filter turned away reaches neither.
        /// </summary>
        [Test]
        public void WatchedByAWindow_RecordedEventsReachTheHeatMapToo()
        {
            (IsaBus bus, IsaBusTests.TestBoard board, TestCard8 card) = OneCard();
            IsaBusActivitySource trace = bus.Activity;
            BusActivityMap map = new BusActivityMap(trace.Extent);
            trace.Attach(map);
            trace.SetTracing(true);
            Assert.That(trace.TrySetFilter("kind:out,irq", out string error), Is.True, error);

            board.Bus.WriteIO(0x301, 0x7E);
            board.Bus.ReadIO(0x301);
            card.Drive(true);
            Recent recent = new Recent();
            int drained = trace.Pump(recent);
            trace.Detach();

            Assert.That(drained, Is.EqualTo(2));
            Assert.That(map.HitsAt(map.CellOf(0x301), BusActivityKind.IoWrite), Is.EqualTo(1u));
            Assert.That(map.HitsAt(map.CellOf(IsaBusActivitySource.IrqPositionBase + 5), BusActivityKind.Control), Is.EqualTo(1u));
            Assert.That(trace.DescribeSample(recent.Samples[0]), Is.EqualTo("slot 1 (Test 8-bit card): I/O write 0301h = 7Eh"));
            Assert.That(trace.DescribeSample(recent.Samples[1]), Is.EqualTo("slot 1 (Test 8-bit card): IRQ 5 raised"));
            Assert.That(trace.DescribePosition(IsaBusActivitySource.IrqPositionBase + 5), Is.EqualTo("IRQ 5"));
            Assert.That(trace.DescribePosition(IsaBusActivitySource.DmaPositionBase + 3), Is.EqualTo("DMA channel 3"));
            Assert.That(trace.IsTracing, Is.True, "detaching the window leaves the trace switch alone");
        }

        // A bus with one 8-bit slot and the 8-bit test card in it, at 300h and IRQ 5.
        private static (IsaBus, IsaBusTests.TestBoard, TestCard8) OneCard()
        {
            IsaBusTests.TestBoard board = new IsaBusTests.TestBoard();
            IsaBus bus = new IsaBus(board, new[] { IsaSlotWidth.Bits8 });
            TestCard8 card = new TestCard8("latch");
            bus.Insert(1, card, IsaJumperSettings.Defaults(typeof(TestCard8)), IsaCardRoms.Empty);
            return (bus, board, card);
        }

        // A bus with two 8-bit test cards: slot 1 at 300h, slot 2 at 310h.
        private static (IsaBus, IsaBusTests.TestBoard) TwoCards()
        {
            IsaBusTests.TestBoard board = new IsaBusTests.TestBoard();
            IsaBus bus = new IsaBus(board, new[] { IsaSlotWidth.Bits8, IsaSlotWidth.Bits8 });
            bus.Insert(1, new TestCard8("latch A"), IsaJumperSettings.Defaults(typeof(TestCard8)), IsaCardRoms.Empty);
            IsaJumperSettings second = IsaJumperSettings.Defaults(typeof(TestCard8));
            second.Set("base", "310");
            bus.Insert(2, new TestCard8("latch B"), second, IsaCardRoms.Empty);
            return (bus, board);
        }

        // The system bus's I/O hook (the compiler's field behind the event), to prove who is on it.
        private static Delegate? IoHookOf(SystemBus bus)
        {
            FieldInfo? field = typeof(SystemBus).GetField("IOAccessed", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, "SystemBus.IOAccessed is a field-like event");
            return (Delegate?)field!.GetValue(bus);
        }

        // The indexes of the recorded events a filter for what is shown lets through, as "0 2".
        private static string Shown(IsaBusActivitySource trace, string text)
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

        // Every record in words, for a failure message.
        private static string Lines(IsaBusActivitySource trace)
        {
            List<string> lines = new List<string>();
            for (int i = 0; i < trace.Recorder.Count; i++)
            {
                lines.Add(trace.DescribeRecord(trace.Recorder.Get(i)));
            }
            return string.Join(" | ", lines);
        }

        // Collects drained heat-map samples.
        private sealed class Recent : IBusActivityRecentSink
        {
            public List<BusActivitySample> Samples { get; } = new List<BusActivitySample>();

            public void Add(BusActivitySample sample) => Samples.Add(sample);
        }
    }

    /// <summary>
    /// A test card that claims DMA channel 1 and nothing else, and asks for transfers on it.
    /// </summary>
    [IsaCard(Id = "testdma", Name = "Test DMA card", Width = IsaSlotWidth.Bits8)]
    public sealed class TestDmaCard : IIsaCard
    {
        private IIsaSlot? _slot;

        /// <inheritdoc/>
        public IsaResources GetResources(IsaJumperSettings settings) => new IsaResources().AddDma(1);

        /// <inheritdoc/>
        public IReadOnlyList<IsaSerialPort> GetSerialPorts(IsaJumperSettings settings) => Array.Empty<IsaSerialPort>();

        /// <inheritdoc/>
        public void Install(IIsaSlot slot, IsaJumperSettings settings, IsaCardRoms roms)
        {
            _slot = slot;
        }

        /// <inheritdoc/>
        public void Uninstall()
        {
            _slot = null;
        }

        /// <inheritdoc/>
        public void Reset()
        {
        }

        /// <summary>
        /// Drives the card's DMA request on channel 1.
        /// </summary>
        /// <param name="level">
        /// True to ask for a transfer.
        /// </param>
        public void Request(bool level)
        {
            _slot!.SetDmaRequest(1, level);
        }
    }
}
