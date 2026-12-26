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
using System.Text;
using System.Threading;

using NUnit.Framework;

namespace RetroCore.Media.Catalogue.Tests
{
    /// <summary>
    /// The real HTTP transport against a local server that sends its body slowly: does the
    /// per-request timeout cut off a download that is still arriving?
    /// </summary>
    /// <remarks>
    /// The ratings download is about 109 MB. On a slow line it takes longer than the two-minute
    /// timeout, so whether that timeout covers reading the body decides whether the download can
    /// ever finish there. The server below answers the headers at once, then sends one chunk every
    /// 300 ms for about 2.4 s, against a 1 s timeout.
    /// </remarks>
    [TestFixture]
    public sealed class HttpMediaCatalogueTransportTests
    {
        private const int Chunks = 8;

        private const int ChunkBytes = 1000;

        private const int ChunkGapMilliseconds = 300;

        private const int StallMilliseconds = 6000;

        [Test]
        public void GetToStream_BodyStillArrivingAfterTheTimeout_IsReadToTheEnd()
        {
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            Thread server = new Thread(() => ServeSlowly(listener, false)) { IsBackground = true, Name = "slow test server" };
            server.Start();
            try
            {
                using HttpMediaCatalogueTransport transport = new HttpMediaCatalogueTransport(TimeSpan.FromSeconds(1));
                using MemoryStream body = new MemoryStream();
                long started = Environment.TickCount64;

                long copied = transport.GetToStream("http://127.0.0.1:" + port.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/slow", body, null);

                long ms = Environment.TickCount64 - started;
                TestContext.Progress.WriteLine("Read " + copied.ToString(System.Globalization.CultureInfo.InvariantCulture) + " bytes in " + ms.ToString(System.Globalization.CultureInfo.InvariantCulture) + " ms against a 1000 ms timeout");
                Assert.That(ms, Is.GreaterThan(1500), "the body must really have taken longer than the timeout, or the test proves nothing");
                Assert.That(copied, Is.EqualTo(Chunks * ChunkBytes));
            }
            finally
            {
                listener.Stop();
                server.Join(5000);
            }
        }

        [Test]
        public void GetToStream_ServerStopsSendingMidBody_FailsAfterOneTimeoutInsteadOfHanging()
        {
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            Thread server = new Thread(() => ServeSlowly(listener, true)) { IsBackground = true, Name = "stalling test server" };
            server.Start();
            try
            {
                using HttpMediaCatalogueTransport transport = new HttpMediaCatalogueTransport(TimeSpan.FromSeconds(1));
                using MemoryStream body = new MemoryStream();
                long started = Environment.TickCount64;

                IOException? failure = Assert.Throws<IOException>(() =>
                    transport.GetToStream("http://127.0.0.1:" + port.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/stall", body, null));

                long ms = Environment.TickCount64 - started;
                TestContext.Progress.WriteLine("Gave up after " + ms.ToString(System.Globalization.CultureInfo.InvariantCulture) + " ms: " + failure!.Message);
                Assert.That(ms, Is.LessThan(StallMilliseconds), "it must give up on its own, not wait for the server");
                Assert.That(failure.Message, Does.Contain("stopped").Or.Contain("ended after"));
            }
            finally
            {
                listener.Stop();
                server.Join(StallMilliseconds + 2000);
            }
        }

        private static void ServeSlowly(TcpListener listener, bool stallAfterFirstChunk)
        {
            try
            {
                using TcpClient client = listener.AcceptTcpClient();
                using NetworkStream stream = client.GetStream();
                // Read the request up to its blank line, so the client is not reset mid-send.
                byte[] request = new byte[4096];
                int seen = 0;
                while (seen < request.Length)
                {
                    int n = stream.Read(request, seen, request.Length - seen);
                    if (n <= 0)
                    {
                        break;
                    }
                    seen += n;
                    if (Encoding.ASCII.GetString(request, 0, seen).Contains("\r\n\r\n", StringComparison.Ordinal))
                    {
                        break;
                    }
                }
                byte[] head = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/zip\r\nContent-Length: "
                    + (Chunks * ChunkBytes).ToString(System.Globalization.CultureInfo.InvariantCulture) + "\r\nConnection: close\r\n\r\n");
                stream.Write(head, 0, head.Length);
                stream.Flush();
                byte[] chunk = new byte[ChunkBytes];
                for (int i = 0; i < Chunks; i++)
                {
                    // The server's pace is the thing under test, so this wait is the point of the
                    // test, not a guess at how long something else takes.
                    Thread.Sleep(i == 1 && stallAfterFirstChunk ? StallMilliseconds : ChunkGapMilliseconds);
                    stream.Write(chunk, 0, chunk.Length);
                    stream.Flush();
                }
            }
            catch (IOException)
            {
                // The client gave up (a timeout cut it off); the test's own assert reports that.
            }
            catch (SocketException)
            {
                // Same: listener stopped or client gone.
            }
        }
    }
}
