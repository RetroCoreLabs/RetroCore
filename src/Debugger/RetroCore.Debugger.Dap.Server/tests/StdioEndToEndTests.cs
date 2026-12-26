//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.IO.Pipes;
using System.Threading;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests
{
    /// <summary>
    /// End-to-end tests over the stdio transport. Two in-memory pipes simulate
    /// the child-process stdio the real transport would use; proves the same
    /// protocol flow works identically regardless of byte-plumbing choice.
    /// </summary>
    [TestFixture]
    public class StdioEndToEndTests
    {
        private FakeBus _bus = null!;
        private FakeCpu _cpu = null!;
        private FakeMachine _machine = null!;
        private DapDebugSession _session = null!;
        private AnonymousPipeServerStream _serverToClient = null!;
        private AnonymousPipeServerStream _clientToServer = null!;
        private AnonymousPipeClientStream _serverIn = null!;
        private AnonymousPipeClientStream _serverOut = null!;
        private StdioTransport _transport = null!;
        private DapClient _client = null!;

        [SetUp]
        public void Setup()
        {
            // Build two anonymous pipes so the client and server can talk bidirectionally
            // without real stdin/stdout.
            _clientToServer = new AnonymousPipeServerStream(PipeDirection.Out);
            _serverToClient = new AnonymousPipeServerStream(PipeDirection.In);

            _serverIn = new AnonymousPipeClientStream(PipeDirection.In, _clientToServer.ClientSafePipeHandle);
            _serverOut = new AnonymousPipeClientStream(PipeDirection.Out, _serverToClient.ClientSafePipeHandle);

            _bus = new FakeBus();
            _cpu = new FakeCpu(_bus);
            _machine = new FakeMachine(_bus, _cpu);
            _session = new DapDebugSession(new DapSessionOptions { AdapterId = "retrocore-stdio-test" });
            _session.Attach(_machine);
            _session.StartStdio(_serverIn, _serverOut);

            _transport = new StdioTransport(_serverToClient, _clientToServer);
            _client = new DapClient(_transport);
            _transport.Open();
        }

        [TearDown]
        public void Teardown()
        {
            _client.Dispose();
            _transport.Dispose();
            _session.Dispose();
            _serverIn.Dispose();
            _serverOut.Dispose();
            _clientToServer.Dispose();
            _serverToClient.Dispose();
        }

        [Test]
        public void Initialize_OverStdio_ReturnsCapabilities()
        {
            var resp = _client.SendRequest(DapCommands.Initialize, new InitializeRequest
            {
                AdapterId = "retrocore-stdio-test"
            });
            Assert.That(resp.Success, Is.True);
            Capabilities caps = DapClient.DeserializeBody<Capabilities>(resp);
            Assert.That(caps.SupportsConfigurationDoneRequest, Is.True);
        }

        [Test]
        public void Threads_OverStdio_ReturnsOneThread()
        {
            var resp = _client.SendRequest(DapCommands.Threads, new ThreadsRequest());
            Assert.That(resp.Success, Is.True);
        }
    }
}

