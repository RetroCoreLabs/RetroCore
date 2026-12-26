//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Tests.Fakes;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Types;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Client.Tests.Convenience
{
    /// <summary>
    /// Verifies the spec-stub convenience extensions (the ones that resolve
    /// to the server's <c>HandleUnsupportedStub</c>) send the correct command
    /// name and shape their DTOs.
    /// </summary>
    [TestFixture]
    public class SpecStubConvenienceTests
    {
        private FakeRequestSink _sink = null!;
        private InProcessTransport _transport = null!;
        private DapClient _client = null!;

        [SetUp]
        public void Setup()
        {
            _sink = new FakeRequestSink();
            // Stubs return success=false from the server today; the wrapper still sends the request.
            _sink.Responder = r => new DapResponse { RequestSeq = r.Seq, Command = r.Command, Success = false, Message = "stub" };
            _transport = new InProcessTransport(_sink);
            _client = new DapClient(_transport);
            _transport.Open();
        }

        [TearDown]
        public void Teardown()
        {
            _client.Dispose();
            _transport.Dispose();
        }

        [Test]
        public void Goto_SendsCorrectCommand() { _client.Goto(1, 7); Assert.That(_sink.Received[0].Command, Is.EqualTo(DapCommands.Goto)); }

        [Test]
        public void RestartFrame_SendsCorrectCommand() { _client.RestartFrame(7); Assert.That(_sink.Received[0].Command, Is.EqualTo(DapCommands.RestartFrame)); }

        [Test]
        public void SetExpression_SendsCorrectCommand() { _client.SetExpression("x", "1"); Assert.That(_sink.Received[0].Command, Is.EqualTo(DapCommands.SetExpression)); }

        [Test]
        public void StepInTargets_SendsCorrectCommand() { _client.StepInTargets(0); Assert.That(_sink.Received[0].Command, Is.EqualTo(DapCommands.StepInTargets)); }

        [Test]
        public void GotoTargets_SendsCorrectCommand() { _client.GotoTargets(new Source { Path = "a.c" }, line: 10); Assert.That(_sink.Received[0].Command, Is.EqualTo(DapCommands.GotoTargets)); }

        [Test]
        public void Completions_SendsCorrectCommand() { _client.Completions("ab", column: 2); Assert.That(_sink.Received[0].Command, Is.EqualTo(DapCommands.Completions)); }

        [Test]
        public void TerminateThreads_SendsCorrectCommand() { _client.TerminateThreads(new List<int> { 1, 2 }); Assert.That(_sink.Received[0].Command, Is.EqualTo(DapCommands.TerminateThreads)); }

        [Test]
        public void BreakpointLocations_SendsCorrectCommand() { _client.BreakpointLocations(new Source { Path = "a.c" }, line: 10); Assert.That(_sink.Received[0].Command, Is.EqualTo(DapCommands.BreakpointLocations)); }

        [Test]
        public void Cancel_SendsCorrectCommand()
        {
            _sink.Responder = r => new DapResponse { RequestSeq = r.Seq, Command = r.Command, Success = true };
            _client.Cancel(requestId: 42);
            Assert.That(_sink.Received[0].Command, Is.EqualTo(DapCommands.Cancel));
        }

        [Test]
        public void Source_SendsCorrectCommand()
        {
            _sink.Responder = r => new DapResponse { RequestSeq = r.Seq, Command = r.Command, Success = true, Body = new Protocol.Responses.SourceResponseBody { Content = "" } };
            _client.Source(new Source { SourceReference = 7 });
            Assert.That(_sink.Received[0].Command, Is.EqualTo(DapCommands.Source));
        }
    }
}
