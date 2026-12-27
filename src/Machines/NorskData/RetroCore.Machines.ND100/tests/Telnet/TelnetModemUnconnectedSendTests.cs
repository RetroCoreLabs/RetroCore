//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using RetroCore.Buses.NDBus.Telnet;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests.Telnet
{
    /// <summary>
    /// What a line does with bytes sent while nobody is connected to it.
    /// </summary>
    /// <remarks>
    /// Found 2026-11-17: SINTRAN's HDLC driver kept trying to start its X.25 link (LAPB SABM frames) while no switch was
    /// connected. TelnetModem kept every one of those bytes and delivered them all the moment the switch connected, so the
    /// switch saw dozens of link-start frames on an up link and reset the link 77 times in one second. A real cable with
    /// nobody on the other end loses what is sent into it.
    /// </remarks>
    [TestFixture]
    [Category("Telnet")]
    public class TelnetModemUnconnectedSendTests
    {
        [Test]
        public void BytesSentWithNobodyConnected_AreNotDeliveredWhenSomeoneConnects()
        {
            int port = FreePort();
            TelnetModem modem = new TelnetModem();
            Assert.That(modem.StartModem(true, "127.0.0.1", port), Is.True);

            // Nobody is connected: these go nowhere.
            byte[] stale = new byte[64];
            for (int i = 0; i < stale.Length; i++)
            {
                stale[i] = 0xAA;
            }

            modem.SendBytes(stale);
            modem.SendByte(0xAA);

            using TcpClient client = new TcpClient();
            client.Connect(IPAddress.Loopback, port);
            client.ReceiveTimeout = 3000;
            WaitUntil(() => modem.IsConnected, 5000);
            Thread.Sleep(300);

            // Sent after the connection: this one must arrive, and only this.
            modem.SendByte(0x55);

            byte[] got = new byte[256];
            int total = 0;
            DateTime end = DateTime.UtcNow.AddSeconds(3);
            NetworkStream stream = client.GetStream();
            while (DateTime.UtcNow < end)
            {
                if (stream.DataAvailable)
                {
                    total += stream.Read(got, total, got.Length - total);
                    if (total > 0 && got[total - 1] == 0x55)
                    {
                        break;
                    }
                }
                else
                {
                    Thread.Sleep(20);
                }
            }

            int stalesSeen = 0;
            bool fresh = false;
            for (int i = 0; i < total; i++)
            {
                if (got[i] == 0xAA)
                {
                    stalesSeen++;
                }

                if (got[i] == 0x55)
                {
                    fresh = true;
                }
            }

            Assert.That(stalesSeen, Is.EqualTo(0), "bytes sent before the connection were delivered");
            Assert.That(fresh, Is.True, "the byte sent after the connection did not arrive");
            modem.Stop();
        }

        private static int FreePort()
        {
            TcpListener l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int p = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return p;
        }

        private static void WaitUntil(Func<bool> condition, int timeoutMs)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (!condition() && DateTime.UtcNow < end)
            {
                Thread.Sleep(20);
            }

            Assert.That(condition(), Is.True, "timed out");
        }
    }
}
