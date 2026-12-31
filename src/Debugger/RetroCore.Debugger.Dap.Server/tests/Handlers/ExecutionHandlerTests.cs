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
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Events;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Handlers
{
    /// <summary>Per-handler tests for execution-control commands.</summary>
    [TestFixture]
    public class ExecutionHandlerTests
    {
        private MockMachine _machine = null!;
        private DapDebugSession _session = null!;
        private InProcessTransport _transport = null!;
        private DapClient _client = null!;

        [SetUp]
        public void Setup()
        {
            _machine = MockMachine.Create();
            _session = new DapDebugSession();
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

        // ── continue ─────────────────────────────────────────────────────
        [Test]
        public void Continue_ClearsStopMode_EmitsContinuedEvent_AllThreadsContinued()
        {
            _machine.MockCpu.TriggerStop(StopMode.PAUSED, "start");
            using ManualResetEventSlim gate = new ManualResetEventSlim(false);
            ContinuedEventBody? captured = null;
            _client.Continued += body => { captured = body; gate.Set(); };

            ContinueResponseBody result = _client.Continue(threadId: 1);

            Assert.That(_machine.Cpu.StopMode, Is.EqualTo(StopMode.NONE));
            Assert.That(result.AllThreadsContinued, Is.True);
            Assert.That(gate.Wait(500), Is.True);
            Assert.That(captured!.ThreadId, Is.EqualTo(1));
        }

        [Test]
        public void Continue_WithoutMachine_Fails()
        {
            using DapDebugSession stray = new DapDebugSession();
            using InProcessTransport strayT = new InProcessTransport(stray);
            using DapClient strayC = new DapClient(strayT);
            strayT.Open();
            var resp = strayC.SendRequest(DapCommands.Continue, new { threadId = 1 });
            Assert.That(resp.Success, Is.False);
        }

        // ── pause ────────────────────────────────────────────────────────
        [Test]
        public void Pause_SetsPausedStopMode()
        {
            _client.Pause(threadId: 1);
            Assert.That(_machine.Cpu.StopMode, Is.EqualTo(StopMode.PAUSED));
        }

        [Test]
        public void Pause_TriggersStoppedEvent()
        {
            using ManualResetEventSlim gate = new ManualResetEventSlim(false);
            _client.Stopped += _ => gate.Set();
            _client.Pause(threadId: 1);
            Assert.That(gate.Wait(500), Is.True);
        }

        // ── next / stepIn / stepOut ──────────────────────────────────────
        [Test]
        public void Next_ClearsStopMode_EmitsStoppedWithReasonStep()
        {
            _machine.MockCpu.TriggerStop(StopMode.PAUSED, "init");
            using ManualResetEventSlim gate = new ManualResetEventSlim(false);
            StoppedEventBody? captured = null;
            _client.Stopped += b => { captured = b; gate.Set(); };

            _client.Next(threadId: 1, granularity: SteppingGranularity.Instruction);

            Assert.That(gate.Wait(500), Is.True);
            Assert.That(captured!.Reason, Is.EqualTo(DapStopReason.Step));
        }

        [Test]
        public void StepIn_EmitsStoppedReasonStep()
        {
            using ManualResetEventSlim gate = new ManualResetEventSlim(false);
            StoppedEventBody? captured = null;
            _client.Stopped += b => { captured = b; gate.Set(); };

            _client.StepIn(threadId: 1);

            Assert.That(gate.Wait(500), Is.True);
            Assert.That(captured!.Reason, Is.EqualTo(DapStopReason.Step));
        }

        [Test]
        public void StepOut_WithNoCallKnown_IsRefused_AndNothingIsToldAsStopped()
        {
            int stops = 0;
            _client.Stopped += _ => stops++;

            var answer = _client.SendRequest(DapCommands.StepOut, new { threadId = 1 });

            Assert.That(answer.Success, Is.False);
            Assert.That(answer.Message, Does.Contain("No call is known"));
            Assert.That(stops, Is.Zero, "nothing has moved");
        }
    }
}
