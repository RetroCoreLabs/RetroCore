//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

using NUnit.Framework;

namespace RetroCore.Media.Catalogue.Tests
{
    /// <summary>
    /// The transport follows redirects itself, so every address on the way is put to its request
    /// check (the sites' robots.txt in the program) before it is asked.
    /// </summary>
    /// <remarks>
    /// A small server on the loopback answers each connection from a script and records the
    /// request lines, so a test can say which addresses were really asked.
    /// </remarks>
    [TestFixture]
    public sealed class HttpMediaCatalogueTransportRedirectTests
    {
        [Test]
        public void Redirect_EveryHopIsCheckedBeforeItIsAsked()
        {
            using ScriptedServer server = new ScriptedServer(
                "HTTP/1.1 302 Found\r\nLocation: /second\r\nContent-Length: 0\r\nConnection: close\r\n\r\n",
                "HTTP/1.1 200 OK\r\nContent-Length: 5\r\nConnection: close\r\n\r\nhello");
            List<string> checkedUrls = new List<string>();
            using HttpMediaCatalogueTransport transport = new HttpMediaCatalogueTransport(TimeSpan.FromSeconds(10));
            transport.RequestCheck = url => checkedUrls.Add(url);

            string text = transport.GetText(server.Base + "first");

            Assert.That(text, Is.EqualTo("hello"));
            Assert.That(checkedUrls, Is.EqualTo(new[] { server.Base + "first", server.Base + "second" }));
            Assert.That(server.RequestLines(), Is.EqualTo(new[] { "GET /first HTTP/1.1", "GET /second HTTP/1.1" }));
        }

        [Test]
        public void Redirect_ToARefusedAddress_IsNotAsked()
        {
            using ScriptedServer server = new ScriptedServer(
                "HTTP/1.1 302 Found\r\nLocation: /closed/file.bin\r\nContent-Length: 0\r\nConnection: close\r\n\r\n",
                "HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nno");
            using HttpMediaCatalogueTransport transport = new HttpMediaCatalogueTransport(TimeSpan.FromSeconds(10));
            transport.RequestCheck = url =>
            {
                if (url.Contains("/closed/", StringComparison.Ordinal))
                {
                    throw new RobotsTxtRefusedException(url, "\"Disallow: /closed/\" in the group for User-agent: *");
                }
            };
            using MemoryStream body = new MemoryStream();

            RobotsTxtRefusedException? refused = Assert.Throws<RobotsTxtRefusedException>(() => transport.GetToStream(server.Base + "open/file.bin", body, null));

            Assert.That(refused!.Url, Is.EqualTo(server.Base + "closed/file.bin"));
            Assert.That(server.RequestLines(), Is.EqualTo(new[] { "GET /open/file.bin HTTP/1.1" }), "the refused address was never asked");
            Assert.That(body.Length, Is.EqualTo(0));
        }

        [Test]
        public void PostRedirectedWith303_GoesOnAsAGet()
        {
            using ScriptedServer server = new ScriptedServer(
                "HTTP/1.1 303 See Other\r\nLocation: /result\r\nContent-Length: 0\r\nConnection: close\r\n\r\n",
                "HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok");
            using HttpMediaCatalogueTransport transport = new HttpMediaCatalogueTransport(TimeSpan.FromSeconds(10));

            string text = transport.PostFormText(server.Base + "search", "q=elite", "text/html");

            Assert.That(text, Is.EqualTo("ok"));
            Assert.That(server.RequestLines(), Is.EqualTo(new[] { "POST /search HTTP/1.1", "GET /result HTTP/1.1" }));
        }

