//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Threading;
using System.Threading.Tasks;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Concurrency
{
    /// <summary>
    /// Multi-threaded invariants — proves the session tolerates concurrent
    /// requests, concurrent events, and race conditions around pause/continue
    /// without deadlocking or losing messages.
    /// </summary>
    [TestFixture]
    public class ConcurrencyTests
    {
        [Test]
        public void SendRequest_1000xFromEightThreads_NoDeadlockOrLoss()
        {
            MockMachine m = MockMachine.Create();
            using DapDebugSession s = new DapDebugSession();
            s.Attach(m);
            using InProcessTransport t = new InProcessTransport(s);
            using DapClient client = new DapClient(t);
            t.Open();

            int completed = 0;
            Task[] tasks = new Task[8];
            for (int i = 0; i < tasks.Length; i++)
            {
                tasks[i] = Task.Run(() =>
                {
                    for (int j = 0; j < 125; j++)
                    {
                        client.Threads();
                        Interlocked.Increment(ref completed);
                    }
                });
            }
            bool ok = Task.WaitAll(tasks, 15_000);
            Assert.That(ok, Is.True, "Tasks did not finish within 15s — possible deadlock.");
            Assert.That(completed, Is.EqualTo(1000));
        }

        [Test]
        public void PauseContinue_AlternatingConcurrent_NoTearing()
        {
            MockMachine m = MockMachine.Create();
            using DapDebugSession s = new DapDebugSession();
            s.Attach(m);
            using InProcessTransport t = new InProcessTransport(s);
            using DapClient client = new DapClient(t);
            t.Open();

            int pauses = 0, continues = 0;
            Task[] tasks = new Task[4];
            for (int i = 0; i < 2; i++)
            {
                tasks[i] = Task.Run(() =>
                {
                    for (int j = 0; j < 100; j++) { client.Pause(threadId: 1); Interlocked.Increment(ref pauses); }
                });
            }
            for (int i = 2; i < 4; i++)
            {
                tasks[i] = Task.Run(() =>
                {
                    for (int j = 0; j < 100; j++) { client.Continue(); Interlocked.Increment(ref continues); }
                });
            }
            bool ok = Task.WaitAll(tasks, 15_000);
            Assert.That(ok, Is.True);
            Assert.That(pauses, Is.EqualTo(200));
            Assert.That(continues, Is.EqualTo(200));
        }

        [Test]
        public void SeqNumbersUnique_UnderConcurrentLoad()
        {
            MockMachine m = MockMachine.Create();
            using DapDebugSession s = new DapDebugSession();
            s.Attach(m);
            using InProcessTransport t = new InProcessTransport(s);
            using DapClient client = new DapClient(t);
            t.Open();

            System.Collections.Concurrent.ConcurrentBag<int> seenSeqs =
                new System.Collections.Concurrent.ConcurrentBag<int>();

            Task[] tasks = new Task[4];
            for (int i = 0; i < tasks.Length; i++)
            {
                tasks[i] = Task.Run(() =>
                {
                    for (int j = 0; j < 50; j++)
                    {
                        var resp = client.SendRequest(Protocol.Constants.DapCommands.Threads, new { });
                        seenSeqs.Add(resp.RequestSeq);
                    }
                });
            }
            bool ok = Task.WaitAll(tasks, 15_000);
            Assert.That(ok, Is.True);

            // Every request seq must be unique.
            System.Collections.Generic.HashSet<int> unique = new System.Collections.Generic.HashSet<int>();
            foreach (int seq in seenSeqs) unique.Add(seq);
            Assert.That(unique.Count, Is.EqualTo(200));
        }
    }
}
