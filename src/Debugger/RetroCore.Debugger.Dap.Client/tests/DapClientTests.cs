//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Threading;
using RetroCore.Debugger.Dap.Client.Correlation;
using RetroCore.Debugger.Dap.Client.Events;
using RetroCore.Debugger.Dap.Client.History;
using RetroCore.Debugger.Dap.Client.Tests.Fakes;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Events;
using RetroCore.Debugger.Dap.Protocol.Messages;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Client.Tests
{
    /// <summary>Core <see cref="DapClient"/> behavioural tests using a fake sink.</summary>
    [TestFixture]
    public class DapClientTests
    {
        [Test]
        public void SendRequest_DispatchesToSinkAndReturnsResponse()
        {
            FakeRequestSink sink = new FakeRequestSink();
            using InProcessTransport t = new InProcessTransport(sink);
            using DapClient c = new DapClient(t);
            t.Open();

            DapResponse r = c.SendRequest(DapCommands.Threads, new { });
            Assert.That(r.Success, Is.True);
            Assert.That(sink.Received, Has.Count.EqualTo(1));
            Assert.That(sink.Received[0].Command, Is.EqualTo(DapCommands.Threads));
        }

        [Test]
        public void SendRequest_UsesMonotonicallyIncrementingSeq()
        {
            FakeRequestSink sink = new FakeRequestSink();
            using InProcessTransport t = new InProcessTransport(sink);
            using DapClient c = new DapClient(t);
            t.Open();

            c.SendRequest(DapCommands.Threads, new { });
            c.SendRequest(DapCommands.Threads, new { });
            c.SendRequest(DapCommands.Threads, new { });
            Assert.That(sink.Received[0].Seq, Is.LessThan(sink.Received[1].Seq));
            Assert.That(sink.Received[1].Seq, Is.LessThan(sink.Received[2].Seq));
        }

        [Test]
        public void SendRequest_Timeout_Throws()
        {
            FakeRequestSink sink = new FakeRequestSink();
            // Responder that never returns the matching response — emulates a hung server.
            sink.Responder = r => new DapResponse { RequestSeq = 99999, Command = r.Command, Success = true };

            using InProcessTransport t = new InProcessTransport(sink);
            using DapClient c = new DapClient(t);
            t.Open();

            Assert.That(() => c.SendRequest(DapCommands.Threads, new { }, timeoutMs: 50),
                Throws.InstanceOf<TimeoutException>());
        }

        [Test]
        public void Events_RouteToTypedHandlers()
        {
            FakeRequestSink sink = new FakeRequestSink();
            using InProcessTransport t = new InProcessTransport(sink);
            using DapClient c = new DapClient(t);
            t.Open();

            using ManualResetEventSlim gate = new ManualResetEventSlim(false);
            StoppedEventBody? captured = null;
            c.Stopped += body => { captured = body; gate.Set(); };

            sink.RaiseEvent(new DapEvent
            {
                Event = DapEventNames.Stopped,
                Body = new StoppedEventBody { Reason = DapStopReason.Breakpoint, ThreadId = 1 }
            });

            Assert.That(gate.Wait(500), Is.True);
            Assert.That(captured, Is.Not.Null);
            Assert.That(captured!.Reason, Is.EqualTo(DapStopReason.Breakpoint));
        }

        [Test]
        public void PendingCount_ZeroAfterResponse()
        {
            FakeRequestSink sink = new FakeRequestSink();
            using InProcessTransport t = new InProcessTransport(sink);
            using DapClient c = new DapClient(t);
            t.Open();

            c.SendRequest(DapCommands.Threads, new { });
            Assert.That(c.PendingCount, Is.EqualTo(0));
        }
    }

    /// <summary><see cref="PendingRequestRegistry"/> concurrency + correctness.</summary>
    [TestFixture]
    public class PendingRequestRegistryTests
    {
        [Test]
        public void Register_Complete_UnblocksWaiter()
        {
            PendingRequestRegistry reg = new PendingRequestRegistry();
            PendingRequestSlot slot = reg.Register(42);

            DapResponse expected = new DapResponse { RequestSeq = 42, Success = true };
            // Complete from another thread.
            Thread t = new Thread(() => reg.Complete(42, expected));
            t.Start();

            Assert.That(slot.Wait(2000), Is.True);
            Assert.That(slot.Response, Is.SameAs(expected));
        }

        [Test]
        public void Wait_Timeout_ReturnsFalse()
        {
            PendingRequestRegistry reg = new PendingRequestRegistry();
            PendingRequestSlot slot = reg.Register(1);
            Assert.That(slot.Wait(50), Is.False);
        }

        [Test]
        public void FailAll_UnblocksEveryPending()
        {
            PendingRequestRegistry reg = new PendingRequestRegistry();
            PendingRequestSlot s1 = reg.Register(1);
            PendingRequestSlot s2 = reg.Register(2);
            PendingRequestSlot s3 = reg.Register(3);

            reg.FailAll(new Exception("transport closed"));

            Assert.That(s1.Wait(500), Is.True);
            Assert.That(s2.Wait(500), Is.True);
            Assert.That(s3.Wait(500), Is.True);
            Assert.That(s1.Error, Is.Not.Null);
            Assert.That(reg.Count, Is.EqualTo(0));
        }

        [Test]
        public void Register_DuplicateSeq_Throws()
        {
            PendingRequestRegistry reg = new PendingRequestRegistry();
            reg.Register(7);
            Assert.That(() => reg.Register(7), Throws.InstanceOf<InvalidOperationException>());
        }
    }

    /// <summary><see cref="DapHistoryManager"/> — ring buffer semantics.</summary>
    [TestFixture]
    public class DapHistoryManagerTests
    {
        [Test]
        public void Record_BelowCapacity_SnapshotReturnsChronological()
        {
            DapHistoryManager m = new DapHistoryManager(capacity: 10);
            m.Record(DapHistoryDirection.OutgoingRequest, new DapRequest { Seq = 1, Command = "a" });
            m.Record(DapHistoryDirection.IncomingResponse, new DapResponse { Seq = 2, RequestSeq = 1 });
            m.Record(DapHistoryDirection.IncomingEvent, new DapEvent { Seq = 3, Event = "stopped" });

            DapHistoryEntry[] snap = m.Snapshot();
            Assert.That(snap.Length, Is.EqualTo(3));
            Assert.That(snap[0].Direction, Is.EqualTo(DapHistoryDirection.OutgoingRequest));
            Assert.That(snap[2].Direction, Is.EqualTo(DapHistoryDirection.IncomingEvent));
        }

        [Test]
        public void Record_AboveCapacity_DropsOldest()
        {
            DapHistoryManager m = new DapHistoryManager(capacity: 3);
            for (int i = 0; i < 5; i++)
            {
                m.Record(DapHistoryDirection.OutgoingRequest, new DapRequest { Seq = i, Command = "cmd" + i });
            }
            Assert.That(m.Count, Is.EqualTo(3));
            DapHistoryEntry[] snap = m.Snapshot();
            Assert.That(((DapRequest)snap[0].Message).Seq, Is.EqualTo(2));
            Assert.That(((DapRequest)snap[2].Message).Seq, Is.EqualTo(4));
        }

        [Test]
        public void Clear_Empties()
        {
            DapHistoryManager m = new DapHistoryManager(capacity: 5);
            m.Record(DapHistoryDirection.OutgoingRequest, new DapRequest { Seq = 1 });
            m.Clear();
            Assert.That(m.Count, Is.EqualTo(0));
            Assert.That(m.Snapshot().Length, Is.EqualTo(0));
        }
    }
}
