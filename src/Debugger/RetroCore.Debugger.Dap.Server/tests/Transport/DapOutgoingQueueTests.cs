//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Threading;
using NUnit.Framework;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Events;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Server.Transport;

namespace RetroCore.Debugger.Dap.Server.Tests.Transport
{
    /// <summary>
    /// The messages waiting for one client: in order, and a client that does not read holds nobody up.
    /// </summary>
    [TestFixture]
    public class DapOutgoingQueueTests
    {
        private const int TimeoutMs = 20_000;

        private readonly List<DapMessage> _sent = new List<DapMessage>();
        private ManualResetEventSlim _clientReads = null!;
        private ManualResetEventSlim _lastSent = null!;
        private DapOutgoingQueue _queue = null!;

        [SetUp]
        public void SetUp()
        {
            _sent.Clear();
            _clientReads = new ManualResetEventSlim(true);
            _lastSent = new ManualResetEventSlim(false);
            _queue = new DapOutgoingQueue(Send, "test.Writer");
        }

        [TearDown]
        public void TearDown()
        {
            _clientReads.Set();
            _queue.Close();
            _clientReads.Dispose();
            _lastSent.Dispose();
        }

        private void Send(DapMessage message)
        {
            _clientReads.Wait();
            lock (_sent) _sent.Add(message);
            if (message is DapResponse { Command: "last" }) _lastSent.Set();
        }

        private void WaitForTheLast()
        {
            _queue.Add(new DapResponse { Command = "last" });
            Assert.That(_lastSent.Wait(TimeoutMs), Is.True);
        }

        private static DapEvent Line(int number) => new DapEvent
        {
            Seq = number,
            Event = DapEventNames.Output,
            Body = new OutputEventBody { Category = DapOutputCategory.Console, Output = number + "\n" },
        };

        [Test]
        public void MessagesGoOutInOrder_AndAClientThatReadsGetsEveryLine()
        {
            const int Lines = 5 * DapOutgoingQueue.MaxWaiting;
            for (int i = 0; i < Lines; i++) _queue.Add(Line(i));
            WaitForTheLast();

            Assert.That(_sent, Has.Count.EqualTo(Lines + 1));
            for (int i = 0; i < Lines; i++) Assert.That(_sent[i].Seq, Is.EqualTo(i));
        }

        [Test]
        public void AClientThatDoesNotRead_LosesLines_ButNoAnswerAndNoStop()
        {
            const int TooMany = 50;
            _clientReads.Reset();
            // One more than the queue holds: the writer has taken the first one, perhaps.
            for (int i = 0; i < DapOutgoingQueue.MaxWaiting + 1 + TooMany; i++) _queue.Add(Line(i));
            _queue.Add(new DapEvent { Event = DapEventNames.Stopped });
            _queue.Add(new DapResponse { Command = "threads" });

            _clientReads.Set();
            WaitForTheLast();

            int lines = 0;
            int stops = 0;
            int answers = 0;
            string note = string.Empty;
            for (int i = 0; i < _sent.Count; i++)
            {
                if (_sent[i] is DapResponse) answers++;
                else if (((DapEvent)_sent[i]).Event == DapEventNames.Stopped) stops++;
                else
                {
                    string text = ((OutputEventBody)((DapEvent)_sent[i]).Body!).Output;
                    if (text.StartsWith('(')) note = text;
                    else lines++;
                }
            }
            Assert.That(stops, Is.EqualTo(1));
            Assert.That(answers, Is.EqualTo(2));
            Assert.That(lines, Is.InRange(DapOutgoingQueue.MaxWaiting, DapOutgoingQueue.MaxWaiting + 1));
            Assert.That(note, Is.EqualTo("(" + (DapOutgoingQueue.MaxWaiting + 1 + TooMany - lines) + " lines left out: they were not read in time)\n"));
        }

        [Test]
        public void AClientThatIsGone_HoldsNobodyUp()
        {
            DapOutgoingQueue gone = new DapOutgoingQueue(_ => throw new System.IO.IOException(), "test.Gone");
            for (int i = 0; i < 3 * DapOutgoingQueue.MaxWaiting; i++) gone.Add(Line(i));
            gone.Close();
        }
    }
}
