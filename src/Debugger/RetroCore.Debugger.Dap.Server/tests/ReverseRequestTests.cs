//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Threading;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests
{
    /// <summary>
    /// Reverse-request flow — server issues a request (<c>runInTerminal</c>,
    /// <c>startDebugging</c>) to the client, blocks until the client replies
    /// via <c>DapClient.RespondToReverseRequest</c>, and receives the result.
    /// </summary>
    [TestFixture]
    public class ReverseRequestTests
    {
        [Test]
        public void ServerIssuesRunInTerminal_ClientRespondsWithPid()
        {
            MockMachine m = MockMachine.Create();
            using DapDebugSession session = new DapDebugSession();
            session.Attach(m);
            using InProcessTransport transport = new InProcessTransport(session);
            using DapClient client = new DapClient(transport);
            transport.Open();

            // Subscribe on the client side: on every reverse request, reply with a canned response.
            client.ReverseRequestReceived += req =>
            {
                if (req.Command == DapCommands.RunInTerminal)
                {
                    client.RespondToReverseRequest(new DapResponse
                    {
                        RequestSeq = req.Seq,
                        Command = req.Command,
                        Success = true,
                        Body = new Protocol.Responses.RunInTerminalResponseBody { ProcessId = 12345 }
                    });
                }
            };

            DapResponse result = session.SendReverseRequest(DapCommands.RunInTerminal,
                new RunInTerminalRequest
                {
                    Kind = "integrated",
                    Title = "Debuggee",
                    Cwd = "/tmp",
                });

            Assert.That(result.Success, Is.True);
            Protocol.Responses.RunInTerminalResponseBody body =
                DapClient.DeserializeBody<Protocol.Responses.RunInTerminalResponseBody>(result);
            Assert.That(body.ProcessId, Is.EqualTo(12345));
        }

        [Test]
        public void ServerIssuesReverseRequest_NoClientReply_TimesOutGracefully()
        {
            MockMachine m = MockMachine.Create();
            using DapDebugSession session = new DapDebugSession();
            session.Attach(m);
            using InProcessTransport transport = new InProcessTransport(session);
            using DapClient client = new DapClient(transport);
            transport.Open();

            // NO reverse-request handler subscribed — server must time out cleanly.
            DapResponse result = session.SendReverseRequest(DapCommands.StartDebugging, new { }, timeoutMs: 100);

            Assert.That(result.Success, Is.False);
            Assert.That(result.Message, Does.Contain("timed out"));
        }

        [Test]
        public void MultipleReverseRequests_EachCorrelatesToIndependentReply()
        {
            MockMachine m = MockMachine.Create();
            using DapDebugSession session = new DapDebugSession();
            session.Attach(m);
            using InProcessTransport transport = new InProcessTransport(session);
            using DapClient client = new DapClient(transport);
            transport.Open();

            client.ReverseRequestReceived += req =>
            {
                // Echo the command name in the response body.
                client.RespondToReverseRequest(new DapResponse
                {
                    RequestSeq = req.Seq,
                    Command = req.Command,
                    Success = true,
                    Message = "echo:" + req.Command,
                });
            };

            DapResponse r1 = session.SendReverseRequest(DapCommands.RunInTerminal, new { });
            DapResponse r2 = session.SendReverseRequest(DapCommands.StartDebugging, new { });
            DapResponse r3 = session.SendReverseRequest(DapCommands.RunInTerminal, new { });

            Assert.That(r1.Message, Is.EqualTo("echo:" + DapCommands.RunInTerminal));
            Assert.That(r2.Message, Is.EqualTo("echo:" + DapCommands.StartDebugging));
            Assert.That(r3.Message, Is.EqualTo("echo:" + DapCommands.RunInTerminal));
            Assert.That(r1.RequestSeq, Is.Not.EqualTo(r2.RequestSeq));
            Assert.That(r2.RequestSeq, Is.Not.EqualTo(r3.RequestSeq));
        }
    }
}
