//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Handlers
{
    /// <summary>
    /// The 8 DAP spec commands that used to fall through a generic
    /// <c>HandleUnsupportedStub</c> now each have a dedicated handler with
    /// explicit intent. This fixture pins the contract per command:
    /// implemented (returns success=true with an empty body), or honestly
    /// rejected with a specific reason. The old generic-stub behaviour is
    /// gone — these tests are the documentation of what an IDE can expect.
    /// </summary>
    [TestFixture]
    public class SpecStubHandlerTests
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

        // ── Implemented as no-op success (empty body) ───────────────────
        // These commands are part of the DAP spec but their semantics map
        // to a "no choices / no data" answer in an emulator adapter — the
        // DAP-canonical way to say that is success=true with an empty
        // response body. The IDE sees the command as "supported, just
        // nothing to show" and gracefully greys out the affordance.

        [TestCase(DapCommands.StepInTargets)]
        [TestCase(DapCommands.GotoTargets)]
        [TestCase(DapCommands.Completions)]
        [TestCase(DapCommands.BreakpointLocations)]
        public void EmptySuccess_Commands_ReturnSuccessTrueWithBody(string command)
        {
            var resp = _client.SendRequest(command, new { });
            Assert.That(resp.Success, Is.True,
                command + " should respond success=true with an empty body, not fail.");
            Assert.That(resp.Command, Is.EqualTo(command));
            Assert.That(resp.Body, Is.Not.Null, command + " must return a body, not omit it.");
        }

        // ── Implemented as real action ──────────────────────────────────

        [Test]
        public void Goto_SetsPcToTargetId()
        {
            // The Goto extension treats targetId as a raw PC value — see
            // DapDebugSession.HandleGoto.
            var resp = _client.SendRequest(DapCommands.Goto,
                new { threadId = 1, targetId = 0x1234 });
            Assert.That(resp.Success, Is.True, "goto must succeed with a valid target");
            Assert.That(_machine.Cpu.CpuRegisters!.PC, Is.EqualTo((uint)0x1234));
        }

        [Test]
        public void TerminateThreads_ReturnsSuccess()
        {
            var resp = _client.SendRequest(DapCommands.TerminateThreads, new { threadIds = new[] { 1 } });
            Assert.That(resp.Success, Is.True,
                "terminateThreads maps to terminate in our single-thread model.");
        }

        // ── Honestly rejected with command-specific reason ─────────────
        // These commands don't make sense for an emulator adapter and we
        // tell the IDE exactly why so it can guide the user to the right
        // command instead.

        [Test]
        public void RestartFrame_FailsWith_FrameRewindReason()
        {
            var resp = _client.SendRequest(DapCommands.RestartFrame, new { frameId = 0 });
            Assert.That(resp.Success, Is.False);
            Assert.That(resp.Message, Does.Contain("rewind"),
                "restartFrame must explain that emulator adapters can't rewind.");
            Assert.That(resp.Message, Does.Contain("restart"),
                "and must point users at the full 'restart' command.");
        }

        [Test]
        public void SetExpression_FailsWith_SetVariableHint()
        {
            var resp = _client.SendRequest(DapCommands.SetExpression,
                new { expression = "A", value = "$42" });
            Assert.That(resp.Success, Is.False);
            Assert.That(resp.Message, Does.Contain("setVariable").Or.Contain("writeMemory"),
                "setExpression must hint at the canonical alternative commands.");
        }

        // ── Unknown commands still hit the generic fallback ─────────────

        [Test]
        public void UnknownCommand_DispatchesToGenericNotSupported()
        {
            var resp = _client.SendRequest("pure-garbage-command", new { });
            Assert.That(resp.Success, Is.False);
            Assert.That(resp.Message, Does.Contain("Command not supported"));
            Assert.That(resp.Message, Does.Not.Contain("not implemented by this adapter"));
        }

        // ── Reverse stepping — explicitly unsupported per capabilities ─

        [Test]
        public void StepBack_ReturnsFailure_BecauseReverseSteppingIsUnsupported()
        {
            // Server capabilities advertise supportsStepBack=false. Per DAP
            // spec these requests must return success:false with a clear
            // message — silently succeeding misleads the IDE.
            var resp = _client.SendRequest(DapCommands.StepBack, new { threadId = 1 });
            Assert.That(resp.Success, Is.False);
            Assert.That(resp.Message, Does.Contain("Reverse").IgnoreCase);
        }

        [Test]
        public void ReverseContinue_ReturnsFailure_BecauseReverseSteppingIsUnsupported()
        {
            var resp = _client.SendRequest(DapCommands.ReverseContinue, new { threadId = 1 });
            Assert.That(resp.Success, Is.False);
            Assert.That(resp.Message, Does.Contain("Reverse").IgnoreCase);
        }
    }
}
