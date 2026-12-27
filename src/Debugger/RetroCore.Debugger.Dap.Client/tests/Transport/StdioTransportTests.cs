//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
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
            using Pipes pipes = new Pipes();

            using StdioTransport transport = new StdioTransport(pipes.ClientIn, pipes.ClientOut);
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
            ContentLengthWriter.Write(pipes.PeerToClient, body);
            pipes.PeerToClient.Flush();

            Assert.That(received.Wait(2000), Is.True);
            Assert.That(incoming, Is.InstanceOf<DapResponse>());
            Assert.That(((DapResponse)incoming!).RequestSeq, Is.EqualTo(1));
        }

        [Test]
        public void Send_WritesContentLengthFramedBytes()
        {
            using Pipes pipes = new Pipes();

            using StdioTransport transport = new StdioTransport(pipes.ClientIn, pipes.ClientOut);
            transport.Open();

            transport.Send(new DapRequest { Seq = 1, Command = "initialize" });
            byte[] bodyBytes = ContentLengthReader.Read(pipes.ClientToPeer);
            DapMessage m = DapMessageParser.Parse(bodyBytes);
            Assert.That(m, Is.InstanceOf<DapRequest>());
            Assert.That(((DapRequest)m).Command, Is.EqualTo("initialize"));
        }

        [Test]
        public void IsOpen_ReflectsState()
        {
            using Pipes pipes = new Pipes();

            StdioTransport transport = new StdioTransport(pipes.ClientIn, pipes.ClientOut);
            Assert.That(transport.IsOpen, Is.False);
            transport.Open();
            Assert.That(transport.IsOpen, Is.True);
            transport.Close();
            Assert.That(transport.IsOpen, Is.False);
            transport.Dispose();
        }

        // Both directions of a child process's standard streams.
        private sealed class Pipes : IDisposable
        {
            public readonly AnonymousPipeServerStream PeerToClient = new AnonymousPipeServerStream(PipeDirection.Out);
            public readonly AnonymousPipeServerStream ClientToPeer = new AnonymousPipeServerStream(PipeDirection.In);
            public readonly AnonymousPipeClientStream ClientIn;
            public readonly AnonymousPipeClientStream ClientOut;

            public Pipes()
            {
                ClientIn = new AnonymousPipeClientStream(PipeDirection.In, PeerToClient.ClientSafePipeHandle);
                ClientOut = new AnonymousPipeClientStream(PipeDirection.Out, ClientToPeer.ClientSafePipeHandle);
            }

            // The writing end first: that ends the transport's read, and on Linux closing the
            // reading end waits for it.
            public void Dispose()
            {
                PeerToClient.Dispose();
                ClientIn.Dispose();
                ClientOut.Dispose();
                ClientToPeer.Dispose();
            }
        }
    }
}
