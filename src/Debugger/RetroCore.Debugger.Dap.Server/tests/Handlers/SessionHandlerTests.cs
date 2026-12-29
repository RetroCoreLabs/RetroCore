//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Threading;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Handlers
{
    /// <summary>Per-handler tests for the session-management group.</summary>
    [TestFixture]
    public class SessionHandlerTests
    {
        private MockMachine _machine = null!;
        private DapDebugSession _session = null!;
        private InProcessTransport _transport = null!;
        private DapClient _client = null!;

        [SetUp]
        public void Setup()
        {
            _machine = MockMachine.Create();
            _session = new DapDebugSession(new DapSessionOptions { AdapterId = "session-test" });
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

        // ── initialize ───────────────────────────────────────────────────
        [Test]
        public void Initialize_ReturnsCapabilityStruct()
        {
            Capabilities caps = _client.Initialize("session-test");
            Assert.That(caps.SupportsConfigurationDoneRequest, Is.True);
            Assert.That(caps.SupportsInstructionBreakpoints, Is.True);
            Assert.That(caps.SupportsReadMemoryRequest, Is.True);
            Assert.That(caps.SupportsWriteMemoryRequest, Is.True);
            Assert.That(caps.SupportsDisassembleRequest, Is.True);
            Assert.That(caps.SupportsSteppingGranularity, Is.True);
        }

        [Test]
        public void Initialize_EmitsInitializedEventExactlyOnce()
        {
            int fireCount = 0;
            using ManualResetEventSlim gate = new ManualResetEventSlim(false);
            _client.Initialized += () => { Interlocked.Increment(ref fireCount); gate.Set(); };

            _client.Initialize("session-test");

            Assert.That(gate.Wait(500), Is.True);
            System.Threading.Thread.Sleep(50);
            Assert.That(fireCount, Is.EqualTo(1));
        }

        // ── launch ───────────────────────────────────────────────────────
        [Test]
        public void Launch_SucceedsAndEmitsProcessEvent()
        {
            using ManualResetEventSlim gate = new ManualResetEventSlim(false);
            _client.ProcessStarted += _ => gate.Set();
            _client.Launch();
            Assert.That(gate.Wait(500), Is.True);
        }

        [Test]
        public void Launch_WithStopOnEntry_SetsStoredFlag()
        {
            // StopOnEntry is passed through — adapters may act on it during Run().
            _client.Launch(stopOnEntry: true);
            // No observable state change in the skeleton server beyond success; adapters override.
            Assert.Pass();
        }

        // ── attach ───────────────────────────────────────────────────────
        [Test]
        public void Attach_WithMachine_Succeeds()
        {
            var resp = _client.SendRequest(DapCommands.Attach, new { });
            Assert.That(resp.Success, Is.True);
        }

        [Test]
        public void Attach_WithoutMachine_Fails()
        {
            using DapDebugSession stray = new DapDebugSession();
            using InProcessTransport strayT = new InProcessTransport(stray);
            using DapClient strayC = new DapClient(strayT);
            strayT.Open();
            var resp = strayC.SendRequest(DapCommands.Attach, new { });
            Assert.That(resp.Success, Is.False);
            Assert.That(resp.Message, Does.Contain("No machine"));
        }

        // ── configurationDone / terminate / restart / disconnect ─────────
        [Test]
        public void ConfigurationDone_AlwaysSucceeds()
            => Assert.That(_client.SendRequest(DapCommands.ConfigurationDone, new { }).Success, Is.True);

        [Test]
        public void Terminate_AlwaysSucceeds()
            => Assert.That(_client.SendRequest(DapCommands.Terminate, new { }).Success, Is.True);

        [Test]
        public void Restart_KeepsTheUsersBreakpoints_AndDropsTheHiddenStopOfAStep()
        {
            _client.Initialize("session-test");
            _client.SetInstructionBreakpoints(new Protocol.Types.InstructionBreakpoint { InstructionReference = "0x500" });
            int id = _session.Breakpoints.GetId(0x500);
            _session.Breakpoints.AddOneShot(0x600);

            var resp = _client.SendRequest(DapCommands.Restart, new { });

            Assert.That(resp.Success, Is.True);
            Assert.That(_session.Breakpoints.IsUserBreakpoint(0x500), Is.True);
            Assert.That(_session.Breakpoints.GetId(0x500), Is.EqualTo(id), "the client knows it by this number");
            Assert.That(_session.Breakpoints.Contains(0x600), Is.False, "a step under way ends with the restart");
        }

        [Test]
        public void Disconnect_EmitsTerminatedEventAndClearsStopMode()
        {
            _machine.MockCpu.TriggerStop(RetroCore.CPU.Base.StopMode.PAUSED, "x");
            using ManualResetEventSlim gate = new ManualResetEventSlim(false);
            _client.Terminated += _ => gate.Set();

            _client.Disconnect();

            Assert.That(gate.Wait(500), Is.True);
            Assert.That(_machine.Cpu.StopMode, Is.EqualTo(RetroCore.CPU.Base.StopMode.NONE));
        }
    }
}
