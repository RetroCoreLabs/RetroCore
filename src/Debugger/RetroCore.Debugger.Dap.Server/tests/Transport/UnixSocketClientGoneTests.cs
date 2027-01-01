//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using RetroCore.Debugger.Dap.Server.Transport;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Transport
{
    /// <summary>A client on a Unix socket that goes as soon as it has come is still seen to go.</summary>
    [TestFixture]
    public class UnixSocketClientGoneTests
    {
        private const int Clients = 200;
        private const int TimeoutMs = 20_000;

        /// <summary>
        /// Every client that comes and goes at once is told of, each one time. The server must hook the
        /// end of a connection before it reads from it: with the two the other way round some of these
        /// clients end in between and nobody hears of them.
        /// </summary>
        [Test]
        public void ClientsThatGoAtOnce_AreAllToldOf()
        {
            string path = Path.Combine(Path.GetTempPath(), "rc-" + Guid.NewGuid().ToString("N")[..12]);
            int gone = 0;
            using UnixSocketServerTransport server = new UnixSocketServerTransport(path);
            ((ITellsOfGoneClients)server).ClientGone += _ => Interlocked.Increment(ref gone);
            server.Start((_, _) => { });

            for (int i = 0; i < Clients; i++)
            {
                using Socket client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                client.Connect(new UnixDomainSocketEndPoint(path));
                client.Close();

                // One at a time: more than the listener's queue holds are refused.
                int expected = i + 1;
                SpinWait.SpinUntil(() => Volatile.Read(ref gone) >= expected, TimeoutMs);
                Assert.That(Volatile.Read(ref gone), Is.EqualTo(expected), "clients the server has seen go");
            }
        }
    }
}
