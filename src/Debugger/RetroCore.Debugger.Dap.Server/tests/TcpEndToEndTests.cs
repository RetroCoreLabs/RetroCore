//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Threading;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Events;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests
{
    /// <summary>
    /// End-to-end tests over the TCP transport. Proves that the same protocol
    /// exchange works identically over the loopback socket as over
    /// InProcessTransport — byte-level Content-Length framing, JSON
    /// round-trip, event broadcast, and seq correlation all live.
    /// </summary>
    [TestFixture]
    public class TcpEndToEndTests
    {
        private FakeBus _bus = null!;
        private FakeCpu _cpu = null!;
        private FakeMachine _machine = null!;
        private DapDebugSession _session = null!;
        private TcpTransport _transport = null!;
        private DapClient _client = null!;

        [SetUp]
        public void Setup()
        {
            _bus = new FakeBus();
            _cpu = new FakeCpu(_bus);
            _machine = new FakeMachine(_bus, _cpu);
            _session = new DapDebugSession(new DapSessionOptions { AdapterId = "retrocore-tcp-test" });
            _session.Attach(_machine);
            _session.StartTcp(port: 0);   // 0 = OS assigns free port
            int port = _session.TcpPort;
            _transport = new TcpTransport("127.0.0.1", port);
            _client = new DapClient(_transport);
            _transport.Open();
        }

        [TearDown]
        public void Teardown()
        {
            _client.Dispose();
            _transport.Dispose();
            _session.Dispose();
        }

        [Test]
        public void Initialize_OverTcp_ReturnsCapabilities()
        {
            var resp = _client.SendRequest(DapCommands.Initialize, new InitializeRequest
            {
                AdapterId = "retrocore-tcp-test"
            });

            Assert.That(resp.Success, Is.True);
            Capabilities caps = DapClient.DeserializeBody<Capabilities>(resp);
            Assert.That(caps.SupportsConfigurationDoneRequest, Is.True);
        }

        [Test]
        public void StoppedEvent_BroadcastsOverTcp()
        {
            // Send a synchronous request first — forces the server's Accept loop to
            // register the client connection in its connection list before the event
            // broadcast fires (eliminates the race where the event would broadcast
            // to an empty connection snapshot).
            _client.SendRequest(Protocol.Constants.DapCommands.Initialize,
                new Protocol.Requests.InitializeRequest { AdapterId = "tcp-test" });

            using ManualResetEventSlim gate = new ManualResetEventSlim(false);
            StoppedEventBody? captured = null;
            _client.Stopped += body =>
            {
                captured = body;
                gate.Set();
            };

            // Trigger CPU stop — the event must travel all the way through:
            // CpuBase.StopModeChanged → session → TcpServerTransport.Broadcast →
            // socket → client TcpTransport read pump → DapEventDispatcher.
            _cpu.TriggerStopMode(StopMode.PAUSED, "from test");

            Assert.That(gate.Wait(2000), Is.True, "stopped event should have arrived via TCP");
            Assert.That(captured, Is.Not.Null);
            Assert.That(captured!.Reason, Is.EqualTo(DapStopReason.Pause));
        }

        [Test]
        public void SetInstructionBreakpoints_OverTcp_VerifiedAndHonouredByShouldBreak()
        {
            var resp = _client.SendRequest(DapCommands.SetInstructionBreakpoints, new SetInstructionBreakpointsRequest
            {
                Breakpoints = new List<InstructionBreakpoint>
                {
                    new InstructionBreakpoint { InstructionReference = "0x4000" }
                }
            });
            Assert.That(resp.Success, Is.True);
            SetBreakpointsResponseBody body = DapClient.DeserializeBody<SetBreakpointsResponseBody>(resp);
            Assert.That(body.Breakpoints, Has.Count.EqualTo(1));
            Assert.That(body.Breakpoints[0].Verified, Is.True);

            // ShouldBreak is called from the CPU hot path in real usage — here we poke directly.
            Assert.That(_session.ShouldBreak(0x4000), Is.True);
            Assert.That(_session.ShouldBreak(0x4001), Is.False);
        }

        [Test]
        public void TcpPort_ResolvesToRealPort()
        {
            Assert.That(_session.TcpPort, Is.GreaterThan(0));
        }
    }
}
