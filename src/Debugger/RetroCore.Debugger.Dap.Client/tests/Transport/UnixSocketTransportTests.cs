//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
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
    /// Isolated tests for <see cref="UnixSocketTransport"/>. Requires
    /// <c>AF_UNIX</c> — on Windows 10+ (1803 RS4), modern Linux, and macOS.
    /// Skipped on older platforms via <see cref="PlatformSupportsAfUnix"/>.
    /// </summary>
    [TestFixture]
    public class UnixSocketTransportTests
    {
        private static bool PlatformSupportsAfUnix()
        {
            try
            {
                using Socket probe = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                return true;
            }
            catch
            {
                return false;
            }
        }

        [Test]
        public void RoundTrip_OverUnixSocket()
        {
            if (!PlatformSupportsAfUnix())
            {
                Assert.Ignore("Platform does not support AF_UNIX.");
                return;
            }

            string socketPath = Path.Combine(Path.GetTempPath(), "dap-test-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".sock");

            Task serverTask = Task.Run(() =>
            {
                using Socket listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                listener.Bind(new UnixDomainSocketEndPoint(socketPath));
                listener.Listen(1);
                using Socket accepted = listener.Accept();
                using NetworkStream stream = new NetworkStream(accepted, ownsSocket: false);

                byte[] reqBody = ContentLengthReader.Read(stream);
                DapRequest req = (DapRequest)DapMessageParser.Parse(reqBody);
                DapResponse resp = new DapResponse
                {
                    Seq = 10, RequestSeq = req.Seq, Command = req.Command, Success = true,
                };
                byte[] body = JsonSerializer.SerializeToUtf8Bytes(resp, DapJsonOptions.Default);
                ContentLengthWriter.Write(stream, body);
                stream.Flush();
                Thread.Sleep(100);
            });

            Thread.Sleep(100);

            using UnixSocketTransport transport = new UnixSocketTransport(socketPath);
            using ManualResetEventSlim gate = new ManualResetEventSlim(false);
            DapMessage? received = null;
            transport.MessageReceived += m => { received = m; gate.Set(); };
            transport.Open();
            transport.Send(new DapRequest { Seq = 1, Command = "initialize" });

            Assert.That(gate.Wait(5000), Is.True);
            Assert.That(received, Is.InstanceOf<DapResponse>());

            serverTask.Wait(5000);
            try { File.Delete(socketPath); } catch { /* swallow */ }
        }

        [Test]
        public void Open_NonexistentPath_ThrowsCleanly()
        {
            if (!PlatformSupportsAfUnix())
            {
                Assert.Ignore("Platform does not support AF_UNIX.");
                return;
            }
            using UnixSocketTransport t = new UnixSocketTransport("/tmp/definitely-does-not-exist-" + Guid.NewGuid());
            Assert.That(() => t.Open(), Throws.InstanceOf<SocketException>()
                .Or.InstanceOf<IOException>());
        }
    }
}
