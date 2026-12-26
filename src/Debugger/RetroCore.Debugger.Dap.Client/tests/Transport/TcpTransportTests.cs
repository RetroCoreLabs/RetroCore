//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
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
    /// Isolated tests for <see cref="TcpTransport"/> — uses a hand-written
    /// <see cref="TcpListener"/> so the server logic isn't involved and the
    /// transport is exercised as a pure byte-plumbing component.
    /// </summary>
    [TestFixture]
    public class TcpTransportTests
    {
        private TcpListener _listener = null!;
        private int _port;

        [SetUp]
        public void Setup()
        {
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            _port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        }

        [TearDown]
        public void Teardown()
        {
            try { _listener.Stop(); _listener.Dispose(); } catch { /* swallow */ }
        }

        [Test]
        public void Open_ConnectToNonexistentPort_Throws()
        {
            using TcpTransport t = new TcpTransport("127.0.0.1", 1);
            Assert.That(() => t.Open(), Throws.InstanceOf<SocketException>());
        }

        [Test]
        public void RoundTrip_SendRequest_ReceiveResponse()
        {
            // Test harness: accept the connection, read one framed request, write one framed response.
            Task serverTask = Task.Run(() =>
            {
                TcpClient server = _listener.AcceptTcpClient();
                NetworkStream stream = server.GetStream();
                byte[] req = ContentLengthReader.Read(stream);
                DapRequest incoming = (DapRequest)DapMessageParser.Parse(req);
                DapResponse resp = new DapResponse
                {
                    Seq = 100,
                    RequestSeq = incoming.Seq,
                    Command = incoming.Command,
                    Success = true,
                };
                byte[] body = JsonSerializer.SerializeToUtf8Bytes(resp, DapJsonOptions.Default);
                ContentLengthWriter.Write(stream, body);
                stream.Flush();
                // Keep the socket open briefly so the client's read pump doesn't see a premature close.
                System.Threading.Thread.Sleep(100);
                server.Close();
            });

            using TcpTransport t = new TcpTransport("127.0.0.1", _port);
            using ManualResetEventSlim gate = new ManualResetEventSlim(false);
            DapMessage? received = null;
            t.MessageReceived += m => { received = m; gate.Set(); };
            t.Open();

            DapRequest outgoing = new DapRequest { Seq = 1, Command = "initialize" };
            t.Send(outgoing);

            Assert.That(gate.Wait(2000), Is.True);
            Assert.That(received, Is.InstanceOf<DapResponse>());
            Assert.That(((DapResponse)received!).Command, Is.EqualTo("initialize"));

            serverTask.Wait(2000);
        }

        [Test]
        public void Close_FiresClosedEvent()
        {
            using ManualResetEventSlim gate = new ManualResetEventSlim(false);
            string reason = "";

            Task serverTask = Task.Run(() =>
            {
                try
                {
                    TcpClient server = _listener.AcceptTcpClient();
                    System.Threading.Thread.Sleep(100);
                    server.Close();
                }
                catch { /* swallow */ }
            });

            using TcpTransport t = new TcpTransport("127.0.0.1", _port);
            t.Closed += r => { reason = r; gate.Set(); };
            t.Open();
            t.Close();

            Assert.That(gate.Wait(2000), Is.True);
            Assert.That(reason, Is.Not.Empty);

            serverTask.Wait(2000);
        }

        [Test]
        public void SendBeforeOpen_Throws()
        {
            using TcpTransport t = new TcpTransport("127.0.0.1", _port);
            Assert.That(() => t.Send(new DapRequest { Seq = 1, Command = "x" }),
                Throws.InstanceOf<InvalidOperationException>());
        }

        [Test]
        public void IsOpen_ReflectsState()
        {
            // Accept + hold the connection for 500 ms so the client's IsOpen=True
            // assertion isn't racing against the read pump's post-close state update.
            Task serverTask = Task.Run(() =>
            {
                try
                {
                    using TcpClient accepted = _listener.AcceptTcpClient();
                    System.Threading.Thread.Sleep(500);
                }
                catch { /* swallow */ }
            });
            using TcpTransport t = new TcpTransport("127.0.0.1", _port);
            Assert.That(t.IsOpen, Is.False);
            t.Open();
            Assert.That(t.IsOpen, Is.True);
            t.Close();
            Assert.That(t.IsOpen, Is.False);
            serverTask.Wait(2000);
        }
    }
}
