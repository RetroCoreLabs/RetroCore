//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Net;
using System.Net.Sockets;
using NUnit.Framework;
using RetroCore.Buses.NDBus.Telnet;

namespace RetroCore.Buses.NDBus.Tests.Rebuilt
{
    /// <summary>Taking down a line card's TCP line.</summary>
    [TestFixture]
    public sealed class TelnetModemStopTests
    {
        // Twenty times, because the fault needs the line to be closed before its own thread has begun.
        [Test]
        public void ALineClosedStraightAfterItWasOpened_GivesItsPortBack()
        {
            for (int i = 0; i < 20; i++)
            {
                int port = FreePort();
                TelnetModem line = new TelnetModem();
                Assert.That(line.StartModem(true, "127.0.0.1", port), Is.True);

                line.Dispose();

                using Socket next = Listen(port);
            }
        }

        private static int FreePort()
        {
            using Socket probe = Listen(0);
            return ((IPEndPoint)probe.LocalEndPoint!).Port;
        }

        private static Socket Listen(int port)
        {
            Socket socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            socket.Bind(new IPEndPoint(IPAddress.Loopback, port));
            socket.Listen(1);
            return socket;
        }
    }
}
