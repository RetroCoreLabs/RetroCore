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
    /// Adversarial TCP stream tests — verifies <see cref="TcpTransport"/>
    /// correctly reassembles messages when the peer writes in odd patterns:
    /// one byte at a time, multiple messages in one write, large payloads,
    /// partial header followed by full body, etc.
    /// </summary>
    [TestFixture]
    public class TcpAdversarialStreamTests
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
        public void OneByteAtATime_ClientReassemblesFull()
        {
            Task serverTask = Task.Run(() =>
            {
                using TcpClient accepted = _listener.AcceptTcpClient();
                NetworkStream stream = accepted.GetStream();
                DapResponse fake = new DapResponse { Seq = 2, RequestSeq = 1, Command = "initialize", Success = true };
                byte[] body = JsonSerializer.SerializeToUtf8Bytes(fake, DapJsonOptions.Default);
                using MemoryStream framed = new MemoryStream();
                ContentLengthWriter.Write(framed, body);
                byte[] wire = framed.ToArray();
                // Dribble one byte per write with a short sleep.
                for (int i = 0; i < wire.Length; i++)
                {
                    stream.WriteByte(wire[i]);
                    stream.Flush();
                    Thread.Sleep(1);
                }
                stream.CopyTo(Stream.Null);   // hangs up when the client has, never before
            });

            using TcpTransport t = new TcpTransport("127.0.0.1", _port);
            using ManualResetEventSlim gate = new ManualResetEventSlim(false);
            DapMessage? received = null;
            t.MessageReceived += m => { received = m; gate.Set(); };
            t.Open();
            t.Send(new DapRequest { Seq = 1, Command = "initialize" });
            // The client transport never actually needs to send anything for the
            // dribble test — but the server already accepted, so we just wait.

            Assert.That(gate.Wait(5000), Is.True);
            Assert.That(received, Is.InstanceOf<DapResponse>());
            t.Close();
            serverTask.Wait(5000);
        }

        [Test]
        public void TwoMessagesInOneWrite_ClientSplitsCorrectly()
        {
            Task serverTask = Task.Run(() =>
            {
                using TcpClient accepted = _listener.AcceptTcpClient();
                NetworkStream stream = accepted.GetStream();
                DapResponse m1 = new DapResponse { Seq = 10, RequestSeq = 1, Command = "a", Success = true };
                DapResponse m2 = new DapResponse { Seq = 11, RequestSeq = 2, Command = "b", Success = true };
                byte[] b1 = JsonSerializer.SerializeToUtf8Bytes(m1, DapJsonOptions.Default);
                byte[] b2 = JsonSerializer.SerializeToUtf8Bytes(m2, DapJsonOptions.Default);
                using MemoryStream framed = new MemoryStream();
                ContentLengthWriter.Write(framed, b1);
                ContentLengthWriter.Write(framed, b2);
                byte[] wire = framed.ToArray();
                stream.Write(wire, 0, wire.Length);
                stream.Flush();
                stream.CopyTo(Stream.Null);   // hangs up when the client has, never before
            });

            using TcpTransport t = new TcpTransport("127.0.0.1", _port);
            int received = 0;
            using CountdownEvent gate = new CountdownEvent(2);
            t.MessageReceived += m => { Interlocked.Increment(ref received); gate.Signal(); };
            t.Open();
            t.Send(new DapRequest { Seq = 1, Command = "a" });

            Assert.That(gate.Wait(5000), Is.True, "Expected two messages, got " + received);
            t.Close();
            serverTask.Wait(5000);
        }

        [Test]
        public void LargeMessage_64KBBody_RoundTrips()
        {
            // Build a DapResponse whose Body is a ~64 KB payload string.
            string big = new string('x', 64 * 1024);
            DapResponse fake = new DapResponse
            {
                Seq = 2, RequestSeq = 1, Command = "big", Success = true, Message = big,
            };

            Task serverTask = Task.Run(() =>
            {
                using TcpClient accepted = _listener.AcceptTcpClient();
                NetworkStream stream = accepted.GetStream();
                byte[] body = JsonSerializer.SerializeToUtf8Bytes(fake, DapJsonOptions.Default);
                ContentLengthWriter.Write(stream, body);
                stream.Flush();
                stream.CopyTo(Stream.Null);   // hangs up when the client has, never before
            });

            using TcpTransport t = new TcpTransport("127.0.0.1", _port);
            using ManualResetEventSlim gate = new ManualResetEventSlim(false);
            DapResponse? received = null;
            t.MessageReceived += m => { if (m is DapResponse r) { received = r; gate.Set(); } };
            t.Open();
            t.Send(new DapRequest { Seq = 1, Command = "big" });

            Assert.That(gate.Wait(5000), Is.True);
            Assert.That(received!.Message, Is.EqualTo(big));
            t.Close();
            serverTask.Wait(5000);
        }

        [Test]
        public void PartialHeader_ThenFullBody_Reassembles()
        {
            Task serverTask = Task.Run(() =>
            {
                using TcpClient accepted = _listener.AcceptTcpClient();
                NetworkStream stream = accepted.GetStream();
                DapResponse fake = new DapResponse { Seq = 2, RequestSeq = 1, Command = "a", Success = true };
                byte[] body = JsonSerializer.SerializeToUtf8Bytes(fake, DapJsonOptions.Default);
                using MemoryStream framed = new MemoryStream();
                ContentLengthWriter.Write(framed, body);
                byte[] wire = framed.ToArray();

                // Send first half of the header (includes "Content-Length: ").
                int half = 10;
                stream.Write(wire, 0, half);
                stream.Flush();
                Thread.Sleep(50);
                // Send the remainder.
                stream.Write(wire, half, wire.Length - half);
                stream.Flush();
                stream.CopyTo(Stream.Null);   // hangs up when the client has, never before
            });

            using TcpTransport t = new TcpTransport("127.0.0.1", _port);
            using ManualResetEventSlim gate = new ManualResetEventSlim(false);
            t.MessageReceived += _ => gate.Set();
            t.Open();
            t.Send(new DapRequest { Seq = 1, Command = "a" });

            Assert.That(gate.Wait(5000), Is.True);
            t.Close();
            serverTask.Wait(5000);
        }
    }
}
