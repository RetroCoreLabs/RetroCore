//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Server.Monitoring;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Monitoring
{
    /// <summary>
    /// A debugger session notes every request, answer and event in its history and its
    /// activity log.
    /// </summary>
    [TestFixture]
    public class SessionMonitoringTests
    {
        private MockProgramMachine _machine = null!;
        private DapDebugSession _session = null!;
        private InProcessTransport _transport = null!;
        private DapClient _client = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = MockProgramMachine.Create();
            _session = new DapDebugSession();
            _session.Attach(_machine);
            _transport = new InProcessTransport(_session);
            _client = new DapClient(_transport);
            _transport.Open();
            // Attaching and opening may have sent events; the tests start from empty lists.
            _session.History.Clear();
            _session.ActivityLog.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            _client.Dispose();
            _transport.Dispose();
            _session.Dispose();
        }

        [Test]
        public void ARequest_LeavesTheRequestAndItsAnswerInTheHistory()
        {
            DapResponse answer = _client.SendRequest(DapCommands.Threads, new { });

            DapServerHistoryEntry[] lines = _session.History.Snapshot();
            Assert.That(lines.Length, Is.EqualTo(2));
            Assert.That(lines[0].Kind, Is.EqualTo(DapServerHistoryKind.Request));
            Assert.That(lines[0].Command, Is.EqualTo("threads"));
            Assert.That(lines[1].Kind, Is.EqualTo(DapServerHistoryKind.Response));
            Assert.That(lines[1].Command, Is.EqualTo("threads"));
            Assert.That(lines[1].Success, Is.True);
            Assert.That(lines[1].RequestSeq, Is.EqualTo(lines[0].RequestSeq));
            Assert.That(lines[1].RequestSeq, Is.EqualTo(answer.RequestSeq));
        }

        [Test]
        public void TheAnswer_CarriesTheTimeTheRequestTook()
        {
            // Loading the program keeps the processor busy for at least 30 ms.
            _machine.HoldMilliseconds = 30;
            Stopwatch outer = Stopwatch.StartNew();

            _client.SendRequest(DapCommands.Launch, new LaunchRequest { Program = "prog.bin" });

            outer.Stop();
            DapServerHistoryEntry[] lines = _session.History.Snapshot();
            DapServerHistoryEntry? answer = null;
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Kind == DapServerHistoryKind.Response && lines[i].Command == "launch") answer = lines[i];
            }
            Assert.That(answer, Is.Not.Null);
            Assert.That(answer!.DurationMs, Is.GreaterThanOrEqualTo(30.0));
            Assert.That(answer.DurationMs, Is.LessThanOrEqualTo(outer.Elapsed.TotalMilliseconds));
        }

        [Test]
        public void ARequestThatIsRefused_IsNotedWithItsMessage_InBothLists()
        {
            _client.SendRequest("noSuchRequest", new { });

            DapServerHistoryEntry answer = _session.History.Snapshot()[1];
            Assert.That(answer.Success, Is.False);
            Assert.That(answer.ErrorMessage, Is.EqualTo("Command not supported: noSuchRequest"));
            DapActivityEntry[] log = _session.ActivityLog.GetSnapshot();
            Assert.That(log.Length, Is.EqualTo(2));
            Assert.That(log[0].Direction, Is.EqualTo(DapActivityDirection.Request));
            Assert.That(log[0].Command, Is.EqualTo("noSuchRequest"));
            Assert.That(log[1].Direction, Is.EqualTo(DapActivityDirection.Response));
            Assert.That(log[1].Success, Is.False);
            Assert.That(log[1].Detail, Is.EqualTo("Command not supported: noSuchRequest"));
        }

        [Test]
        public void AnEvent_IsNotedInBothLists()
        {
            _session.EmitEvent(new DapEvent { Event = "stopped" });

            DapServerHistoryEntry[] lines = _session.History.Snapshot();
            Assert.That(lines.Length, Is.EqualTo(1));
            Assert.That(lines[0].Kind, Is.EqualTo(DapServerHistoryKind.Event));
            Assert.That(lines[0].Command, Is.EqualTo("stopped"));
            DapActivityEntry[] log = _session.ActivityLog.GetSnapshot();
            Assert.That(log.Length, Is.EqualTo(1));
            Assert.That(log[0].Direction, Is.EqualTo(DapActivityDirection.Event));
            Assert.That(log[0].Command, Is.EqualTo("stopped"));
        }

        // ── the request that reads the history ──────────────────────────────

        private GetServerHistoryResponseBody AskForHistory(int? maxEntries = null, string? filter = null)
        {
            DapResponse answer = _client.SendRequest(DapCommands.GetServerHistory, new GetServerHistoryRequest { MaxEntries = maxEntries, Filter = filter });
            Assert.That(answer.Success, Is.True, answer.Message);
            return DapClient.DeserializeBody<GetServerHistoryResponseBody>(answer);
        }

        [Test]
        public void AskingForTheHistory_GivesTheLinesAndTheSums_AndIsNotNotedItself()
        {
            _client.SendRequest(DapCommands.Threads, new { });
            _client.SendRequest("noSuchRequest", new { });

            GetServerHistoryResponseBody body = AskForHistory();
            GetServerHistoryResponseBody again = AskForHistory();

            Assert.That(body.Entries.Count, Is.EqualTo(4));
            Assert.That(body.Entries[0].Kind, Is.EqualTo("request"));
            Assert.That(body.Entries[0].Command, Is.EqualTo("threads"));
            Assert.That(body.Entries[1].Kind, Is.EqualTo("response"));
            Assert.That(body.Entries[1].Success, Is.True);
            Assert.That(body.Entries[1].DurationMs, Is.Not.Null);
            Assert.That(body.Entries[1].RequestSeq, Is.EqualTo(body.Entries[0].RequestSeq));
            Assert.That(body.Entries[3].Success, Is.False);
            Assert.That(body.Entries[3].Message, Is.EqualTo("Command not supported: noSuchRequest"));
            Assert.That(System.DateTime.Parse(body.Entries[0].Timestamp, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.RoundtripKind).Kind, Is.EqualTo(System.DateTimeKind.Utc));
            Assert.That(body.TotalEntries, Is.EqualTo(4));
            Assert.That(body.MatchingEntries, Is.EqualTo(4));
            Assert.That(body.RequestCount, Is.EqualTo(2));
            Assert.That(body.ResponseCount, Is.EqualTo(2));
            Assert.That(body.SuccessfulResponses, Is.EqualTo(1));
            Assert.That(body.FailedResponses, Is.EqualTo(1));
            Assert.That(again.TotalEntries, Is.EqualTo(4), "asking is not noted in the history");
            Assert.That(_session.ActivityLog.Count, Is.EqualTo(4), "nor in the activity log");
        }

        /// <summary>A window of the same program that looks all the time gets the same answers and leaves no lines.</summary>
        [Test]
        public void Looking_GivesTheAnswer_AndIsNotNoted()
        {
            DapResponse asked = _client.SendRequest(DapCommands.Threads, new { });
            DapResponse looked = _session.Look(DapCommands.Threads);

            Assert.That(looked.Success, Is.EqualTo(asked.Success));
            Assert.That(looked.Body, Is.TypeOf(asked.Body!.GetType()));
            Assert.That(AskForHistory().TotalEntries, Is.EqualTo(2), "only what was asked");
            Assert.That(_session.ActivityLog.Count, Is.EqualTo(2));
        }

        [Test]
        public void TheFilter_LooksAtTheNameAndTheErrorMessage_WhateverTheCase()
        {
            _client.SendRequest(DapCommands.Threads, new { });
            _client.SendRequest("noSuchRequest", new { });
            _session.EmitEvent(new DapEvent { Event = "stopped" });

            Assert.That(AskForHistory(filter: "THREAD").Entries.Count, Is.EqualTo(2), "by name");
            Assert.That(AskForHistory(filter: "not supported").Entries.Count, Is.EqualTo(1), "by error message");
            Assert.That(AskForHistory(filter: "stopped").Entries[0].Kind, Is.EqualTo("event"));
            GetServerHistoryResponseBody none = AskForHistory(filter: "zebra");
            Assert.That(none.Entries.Count, Is.EqualTo(0));
            Assert.That(none.TotalEntries, Is.EqualTo(5));
        }

        [Test]
        public void TheCount_GivesTheNewestLines_AndSaysHowManyThereWere()
        {
            _client.SendRequest(DapCommands.Threads, new { });
            _client.SendRequest("noSuchRequest", new { });

            GetServerHistoryResponseBody body = AskForHistory(maxEntries: 1);

            Assert.That(body.Entries.Count, Is.EqualTo(1));
            Assert.That(body.Entries[0].Kind, Is.EqualTo("response"));
            Assert.That(body.Entries[0].Command, Is.EqualTo("noSuchRequest"));
            Assert.That(body.MatchingEntries, Is.EqualTo(4));
        }

        [Test]
        public void TheHistoryKeepsTheLast100Lines_AndTheLogTheLast500()
        {
            // 300 requests are 600 lines in each list.
            for (int i = 0; i < 300; i++) _client.SendRequest(DapCommands.Threads, new { });

            Assert.That(_session.History.Count, Is.EqualTo(100));
            Assert.That(_session.ActivityLog.Count, Is.EqualTo(500));
            DapServerHistoryEntry[] lines = _session.History.Snapshot();
            Assert.That(lines[99].Kind, Is.EqualTo(DapServerHistoryKind.Response), "the newest line is the last answer");
            Assert.That(lines[0].Kind, Is.EqualTo(DapServerHistoryKind.Request));
        }
    }
}
