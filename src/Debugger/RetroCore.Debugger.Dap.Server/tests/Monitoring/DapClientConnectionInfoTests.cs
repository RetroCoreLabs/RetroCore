//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Debugger.Dap.Server.Monitoring;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Monitoring
{
    /// <summary>The record the server keeps for one client connection.</summary>
    [TestFixture]
    public class DapClientConnectionInfoTests
    {
        [Test]
        public void OnlyTheFirstNoteThatTheClientWent_Counts()
        {
            // A client that leaves at the moment the server stops is noted by two threads.
            DapClientConnectionInfo info = new DapClientConnectionInfo("127.0.0.1", 5000);

            bool first = info.NoteDisconnected();
            DateTime? when = info.DisconnectedAtUtc;
            bool second = info.NoteDisconnected();

            Assert.That(first, Is.True);
            Assert.That(second, Is.False);
            Assert.That(info.DisconnectedAtUtc, Is.EqualTo(when));
            Assert.That(info.IsConnected, Is.False);
        }

        [Test]
        public void EachKindOfMessage_IsCountedInItsOwnPlace()
        {
            DapClientConnectionInfo info = new DapClientConnectionInfo("10.0.0.7", 4712);

            info.NoteReceived(10, isRequest: true);
            info.NoteReceived(5, isRequest: false);
            info.NoteResponseSent(20);
            info.NoteEventSent(30);
            info.NoteOtherSent(40);

            Assert.That(info.ClientAddress, Is.EqualTo("10.0.0.7"));
            Assert.That(info.ClientPort, Is.EqualTo(4712));
            Assert.That(info.BytesReceived, Is.EqualTo(15));
            Assert.That(info.RequestsReceived, Is.EqualTo(1));
            Assert.That(info.BytesSent, Is.EqualTo(90));
            Assert.That(info.ResponsesSent, Is.EqualTo(1));
            Assert.That(info.EventsSent, Is.EqualTo(1));
        }

        [Test]
        public void TheServerKeepsTheLast20Messages_OldestFirst()
        {
            DapServerStatistics statistics = new DapServerStatistics();

            for (int i = 1; i <= 23; i++)
            {
                statistics.RecordMessage(new DapCommunicationEvent(DapMessageDirection.Received, DapServerHistoryKind.Request, "r" + i, i, true));
            }

            DapCommunicationEvent[] recent = statistics.GetRecentMessages();
            Assert.That(recent.Length, Is.EqualTo(20));
            Assert.That(recent[0].Command, Is.EqualTo("r4"));
            Assert.That(recent[0].Bytes, Is.EqualTo(4));
            Assert.That(recent[19].Command, Is.EqualTo("r23"));
        }

        [Test]
        public void TheTimeItWasThere_StopsWhenItWent()
        {
            DapClientConnectionInfo info = new DapClientConnectionInfo("127.0.0.1", 5000);

            info.NoteDisconnected();

            Assert.That(info.GetConnectionDuration(), Is.EqualTo(info.DisconnectedAtUtc!.Value - info.ConnectedAtUtc));
        }
    }
}
