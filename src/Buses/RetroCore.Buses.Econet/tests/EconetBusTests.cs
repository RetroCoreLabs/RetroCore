//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.Buses.Econet.Tests
{
    /// <summary>
    /// Tests for the frame-routed Econet bus: unicast routing by destination station,
    /// broadcast, sender exclusion, unknown-station drop, the controller bridge, and the
    /// passive sniffer.
    /// </summary>
    [TestFixture]
    public class EconetBusTests
    {
        /// <summary>A test station that records every frame the bus delivers and can transmit on demand.</summary>
        private sealed class TestStation : EconetDevice
        {
            public readonly List<byte[]> Received = new List<byte[]>();

            public TestStation(int stationNumber) : base(stationNumber)
            {
            }

            public void Send(byte[] frame) => SendFrame(frame);

            protected override void OnFrameReceived(ReadOnlySpan<byte> frame)
            {
                Received.Add(frame.ToArray());
            }
        }

        /// <summary>Build a frame header for dest/src stations (control + port + payload optional).</summary>
        private static byte[] Frame(int dest, int src, byte control = 0x80, byte port = EconetPort.FileServer, params byte[] payload)
        {
            byte[] frame = new byte[6 + payload.Length];
            frame[0] = (byte)dest; frame[1] = 0; frame[2] = (byte)src; frame[3] = 0;
            frame[4] = control; frame[5] = port;
            for (int i = 0; i < payload.Length; i++) frame[6 + i] = payload[i];
            return frame;
        }

        [Test]
        public void Unicast_DeliveredOnlyToDestination()
        {
            EconetBus bus = new EconetBus();
            TestStation a = new TestStation(1);
            TestStation b = new TestStation(2);
            TestStation c = new TestStation(3);
            bus.AddDevice(a); bus.AddDevice(b); bus.AddDevice(c);

            a.Send(Frame(dest: 2, src: 1));

            Assert.That(b.Received.Count, Is.EqualTo(1), "station 2 receives the frame");
            Assert.That(a.Received.Count, Is.EqualTo(0), "the sender never receives its own frame");
            Assert.That(c.Received.Count, Is.EqualTo(0), "an unaddressed station receives nothing");
            Assert.That(b.Received[0][2], Is.EqualTo((byte)1), "src station preserved in the delivered frame");
        }

        [Test]
        public void Broadcast_DeliveredToAllOtherStations()
        {
            EconetBus bus = new EconetBus();
            TestStation a = new TestStation(1);
            TestStation b = new TestStation(2);
            TestStation c = new TestStation(3);
            bus.AddDevice(a); bus.AddDevice(b); bus.AddDevice(c);

            a.Send(Frame(dest: EconetStation.Broadcast, src: 1));

            Assert.That(b.Received.Count, Is.EqualTo(1), "broadcast reaches station 2");
            Assert.That(c.Received.Count, Is.EqualTo(1), "broadcast reaches station 3");
            Assert.That(a.Received.Count, Is.EqualTo(0), "the broadcaster does not receive its own frame");
        }

        [Test]
        public void UnknownStation_FrameDropped()
        {
            EconetBus bus = new EconetBus();
            TestStation a = new TestStation(1);
            TestStation b = new TestStation(2);
            bus.AddDevice(a); bus.AddDevice(b);

            a.Send(Frame(dest: 99, src: 1));   // no station 99

            Assert.That(b.Received.Count, Is.EqualTo(0), "a frame to an absent station is dropped");
        }

        [Test]
        public void RemovedStation_NoLongerReceives()
        {
            EconetBus bus = new EconetBus();
            TestStation a = new TestStation(1);
            TestStation b = new TestStation(2);
            bus.AddDevice(a); bus.AddDevice(b);

            Assert.That(bus.RemoveDevice(b), Is.True);
            a.Send(Frame(dest: 2, src: 1));

            Assert.That(b.Received.Count, Is.EqualTo(0), "a detached station receives nothing");
        }

        [Test]
        public void Controller_BridgesHostFramesBothWays()
        {
            EconetBus bus = new EconetBus();
            EconetController host = new EconetController(1);
            TestStation peer = new TestStation(2);
            bus.AddDevice(host); bus.AddDevice(peer);

            // Bus → host: a frame addressed to the controller reaches OnFrameForHost.
            List<byte[]> hostInbox = new List<byte[]>();
            host.OnFrameForHost += f => hostInbox.Add(f.ToArray());
            peer.Send(Frame(dest: 1, src: 2));
            Assert.That(hostInbox.Count, Is.EqualTo(1), "controller forwards an inbound frame to the host");

            // Host → bus: the controller transmits onto the bus to the peer.
            host.Transmit(Frame(dest: 2, src: 1));
            Assert.That(peer.Received.Count, Is.EqualTo(1), "controller transmits the host's frame onto the bus");
        }

        [Test]
        public void Sniffer_DecodesFrameHeader()
        {
            EconetBus bus = new EconetBus();
            EconetBusSniffer sniffer = new EconetBusSniffer();
            bus.AttachMonitor(sniffer);

            TestStation a = new TestStation(10);
            TestStation b = new TestStation(20);
            bus.AddDevice(a); bus.AddDevice(b);

            int obsSrc = -1, obsDst = -1, obsCtrl = -1, obsPort = -1;
            sniffer.OnFrameObserved += (src, dst, ctrl, port, len) =>
            {
                obsSrc = src; obsDst = dst; obsCtrl = ctrl; obsPort = port;
            };

            a.Send(Frame(dest: 20, src: 10, control: 0x82, port: EconetPort.FileServer));

            Assert.That(obsSrc, Is.EqualTo(10));
            Assert.That(obsDst, Is.EqualTo(20));
            Assert.That(obsCtrl, Is.EqualTo(0x82));
            Assert.That(obsPort, Is.EqualTo(EconetPort.FileServer));
        }

        [Test]
        public void LowLevelHook_FiresPerRoutedFrame()
        {
            EconetBus bus = new EconetBus();
            TestStation a = new TestStation(1);
            TestStation b = new TestStation(2);
            bus.AddDevice(a); bus.AddDevice(b);

            int count = 0;
            bus.OnFrameRouted += (src, dst, frame) => count++;

            a.Send(Frame(dest: 2, src: 1));
            a.Send(Frame(dest: EconetStation.Broadcast, src: 1));

            Assert.That(count, Is.EqualTo(2), "the low-level hook fires once per routed frame");
        }
    }
}
