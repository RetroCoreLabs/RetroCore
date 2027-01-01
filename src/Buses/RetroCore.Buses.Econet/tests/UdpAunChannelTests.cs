//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Net.Sockets;
using System.Threading;
using NUnit.Framework;
using RetroCore.Buses.Econet.Aun;

namespace RetroCore.Buses.Econet.Tests
{
    /// <summary>
    /// The UDP channel on this computer: a datagram gets through, and a channel can be closed at any moment.
    /// </summary>
    [TestFixture]
    public sealed class UdpAunChannelTests
    {
        /// <summary>
        /// The bytes and the port of the sender arrive, on the thread that polls.
        /// </summary>
        /// <param name="length">
        /// The length of the datagram.
        /// </param>
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(8192)]
        public void ADatagram_Arrives_WithItsSender(int length)
        {
            using UdpAunChannel sender = new UdpAunChannel(0);
            using UdpAunChannel receiver = new UdpAunChannel(0);
            byte[] sent = new byte[length];
            for (int i = 0; i < length; i++) sent[i] = (byte)(i * 7);
            byte[]? received = null;
            int fromPort = 0;
            receiver.OnDatagram += (from, data) =>
            {
                received = data.ToArray();
                fromPort = from.Port;
            };

            sender.Send(new AunEndpoint("127.0.0.1", receiver.LocalPort), sent);
            Stopwatch time = Stopwatch.StartNew();
            while (received == null && time.ElapsedMilliseconds < 5000)
            {
                receiver.Poll();
                Thread.Sleep(1);
            }

            Assert.That(received, Is.EqualTo(sent));
            Assert.That(fromPort, Is.EqualTo(sender.LocalPort));
        }

        /// <summary>
        /// Closing a channel while its thread is between two receives, or in one, ends it without an error. An
        /// error on that thread would end the whole program.
        /// </summary>
        [Test]
        public void Closing_WhileDatagramsCome_EndsTheReceiveThread()
        {
            using UdpAunChannel sender = new UdpAunChannel(0);
            byte[] data = new byte[16];
            for (int round = 0; round < 300; round++)
            {
                UdpAunChannel receiver = new UdpAunChannel(0);
                AunEndpoint to = new AunEndpoint("127.0.0.1", receiver.LocalPort);
                for (int i = 0; i < round % 20; i++) sender.Send(to, data);
                Assert.DoesNotThrow(receiver.Dispose);
                Assert.Throws<ObjectDisposedException>(() => receiver.Send(to, data));
            }
        }

        /// <summary>
        /// A port that is taken gives an error at once.
        /// </summary>
        [Test]
        public void APortInUse_IsRefused()
        {
            using UdpAunChannel first = new UdpAunChannel(0);
            Assert.Throws<SocketException>(() => new UdpAunChannel(first.LocalPort).Dispose());
        }
    }
}
