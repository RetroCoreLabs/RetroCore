//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO.Pipes;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Framing;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Serialization;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Client.Tests.Transport
{
    /// <summary>
    /// Isolated tests for <see cref="NamedPipeTransport"/> — runs against a
    /// hand-rolled <see cref="NamedPipeServerStream"/>. Cross-platform —
    /// <c>System.IO.Pipes</c> is available on Windows, Linux and macOS.
    /// </summary>
    [TestFixture]
    public class NamedPipeTransportTests
    {
        [Test]
        public void RoundTrip_ClientConnects_SendsAndReceives()
        {
            string pipeName = "dap-test-pipe-" + System.Guid.NewGuid().ToString("N").Substring(0, 8);

            Task serverTask = Task.Run(() =>
            {
                using NamedPipeServerStream server = new NamedPipeServerStream(
                    pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                server.WaitForConnection();

                // Read one request, respond to it.
                byte[] requestBody = ContentLengthReader.Read(server);
                DapRequest req = (DapRequest)DapMessageParser.Parse(requestBody);
                DapResponse resp = new DapResponse
                {
                    Seq = 10, RequestSeq = req.Seq, Command = req.Command, Success = true,
                };
                byte[] body = JsonSerializer.SerializeToUtf8Bytes(resp, DapJsonOptions.Default);
                ContentLengthWriter.Write(server, body);
                server.Flush();
                System.Threading.Thread.Sleep(100);
            });

            // Brief pause so the pipe server is listening before we try to connect.
            System.Threading.Thread.Sleep(50);

            using NamedPipeTransport transport = new NamedPipeTransport(pipeName);
            using ManualResetEventSlim gate = new ManualResetEventSlim(false);
            DapMessage? received = null;
            transport.MessageReceived += m => { received = m; gate.Set(); };
            transport.Open();

            transport.Send(new DapRequest { Seq = 1, Command = "initialize" });

            Assert.That(gate.Wait(5000), Is.True);
            Assert.That(received, Is.InstanceOf<DapResponse>());
            Assert.That(((DapResponse)received!).Command, Is.EqualTo("initialize"));

            serverTask.Wait(5000);
        }

        [Test]
        public void Open_NonexistentPipe_ThrowsCleanly()
        {
            using NamedPipeTransport t = new NamedPipeTransport("this-pipe-does-not-exist-" + System.Guid.NewGuid());
            Assert.That(() => t.Open(), Throws.InstanceOf<System.TimeoutException>()
                .Or.InstanceOf<System.IO.IOException>());
        }
    }
}
