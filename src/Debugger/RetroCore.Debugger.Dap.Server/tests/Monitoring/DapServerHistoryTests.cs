//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Server.Monitoring;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Monitoring
{
    /// <summary>The list of the last requests, answers and events.</summary>
    [TestFixture]
    public class DapServerHistoryTests
    {
        private static DapRequest Request(int seq, string command) => new DapRequest { Seq = seq, Command = command };

        private static DapResponse Answer(int requestSeq, string command, bool success, string? message = null)
            => new DapResponse { RequestSeq = requestSeq, Command = command, Success = success, Message = message };

        [Test]
        public void ARequestAndItsAnswer_AreTwoLines_OldestFirst_WithTheSameNumber()
        {
            DapServerHistory history = new DapServerHistory();

            history.AddRequest(Request(7, "threads"));
            history.AddResponse(Answer(7, "threads", success: true), durationMs: 2.5);

            DapServerHistoryEntry[] lines = history.Snapshot();
            Assert.That(lines.Length, Is.EqualTo(2));
            Assert.That(lines[0].Kind, Is.EqualTo(DapServerHistoryKind.Request));
            Assert.That(lines[0].Command, Is.EqualTo("threads"));
            Assert.That(lines[0].RequestSeq, Is.EqualTo(7));
            Assert.That(lines[0].DurationMs, Is.Null);
            Assert.That(lines[0].Success, Is.Null);
            Assert.That(lines[1].Kind, Is.EqualTo(DapServerHistoryKind.Response));
            Assert.That(lines[1].RequestSeq, Is.EqualTo(7));
            Assert.That(lines[1].Success, Is.True);
            Assert.That(lines[1].DurationMs, Is.EqualTo(2.5));
            Assert.That(lines[1].ErrorMessage, Is.Null);
        }

        [Test]
        public void AnAnswerThatDidNotGoWell_KeepsItsMessage()
        {
            DapServerHistory history = new DapServerHistory();

            history.AddResponse(Answer(1, "goto", success: false, message: "no such line"), durationMs: 1);

            DapServerHistoryEntry line = history.Snapshot()[0];
            Assert.That(line.Success, Is.False);
            Assert.That(line.ErrorMessage, Is.EqualTo("no such line"));
        }

        [Test]
        public void AnEvent_IsALineWithoutANumber()
        {
            DapServerHistory history = new DapServerHistory();
            DapEvent stopped = new DapEvent { Event = "stopped" };

            history.AddEvent(stopped);

            DapServerHistoryEntry line = history.Snapshot()[0];
            Assert.That(line.Kind, Is.EqualTo(DapServerHistoryKind.Event));
            Assert.That(line.Command, Is.EqualTo("stopped"));
            Assert.That(line.RequestSeq, Is.Null);
            Assert.That(line.Message, Is.SameAs(stopped));
        }

        [Test]
        public void ItKeeps100Lines_UnlessToldOtherwise()
        {
            Assert.That(new DapServerHistory().Capacity, Is.EqualTo(100));
        }

        [Test]
        public void WhenItIsFull_TheOldestLineGoes()
        {
            DapServerHistory history = new DapServerHistory(capacity: 3);

            for (int i = 1; i <= 5; i++) history.AddRequest(Request(i, "r" + i));

            DapServerHistoryEntry[] lines = history.Snapshot();
            Assert.That(history.Count, Is.EqualTo(3));
            Assert.That(lines[0].Command, Is.EqualTo("r3"));
            Assert.That(lines[1].Command, Is.EqualTo("r4"));
            Assert.That(lines[2].Command, Is.EqualTo("r5"));
        }

        [Test]
        public void TheSums_CountEachKind_AndTheMeanTimeOfTheAnswers()
        {
            DapServerHistory history = new DapServerHistory();
            history.AddRequest(Request(1, "a"));
            history.AddResponse(Answer(1, "a", success: true), durationMs: 10);
            history.AddRequest(Request(2, "b"));
            history.AddResponse(Answer(2, "b", success: false, message: "no"), durationMs: 30);
            history.AddEvent(new DapEvent { Event = "stopped" });

            DapServerHistoryStats stats = history.GetStats();

            Assert.That(stats.TotalEntries, Is.EqualTo(5));
            Assert.That(stats.RequestCount, Is.EqualTo(2));
            Assert.That(stats.ResponseCount, Is.EqualTo(2));
            Assert.That(stats.EventCount, Is.EqualTo(1));
            Assert.That(stats.SuccessfulResponses, Is.EqualTo(1));
            Assert.That(stats.FailedResponses, Is.EqualTo(1));
            Assert.That(stats.AverageResponseTimeMs, Is.EqualTo(20));
            Assert.That(stats.FirstEntryUtc, Is.EqualTo(history.Snapshot()[0].TimestampUtc));
            Assert.That(stats.LastEntryUtc, Is.EqualTo(history.Snapshot()[4].TimestampUtc));
        }

        [Test]
        public void TheSumsOfAnEmptyHistory_AreAllZero()
        {
            DapServerHistoryStats stats = new DapServerHistory().GetStats();

            Assert.That(stats.TotalEntries, Is.EqualTo(0));
            Assert.That(stats.AverageResponseTimeMs, Is.EqualTo(0));
            Assert.That(stats.FirstEntryUtc, Is.Null);
        }

        [Test]
        public void Clear_EmptiesIt()
        {
            DapServerHistory history = new DapServerHistory(capacity: 3);
            for (int i = 1; i <= 5; i++) history.AddRequest(Request(i, "r" + i));

            history.Clear();
            history.AddRequest(Request(9, "after"));

            Assert.That(history.Count, Is.EqualTo(1));
            Assert.That(history.Snapshot()[0].Command, Is.EqualTo("after"));
        }
    }
}
