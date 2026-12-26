//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Threading;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Transport
{
    /// <summary>
    /// Verifies <see cref="RetroCore.Debugger.Dap.Server.Transport.TcpServerTransport.Broadcast"/>
    /// actually reaches every connected client. Catches regressions where a
    /// new connection management tweak would drop the broadcast for a subset.
    /// </summary>
    [TestFixture]
    public class MultiClientBroadcastTests
    {
        [Test]
        public void StoppedEvent_BroadcastsToAllConnectedTcpClients()
        {
            MockMachine machine = MockMachine.Create();
            using DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            session.StartTcp(port: 0);
            int port = session.TcpPort;

            using TcpTransport t1 = new TcpTransport("127.0.0.1", port);
            using TcpTransport t2 = new TcpTransport("127.0.0.1", port);
            using TcpTransport t3 = new TcpTransport("127.0.0.1", port);
            using DapClient c1 = new DapClient(t1);
            using DapClient c2 = new DapClient(t2);
            using DapClient c3 = new DapClient(t3);
            t1.Open(); t2.Open(); t3.Open();

            // Ensure all three are registered by doing one request each.
            c1.Initialize("b-test");
            c2.Initialize("b-test");
            c3.Initialize("b-test");
            System.Threading.Thread.Sleep(100);

            using CountdownEvent all = new CountdownEvent(3);
            c1.Stopped += _ => all.Signal();
            c2.Stopped += _ => all.Signal();
            c3.Stopped += _ => all.Signal();

            machine.MockCpu.TriggerStop(StopMode.PAUSED, "broadcast");

            Assert.That(all.Wait(3000), Is.True,
                "Not all three clients received the broadcast. Remaining: " + all.CurrentCount);
        }

    }
}