        [Test]
        public void FetchRobotsTxt_GivesTheStatus_TheText_OrNoAnswer()
        {
            using ScriptedServer found = new ScriptedServer("HTTP/1.1 200 OK\r\nContent-Length: 25\r\nConnection: close\r\n\r\nUser-agent: *\nDisallow: /");
            using ScriptedServer missing = new ScriptedServer("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
            using HttpMediaCatalogueTransport transport = new HttpMediaCatalogueTransport(TimeSpan.FromSeconds(10));
            transport.RequestCheck = url => throw new InvalidOperationException("robots.txt itself is not put to the check: " + url);

            RobotsTxtFetchResult a = transport.FetchRobotsTxt(found.Base + "robots.txt");
            RobotsTxtFetchResult b = transport.FetchRobotsTxt(missing.Base + "robots.txt");
            int closedPort = found.Port;
            found.Dispose();
            RobotsTxtFetchResult c = transport.FetchRobotsTxt("http://127.0.0.1:" + closedPort.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/robots.txt");

            Assert.That(a.StatusCode, Is.EqualTo(200));
            Assert.That(a.Text, Is.EqualTo("User-agent: *\nDisallow: /"));
            Assert.That(b.StatusCode, Is.EqualTo(404));
            Assert.That(c.StatusCode, Is.EqualTo(0), "nobody listening: no answer");
            Assert.That(c.Error, Is.Not.Empty);
        }

        [Test]
        public void ObeyingTransport_ReadsTheSitesRobotsTxtFirst_AndRefusesWhatItForbids()
        {
            using ScriptedServer server = new ScriptedServer(
                "HTTP/1.1 200 OK\r\nContent-Length: 34\r\nConnection: close\r\n\r\nUser-agent: RetroCore\nDisallow: /x",
                "HTTP/1.1 200 OK\r\nContent-Length: 4\r\nConnection: close\r\n\r\nopen");
            using HttpMediaCatalogueTransport transport = HttpMediaCatalogueTransport.CreateObeyingRobotsTxt();

            Assert.That(transport.GetText(server.Base + "open"), Is.EqualTo("open"));
            Assert.Throws<RobotsTxtRefusedException>(() => transport.GetText(server.Base + "x/closed"));

            Assert.That(server.RequestLines(), Is.EqualTo(new[] { "GET /robots.txt HTTP/1.1", "GET /open HTTP/1.1" }), "robots.txt once, then only the allowed address");
        }

        /// <summary>
        /// Answers one connection per scripted reply, in order, and records each request line.
        /// </summary>
        private sealed class ScriptedServer : IDisposable
        {
            private readonly TcpListener _listener;

            private readonly Thread _thread;

            private readonly string[] _replies;

            private readonly List<string> _requestLines = new List<string>();

            private readonly object _lock = new object();

            public ScriptedServer(params string[] replies)
            {
                _replies = replies;
                _listener = new TcpListener(IPAddress.Loopback, 0);
                _listener.Start();
                Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
                Base = "http://127.0.0.1:" + Port.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/";
                _thread = new Thread(Serve) { IsBackground = true, Name = "scripted test server" };
                _thread.Start();
            }

            public int Port { get; }

            public string Base { get; }

            public string[] RequestLines()
            {
                lock (_lock)
                {
                    return _requestLines.ToArray();
                }
            }

            public void Dispose()
            {
                _listener.Stop();
                _thread.Join(5000);
            }

            private void Serve()
            {
                try
                {
                    for (int i = 0; i < _replies.Length; i++)
                    {
                        using TcpClient client = _listener.AcceptTcpClient();
                        using NetworkStream stream = client.GetStream();
                        string request = ReadHead(stream);
                        int end = request.IndexOf("\r\n", StringComparison.Ordinal);
                        lock (_lock)
                        {
                            _requestLines.Add(end < 0 ? request : request.Substring(0, end));
                        }
                        byte[] reply = Encoding.ASCII.GetBytes(_replies[i]);
                        stream.Write(reply, 0, reply.Length);
                        stream.Flush();
                    }
                }
                catch (SocketException)
                {
                    // The listener was stopped: the test is over.
                }
                catch (IOException)
                {
                    // The client went away; the test's own asserts report what it saw.
                }
                catch (InvalidOperationException)
                {
                    // Stopped between two connections: "Not listening", or the socket is disposed
                    // (ObjectDisposedException is one of these). Not caught, it ends the test process.
                }
            }

            // Reads the request head up to its blank line, and a form body when it says it has one.
            private static string ReadHead(NetworkStream stream)
            {
                byte[] buf = new byte[8192];
                int seen = 0;
                while (seen < buf.Length)
                {
                    int n = stream.Read(buf, seen, buf.Length - seen);
                    if (n <= 0)
                    {
                        break;
                    }
                    seen += n;
                    string text = Encoding.ASCII.GetString(buf, 0, seen);
                    int head = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                    if (head < 0)
                    {
                        continue;
                    }
                    int length = 0;
                    int at = text.IndexOf("Content-Length:", StringComparison.OrdinalIgnoreCase);
                    if (at >= 0 && at < head)
                    {
                        int lineEnd = text.IndexOf("\r\n", at, StringComparison.Ordinal);
                        length = int.Parse(text.Substring(at + 15, lineEnd - at - 15).Trim(), System.Globalization.CultureInfo.InvariantCulture);
                    }
                    if (seen >= head + 4 + length)
                    {
                        return text;
                    }
                }
                return Encoding.ASCII.GetString(buf, 0, seen);
            }
        }
    }
}
