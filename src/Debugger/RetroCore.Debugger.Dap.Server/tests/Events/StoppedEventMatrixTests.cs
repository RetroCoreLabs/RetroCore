//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Threading;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Events;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Events
{
    /// <summary>
    /// Matrix of CPU <see cref="StopMode"/> → DAP <see cref="DapStopReason"/>
    /// mappings, verifying the full chain from CpuBase event through
    /// DapDebugSession emission to the client's typed event.
    /// </summary>
    [TestFixture]
    public class StoppedEventMatrixTests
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

        [TestCase(StopMode.PAUSED, DapStopReason.Pause)]
        [TestCase(StopMode.CRASHED, DapStopReason.Exception)]
        [TestCase(StopMode.HALT, DapStopReason.Exception)]
        [TestCase(StopMode.STOP, DapStopReason.Breakpoint)]
        [TestCase(StopMode.WAIT, DapStopReason.Pause)]
        public void StopMode_MapsToExpectedStopReason(StopMode mode, DapStopReason expected)
        {
            using ManualResetEventSlim gate = new ManualResetEventSlim(false);
            StoppedEventBody? captured = null;
            _client.Stopped += body => { captured = body; gate.Set(); };

            _machine.MockCpu.TriggerStop(mode, "test");

            Assert.That(gate.Wait(500), Is.True);
            Assert.That(captured!.Reason, Is.EqualTo(expected));
            Assert.That(captured.ThreadId, Is.EqualTo(1));
            Assert.That(captured.AllThreadsStopped, Is.True);
        }

        [Test]
        public void StopModeNONE_DoesNotFireStoppedEvent()
        {
            int fireCount = 0;
            _client.Stopped += _ => Interlocked.Increment(ref fireCount);

            // Transition to PAUSED first so the next transition to NONE is a real transition.
            _machine.MockCpu.TriggerStop(StopMode.PAUSED, "init");
            System.Threading.Thread.Sleep(50);
            int before = fireCount;

            // Now transition out — ClearStopMode fires StopModeChanged with NONE, which the
            // session's handler must NOT convert to a DAP stopped event.
            _machine.MockCpu.TriggerResume();
            System.Threading.Thread.Sleep(50);

            Assert.That(fireCount, Is.EqualTo(before),
                "Transitioning OUT of stop mode must not fire a stopped event.");
        }

        [Test]
        public void StoppedEvent_IncludesDescriptionFromReason()
        {
            using ManualResetEventSlim gate = new ManualResetEventSlim(false);
            StoppedEventBody? captured = null;
            _client.Stopped += body => { captured = body; gate.Set(); };

            _machine.MockCpu.TriggerStop(StopMode.CRASHED, "illegal opcode at 0xDEAD");

            Assert.That(gate.Wait(500), Is.True);
            Assert.That(captured!.Description, Is.EqualTo("illegal opcode at 0xDEAD"));
        }

        [Test]
        public void StoppedEvent_AtBreakpointAddress_IncludesHitBreakpointId()
        {
            // Register a breakpoint and stop at its address.
            int bpId = _session.Breakpoints.Add(0x1234, null, null);

            using ManualResetEventSlim gate = new ManualResetEventSlim(false);
            StoppedEventBody? captured = null;
            _client.Stopped += body => { captured = body; gate.Set(); };

            _machine.MockCpu.TriggerStop(StopMode.STOP, "bp hit", faultingPc: 0x1234);

            Assert.That(gate.Wait(500), Is.True);
            Assert.That(captured!.Reason, Is.EqualTo(DapStopReason.Breakpoint));
            Assert.That(captured.HitBreakpointIds, Is.Not.Null);
            Assert.That(captured.HitBreakpointIds, Contains.Item(bpId));
        }
    }
}
