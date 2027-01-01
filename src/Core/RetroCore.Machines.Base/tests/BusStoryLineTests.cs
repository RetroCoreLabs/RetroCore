//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Machines.Base.Tests
{
    /// <summary>The story of a bus in lines, and the bytes of one step.</summary>
    [TestFixture]
    public class BusStoryLineTests
    {
        private const double Clock = 1000;

        private readonly List<BusTransferRow> _rows = new List<BusTransferRow>();
        private readonly List<BusStoryLine> _lines = new List<BusStoryLine>();
        private Source _source = null!;

        /// <summary>A bus without traffic.</summary>
        [SetUp]
        public void SetUp()
        {
            _rows.Clear();
            _lines.Clear();
            _source = new Source();
        }

        /// <summary>Good reads of one device are one line; another device, a fault and a mark each part them.</summary>
        [Test]
        public void TheSameWork_IsOneLine()
        {
            Add(3, "read", 100, 10);
            Add(3, "read", 110, 10);
            Add(1, "read", 7, 1);
            Add(3, "read", 200, 10);
            BusTransfer bad = Add(3, "read", 300, 10);
            bad.IsFailed = true;
            bad.Cause = "The disk is worn.";
            Add(3, "read", 310, 10);
            Add(3, "read", 320, 10);
            BusTransfer on = Add(3, "read", 330, 10);
            on.IsFinished = false;
            Tell(BusTransferFilter.None, string.Empty, new BusTraceMark(65, 65, "here"));

            Assert.That(Texts(), Is.EqualTo(new[]
            {
                "Disk 3: read 2 times, blocks 100 to 119",
                "Disk 1: read 1 blocks from block 7",
                "Disk 3: read 10 blocks from block 200",
                "Disk 3: read 10 blocks from block 300",
                "Disk 3: read 10 blocks from block 310",
                "here",
                "Disk 3: read 2 times, blocks 320 to 339",
            }));
            Assert.That(_lines[0].Bytes, Is.EqualTo("1,024 bytes"));
            Assert.That(_lines[0].Holds(1) && _lines[0].Holds(2) && !_lines[0].Holds(3), Is.True);
            Assert.That(_lines[3].IsFailed, Is.True);
            Assert.That(_lines[3].Cause, Is.EqualTo("The disk is worn."));
            Assert.That(_lines[5].IsMark, Is.True);
            Assert.That(_lines[6].Took, Is.EqualTo("going on"));
        }

        /// <summary>Only errors, only one device, and words to find.</summary>
        [Test]
        public void TheFilter_AndTheWords()
        {
            Add(3, "read", 100, 10);
            Add(1, "read", 7, 1);
            BusTransfer bad = Add(3, "read", 300, 10);
            bad.IsFailed = true;
            bad.Cause = "The disk is worn.";

            Tell(new BusTransferFilter(3, BusTransferFilter.Every, false), string.Empty);
            Assert.That(_lines, Has.Count.EqualTo(2));
            Tell(new BusTransferFilter(BusTransferFilter.Every, BusTransferFilter.Every, true), string.Empty);
            Assert.That(Texts(), Is.EqualTo(new[] { "Disk 3: read 10 blocks from block 300" }));
            Tell(BusTransferFilter.None, "WORN");
            Assert.That(_lines, Has.Count.EqualTo(1));
            Tell(BusTransferFilter.None, "nothing");
            Assert.That(_lines, Is.Empty);
        }

        /// <summary>The bytes of a step are cut out of the bytes of the transfer.</summary>
        [Test]
        public void TheBytesOfAStep_AreItsOwn()
        {
            BusTransfer transfer = new BusTransfer(1, 1, 0);
            transfer.Steps.Add(new BusTransferStep(1, 0, -1, "says") { Raw = new byte[] { 0x28, 0x01 } });
            transfer.Steps.Add(new BusTransferStep(2, 0, 3, "sends") { Bytes = 2 });
            transfer.Steps.Add(new BusTransferStep(3, 0, 3, "sends") { Bytes = 3 });
            transfer.DataFromDevice!.AddRange(new byte[] { 1, 2, 0x41, 0x42, 0x43 });
            List<string> lines = new List<string>();

            BusTransferBytes.ReadStep(_source, transfer, 0, lines);
            Assert.That(lines[0], Does.StartWith("0000  28 01 "));
            BusTransferBytes.ReadStep(_source, transfer, 2, lines);
            Assert.That(lines[0], Does.StartWith("0000  41 42 43 ").And.EndsWith("ABC"));

            transfer.DataFromDevice.RemoveAt(0);
            BusTransferBytes.ReadStep(_source, transfer, 2, lines);
            Assert.That(lines, Is.Empty, "which bytes are its own is not known");
        }

        /// <summary>The newest entries of several lists, a mark on two of them counted once.</summary>
        [Test]
        public void TheNewestEntries_AreTheEndOfTheWholeList()
        {
            Source other = new Source("isa");
            for (int i = 1; i <= 40; i++)
            {
                (i % 3 == 0 ? other : _source).Recorder.AddMarker(i, (ulong)i, "mark " + i);
                if (i == 35) other.Recorder.AddMarker(i, (ulong)i, "mark " + i);
            }
            BusTraceTimeline all = new BusTraceTimeline(
                new[] { new DebugBusEntry("scsi", BusKind.Scsi, _source, _source), new DebugBusEntry("isa", BusKind.Isa, other, other) }, null);
            List<BusTraceTimelineEntry> newest = new List<BusTraceTimelineEntry>();
            all.ReadNewest(10, newest);
            Assert.That(newest, Has.Count.EqualTo(10));
            for (int i = 0; i < 10; i++) Assert.That(newest[i].Number, Is.EqualTo(31 + i));
            newest.Clear();
            all.ReadNewest(1000, newest);
            Assert.That(newest, Has.Count.EqualTo(40));
        }

        private BusTransfer Add(int member, string work, long block, long blocks)
        {
            int id = _source.All.Count + 1;
            BusTransfer transfer = new BusTransfer(id, id * 10, (ulong)(id * 10))
            {
                What = "Disk " + member + ": " + work + " " + blocks + " blocks from block " + block,
                Work = work,
                Member = member,
                Block = block,
                Blocks = blocks,
                End = (ulong)((id * 10) + 5),
                LastRecord = (id * 10) + 5,
                IsFinished = true,
                Result = "OK",
                BytesFromDevice = 512,
            };
            _source.All.Add(transfer);
            return transfer;
        }

        private void Tell(BusTransferFilter filter, string find, params BusTraceMark[] marks)
        {
            BusTransferRow.Update(_source, Clock, _rows);
            BusStoryLine.Tell("scsi", _rows, marks, filter, find, Clock, _lines);
        }

        private string[] Texts()
        {
            string[] texts = new string[_lines.Count];
            for (int i = 0; i < texts.Length; i++) texts[i] = _lines[i].Text;
            return texts;
        }

        private sealed class Source : IBusTraceSource, IBusTransferSource
        {
            public Source(string name = "scsi") => Name = name;

            public List<BusTransfer> All { get; } = new List<BusTransfer>();

            public string Name { get; }

            public bool IsTracing => true;

            public BusTraceRecorder Recorder { get; } = new BusTraceRecorder(64);

            public string FilterText => string.Empty;

            public string FilterHelp => string.Empty;

            public IReadOnlyList<BusTransfer> Transfers => All;

            public void SetTracing(bool on)
            {
            }

            public bool TrySetFilter(string? text, out string error)
            {
                error = string.Empty;
                return true;
            }

            public string DescribeRecord(in BusTraceRecord record) => string.Empty;

            public string MemberName(int member) => member < 0 ? "computer" : "disk " + member;

            public char Character(byte value) => value >= 0x20 && value < 0x7F ? (char)value : '.';
        }
    }
}
