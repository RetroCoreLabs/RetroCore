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
    /// <summary>The picture of a bus's lines over time, and the scale that folds its quiet times.</summary>
    [TestFixture]
    public sealed class BusLinePictureTests
    {
        private const int A = 0;
        private const int B = 1;

        private TwoLineBus _bus = null!;

        /// <summary>A bus with the lines A and B.</summary>
        [SetUp]
        public void SetUp()
        {
            _bus = new TwoLineBus();
        }

        /// <summary>Two members on one line give a stretch each time who holds it changes.</summary>
        [Test]
        public void ALine_IsCutWhereItsHoldersChange()
        {
            _bus.Pull(100, A, -1, 0b01);
            _bus.Pull(200, A, 8, 0b01);
            _bus.Release(300, A, -1, 0b01);
            _bus.Release(400, A, 8, 0b00);

            BusLinePicture picture = Read(50, 500, 0);

            Assert.That(Words(picture), Is.EqualTo(new[] { "A 100-200 -1", "A 200-300 -1", "A 300-400 8" }));
            Assert.That(picture.Spans[1].Holders, Is.EqualTo((1UL << 0) | (1UL << 9)), "both");
            Assert.That((picture.Start, picture.End, picture.ChangesInAll), Is.EqualTo((50UL, 500UL, 4)));
        }

        /// <summary>A line that was low before the first change known is drawn low, by nobody known.</summary>
        [Test]
        public void ALineLowFromBefore_HasNoKnownHolder()
        {
            _bus.Pull(100, A, -1, 0b11);
            _bus.Release(150, B, 8, 0b01);

            BusLinePicture picture = Read(50, 200, 0);

            Assert.That(Words(picture), Is.EqualTo(new[] { "B 50-150 -2", "A 100-200 -1" }));
        }

        /// <summary>A picture that starts further on still knows who held a line from earlier.</summary>
        [Test]
        public void APictureFurtherOn_KnowsWhoHeldTheLine()
        {
            _bus.Pull(100, A, 8, 0b01);
            _bus.Pull(200, B, -1, 0b11);
            _bus.Release(300, B, -1, 0b01);
            _bus.Release(400, A, 8, 0b00);

            BusLinePicture picture = Read(50, 500, 2);

            Assert.That((picture.FirstChange, picture.Start), Is.EqualTo((2, 300UL)));
            Assert.That(Words(picture), Is.EqualTo(new[] { "A 300-400 8" }));
        }

        /// <summary>More changes than one picture holds: it ends where the next one starts.</summary>
        [Test]
        public void ALongStretch_IsCutAtTheMostOnePictureHolds()
        {
            for (int i = 0; i < BusLinePicture.MostChanges; i++)
            {
                _bus.Pull((ulong)(100 + (i * 20)), A, -1, 0b01);
                _bus.Release((ulong)(110 + (i * 20)), A, -1, 0b00);
            }

            BusLinePicture picture = Read(0, ulong.MaxValue, 0);

            Assert.That(picture.ChangesInAll, Is.EqualTo(2 * BusLinePicture.MostChanges));
            Assert.That(picture.Spans, Has.Count.EqualTo(BusLinePicture.MostChanges / 2));
            Assert.That(picture.End, Is.EqualTo(100UL + (BusLinePicture.MostChanges / 2 * 20)));
        }

        /// <summary>When the store dropped the start the picture says so and starts where it can.</summary>
        [Test]
        public void ALostStart_IsSaid()
        {
            _bus.LineRecorder!.Resize(2);
            _bus.Pull(100, A, -1, 0b01);
            _bus.Release(200, A, -1, 0b00);
            _bus.Pull(300, B, 8, 0b10);

            BusLinePicture picture = Read(50, 400, 0);

            Assert.That((picture.StartIsLost, picture.Start), Is.EqualTo((true, 200UL)));
            Assert.That(Words(picture), Is.EqualTo(new[] { "B 300-400 8" }));
            Assert.That(Read(200, 400, 0, 2).StartIsLost, Is.False);
        }

        /// <summary>The transfer's bytes and marks come along; those before and after do not.</summary>
        [Test]
        public void BytesAndMarks_OfTheTransfer_ComeAlong()
        {
            _bus.Recorder.Add(90, TwoLineBus.ByteAddress, 0x11, BusActivityKind.Data, 8);
            _bus.Recorder.Add(150, TwoLineBus.ByteAddress, 0x22, BusActivityKind.Data, 8);
            _bus.Recorder.AddMarker(3, 160, "here");
            _bus.Recorder.Add(250, TwoLineBus.ByteAddress, 0x33, BusActivityKind.Data, 8);

            BusLinePicture picture = Read(100, 200, 0, 2, 3);

            Assert.That(picture.Bytes, Has.Count.EqualTo(1));
            Assert.That(picture.Bytes[0].Value, Is.EqualTo(0x22));
            Assert.That(picture.MarkTexts, Is.EqualTo(new[] { "here" }));
            Assert.That(picture.Moments, Is.EqualTo(new[] { 150UL, 160UL }));
        }

        /// <summary>
        /// A transfer's record starts at its first whole byte; the picture starts where the computer
        /// pulled the call line before it, and ends when the lines are let go, before the next call.
        /// </summary>
        [Test]
        public void TheCallBefore_AndTheLettingGoAfter_AreShown()
        {
            _bus.Calls = A;
            _bus.Order();
            _bus.Pull(10, B, 8, 0b10);          // record 1: something earlier
            _bus.Pull(100, A, -1, 0b11);        // 2: the call
            _bus.Release(120, B, 8, 0b01);      // 3
            _bus.Pull(150, B, 8, 0b11);         // 4: the first record of the transfer
            _bus.Release(200, A, -1, 0b10);     // 5: let go after it
            _bus.Release(210, B, 8, 0b00);      // 6
            _bus.Pull(300, A, -1, 0b01);        // 7: the next call

            BusLinePicture picture = Read(150, 150, 0, 4, 4);

            Assert.That((picture.Start, picture.End, picture.ChangesInAll), Is.EqualTo((100UL, 210UL, 5)));
            Assert.That(picture.Describe(160), Is.EqualTo("A low (not known who), B low (not known who)"));
            Assert.That(picture.Describe(205), Is.EqualTo("A high, B low (not known who)"));
        }

        /// <summary>A place gives back the moment it shows, also inside and after a fold.</summary>
        [Test]
        public void TheScale_GoesBothWays()
        {
            BusTimeScale scale = new BusTimeScale(1000, new[] { 1010UL, 1020UL, 9020UL, 9030UL }, perCycle: 2, foldWidth: 40);

            Assert.That(scale.MomentAt(20, out bool folded), Is.EqualTo(1010));
            Assert.That(folded, Is.False);
            Assert.That(scale.MomentAt(80, out folded), Is.EqualTo(5020));
            Assert.That(folded, Is.True);
            Assert.That(scale.MomentAt(120, out folded), Is.EqualTo(9020));
            Assert.That(folded, Is.False);
        }

        /// <summary>An empty trace gives an empty picture.</summary>
        [Test]
        public void NothingRecorded_GivesAnEmptyPicture()
        {
            BusLinePicture picture = Read(0, 1000, 5);

            Assert.That((picture.ChangesInAll, picture.Spans.Count, picture.StartIsLost), Is.EqualTo((0, 0, false)));
        }

        /// <summary>A long quiet time takes the width of its strip, and time after it goes on at the same scale.</summary>
        [Test]
        public void TheScale_FoldsALongQuietTime()
        {
            BusTimeScale scale = new BusTimeScale(1000, new[] { 1010UL, 1020UL, 9020UL, 9030UL }, perCycle: 2, foldWidth: 40);

            Assert.That(scale.FoldCount, Is.EqualTo(1));
            scale.Fold(0, out double place, out ulong cycles);
            Assert.That((place, cycles), Is.EqualTo((60.0, 7980UL)), "20 stay open at each side");
            Assert.That(scale.PlaceOf(1000), Is.Zero);
            Assert.That(scale.PlaceOf(1020), Is.EqualTo(40));
            Assert.That(scale.PlaceOf(5020), Is.EqualTo(80), "half way the strip");
            Assert.That(scale.PlaceOf(9020), Is.EqualTo(120));
            Assert.That(scale.PlaceOf(9030), Is.EqualTo(140));
            Assert.That(scale.PlaceOf(990), Is.EqualTo(-20));
        }

        // A transfer from one record number to another; its times are asked for by the test.
        private BusLinePicture Read(ulong start, ulong end, int first, long firstRecord = 0, long lastRecord = long.MaxValue - 1)
        {
            BusTransfer transfer = new BusTransfer(1, firstRecord, start) { LastRecord = lastRecord, End = end };
            return BusLinePicture.Read(_bus, _bus, transfer, first);
        }

        private static List<string> Words(BusLinePicture picture)
        {
            List<string> words = new List<string>();
            for (int i = 0; i < picture.Spans.Count; i++)
            {
                BusLineSpan span = picture.Spans[i];
                words.Add(picture.LineNames[span.Line] + " " + span.Start + "-" + span.End + " " + span.FirstHolder);
            }
            return words;
        }

        /// <summary>A bus with two lines and a store of its own for their changes.</summary>
        private sealed class TwoLineBus : TracedBusActivitySourceBase, IBusLineSource
        {
            public const uint ByteAddress = 9;

            public TwoLineBus()
                : base("Two", "Line", 2, BusActivityKind.Control, linesApart: true)
            {
            }

            public int Calls { get; set; } = -1;

            /// <summary>Gets no key: this bus has no filter of its own.</summary>
            protected override string[] OwnFilterKeys => System.Array.Empty<string>();

            public int CallLine => Calls;

            public override string FilterHelp => string.Empty;

            public IReadOnlyList<string> LineNames { get; } = new[] { "A", "B" };

            // Both stores count on with one counter, as the buses of a machine do.
            public void Order()
            {
                BusTraceOrder order = new BusTraceOrder();
                Recorder.Order = order;
                LineRecorder!.Order = order;
            }

            public void Pull(ulong time, int line, int member, uint low) => LineRecorder!.Add(time, (uint)line, low | 0x100, BusActivityKind.Control, member);

            public void Release(ulong time, int line, int member, uint low) => LineRecorder!.Add(time, (uint)line, low, BusActivityKind.Control, member);

            public void ReadLines(List<BusLineState> into) => into.Clear();

            public bool TryReadChange(in BusTraceRecord record, out BusLineChange change)
            {
                change = new BusLineChange((int)record.Address, record.Member, (record.Value & 0x100) != 0, record.Value & 3);
                return record.Kind == BusActivityKind.Control;
            }

            public bool TryReadByte(in BusTraceRecord record, out BusByteMark mark)
            {
                mark = new BusByteMark(record.Time, (byte)record.Value, record.Member, string.Empty, 0);
                return record.Kind == BusActivityKind.Data;
            }

            public override string DescribePosition(ulong position) => LineNames[(int)position];

            public override string DescribeSample(BusActivitySample sample) => string.Empty;

            public override string DescribeRecord(in BusTraceRecord record) => string.Empty;

            protected override void Hook()
            {
            }

            protected override void Unhook()
            {
            }

            protected override bool CheckTerm(in BusTraceFilterTerm term, out string error)
            {
                error = "none";
                return false;
            }

            protected override void Compile(IReadOnlyList<BusTraceFilterTerm> terms)
            {
            }
        }
    }
}
