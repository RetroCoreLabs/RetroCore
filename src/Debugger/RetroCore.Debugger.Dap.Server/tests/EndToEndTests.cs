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
    /// End-to-end in-proc tests that prove the full stack: Client ↔ InProcessTransport
    /// ↔ DapDebugSession ↔ FakeMachine with FakeCpu.
    /// </summary>
    [TestFixture]
    public class EndToEndTests
    {
        private FakeBus _bus = null!;
        private FakeCpu _cpu = null!;
        private FakeMachine _machine = null!;
        private DapDebugSession _session = null!;
        private InProcessTransport _transport = null!;
        private DapClient _client = null!;

        [SetUp]
        public void Setup()
        {
            _bus = new FakeBus();
            _cpu = new FakeCpu(_bus);
            _machine = new FakeMachine(_bus, _cpu);
            _session = new DapDebugSession(new DapSessionOptions { AdapterId = "retrocore-test" });
            _session.Attach(_machine);
            _transport = new InProcessTransport(_session);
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
        public void Initialize_ReturnsCapabilities()
        {
            var resp = _client.SendRequest(DapCommands.Initialize, new InitializeRequest
            {
                AdapterId = "retrocore-test",
                ClientId = "test-harness"
            });

            Assert.That(resp.Success, Is.True);
            Capabilities caps = DapClient.DeserializeBody<Capabilities>(resp);
            Assert.That(caps.SupportsConfigurationDoneRequest, Is.True);
            Assert.That(caps.SupportsInstructionBreakpoints, Is.True);
        }

        [Test]
        public void Initialize_EmitsInitializedEvent()
        {
            using ManualResetEventSlim gate = new ManualResetEventSlim(false);
            _client.Initialized += () => gate.Set();

            _client.SendRequest(DapCommands.Initialize, new InitializeRequest { AdapterId = "retrocore-test" });

            Assert.That(gate.Wait(500), Is.True, "initialized event should have fired");
        }

        [Test]
        public void SetInstructionBreakpoints_VerifiesBreakpoint()
        {
            _client.SendRequest(DapCommands.Initialize, new InitializeRequest { AdapterId = "retrocore-test" });
            var resp = _client.SendRequest(DapCommands.SetInstructionBreakpoints, new SetInstructionBreakpointsRequest
            {
                Breakpoints = new List<InstructionBreakpoint>
                {
                    new InstructionBreakpoint { InstructionReference = "0x0100" }
                }
            });

            Assert.That(resp.Success, Is.True);
            SetBreakpointsResponseBody body = DapClient.DeserializeBody<SetBreakpointsResponseBody>(resp);
            Assert.That(body.Breakpoints, Has.Count.EqualTo(1));
            Assert.That(body.Breakpoints[0].Verified, Is.True);
            Assert.That(body.Breakpoints[0].Id, Is.Not.Null);
            Assert.That(_session.Breakpoints.Contains(0x0100), Is.True);
        }

        [Test]
        public void ShouldBreak_ReturnsTrueAtBreakpoint_FalseElsewhere()
        {
            _client.SendRequest(DapCommands.SetInstructionBreakpoints, new SetInstructionBreakpointsRequest
            {
                Breakpoints = new List<InstructionBreakpoint>
                {
                    new InstructionBreakpoint { InstructionReference = "0x0200" }
                }
            });
            Assert.That(_session.ShouldBreak(0x0200), Is.True);
            Assert.That(_session.ShouldBreak(0x0201), Is.False);
        }

        [Test]
        public void CpuStopModeChange_FiresStoppedEventOnClient()
        {
            using ManualResetEventSlim gate = new ManualResetEventSlim(false);
            StoppedEventBody? captured = null;
            _client.Stopped += body =>
            {
                captured = body;
                gate.Set();
            };

            _cpu.TriggerStopMode(StopMode.PAUSED, "user pause");

            Assert.That(gate.Wait(500), Is.True, "stopped event should have fired");
            Assert.That(captured, Is.Not.Null);
            Assert.That(captured!.Reason, Is.EqualTo(DapStopReason.Pause));
            Assert.That(captured.ThreadId, Is.EqualTo(1));
        }

        [Test]
        public void Continue_ClearsCpuStopMode()
        {
            _cpu.TriggerStopMode(StopMode.PAUSED, "ready to continue");
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.PAUSED));

            var resp = _client.SendRequest(DapCommands.Continue, new ContinueRequest { ThreadId = 1 });

            Assert.That(resp.Success, Is.True);
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.NONE));
        }

        [Test]
        public void Threads_ReturnsOneThread()
        {
            var resp = _client.SendRequest(DapCommands.Threads, new ThreadsRequest());
            Assert.That(resp.Success, Is.True);
            ThreadsResponseBody body = DapClient.DeserializeBody<ThreadsResponseBody>(resp);
            Assert.That(body.Threads, Has.Count.EqualTo(1));
            Assert.That(body.Threads[0].Id, Is.EqualTo(1));
        }

        [Test]
        public void Detach_RemovesCpuAndBusSubscriptions()
        {
            Assert.That(_machine.Debugger, Is.Not.Null);
            _session.Detach();
            Assert.That(_machine.Debugger, Is.Null);
            Assert.That(_session.IsAttached, Is.False);
        }

        [Test]
        public void UnknownCommand_ReturnsNotSupported()
        {
            var resp = _client.SendRequest("unknown-command", new { });
            Assert.That(resp.Success, Is.False);
            Assert.That(resp.Message, Does.Contain("not supported"));
        }
    }
}
