//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO.Pipes;
using System.Text.Json;
using System.Threading;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Framing;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Serialization;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Client.Tests.Transport
{
    /// <summary>
    /// Isolated tests for <see cref="StdioTransport"/> using in-memory
    /// anonymous pipes instead of real stdin/stdout.
    /// </summary>
    [TestFixture]
    public class StdioTransportTests
    {
        [Test]
        public void RoundTrip_PeerWritesResponse_ClientReceives()
        {
            using AnonymousPipeServerStream peerToClient = new AnonymousPipeServerStream(PipeDirection.Out);
            using AnonymousPipeServerStream clientToPeer = new AnonymousPipeServerStream(PipeDirection.In);
            using AnonymousPipeClientStream clientIn = new AnonymousPipeClientStream(PipeDirection.In, peerToClient.ClientSafePipeHandle);
            using AnonymousPipeClientStream clientOut = new AnonymousPipeClientStream(PipeDirection.Out, clientToPeer.ClientSafePipeHandle);

            using StdioTransport transport = new StdioTransport(clientIn, clientOut);
            using ManualResetEventSlim received = new ManualResetEventSlim(false);
            DapMessage? incoming = null;
            transport.MessageReceived += m => { incoming = m; received.Set(); };
            transport.Open();

            // Simulate the peer: craft a framed response.
            DapResponse fake = new DapResponse
            {
                Seq = 500,
                RequestSeq = 1,
                Command = "initialize",
                Success = true,
            };
            byte[] body = JsonSerializer.SerializeToUtf8Bytes(fake, DapJsonOptions.Default);
            ContentLengthWriter.Write(peerToClient, body);
            peerToClient.Flush();

            Assert.That(received.Wait(2000), Is.True);
            Assert.That(incoming, Is.InstanceOf<DapResponse>());
            Assert.That(((DapResponse)incoming!).RequestSeq, Is.EqualTo(1));
        }

        [Test]
        public void Send_WritesContentLengthFramedBytes()
        {
            using AnonymousPipeServerStream peerToClient = new AnonymousPipeServerStream(PipeDirection.Out);
            using AnonymousPipeServerStream clientToPeer = new AnonymousPipeServerStream(PipeDirection.In);
            using AnonymousPipeClientStream clientIn = new AnonymousPipeClientStream(PipeDirection.In, peerToClient.ClientSafePipeHandle);
            using AnonymousPipeClientStream clientOut = new AnonymousPipeClientStream(PipeDirection.Out, clientToPeer.ClientSafePipeHandle);

            using StdioTransport transport = new StdioTransport(clientIn, clientOut);
            transport.Open();

            transport.Send(new DapRequest { Seq = 1, Command = "initialize" });
            byte[] bodyBytes = ContentLengthReader.Read(clientToPeer);
            DapMessage m = DapMessageParser.Parse(bodyBytes);
            Assert.That(m, Is.InstanceOf<DapRequest>());
            Assert.That(((DapRequest)m).Command, Is.EqualTo("initialize"));
        }

        [Test]
        public void IsOpen_ReflectsState()
        {
            using AnonymousPipeServerStream peerToClient = new AnonymousPipeServerStream(PipeDirection.Out);
            using AnonymousPipeServerStream clientToPeer = new AnonymousPipeServerStream(PipeDirection.In);
            using AnonymousPipeClientStream clientIn = new AnonymousPipeClientStream(PipeDirection.In, peerToClient.ClientSafePipeHandle);
            using AnonymousPipeClientStream clientOut = new AnonymousPipeClientStream(PipeDirection.Out, clientToPeer.ClientSafePipeHandle);

            StdioTransport transport = new StdioTransport(clientIn, clientOut);
            Assert.That(transport.IsOpen, Is.False);
            transport.Open();
            Assert.That(transport.IsOpen, Is.True);
            transport.Close();
            Assert.That(transport.IsOpen, Is.False);
            transport.Dispose();
        }
    }
}
