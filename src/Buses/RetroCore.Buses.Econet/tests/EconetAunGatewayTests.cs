//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Buses.Econet.Aun;
using NUnit.Framework;

namespace RetroCore.Buses.Econet.Tests
{
    /// <summary>
    /// Tests the AUN gateway. In AUN mode the gateway bridges the Econet four-way handshake to
    /// the collapsed AUN exchange (one DATA + one ACK), synthesising the scout / scout-ack /
    /// data-ack halves locally — exercised here by standing in for the ROM with a
    /// <see cref="TestStation"/> that emits the scout / data / ack frames a real ROM would. The
    /// BeebEm-raw path is verified separately to send frames verbatim.
    /// </summary>
    [TestFixture]
    public class EconetAunGatewayTests
    {
        /// <summary>A bus station that records delivered frames and can transmit.</summary>
        private sealed class TestStation : EconetDevice
        {
            public readonly List<byte[]> Received = new List<byte[]>();
            public TestStation(int stationNumber) : base(stationNumber) { }
            public void Send(byte[] frame) => SendFrame(frame);
            protected override void OnFrameReceived(ReadOnlySpan<byte> frame) => Received.Add(frame.ToArray());
        }

        /// <summary>An in-memory datagram fabric standing in for the UDP network.</summary>
        private sealed class FakeFabric
        {
            private readonly Dictionary<AunEndpoint, FakeChannel> _channels = new Dictionary<AunEndpoint, FakeChannel>();

            /// <summary>The bytes of the most recent datagram put on the wire (for asserting the wire format).</summary>
            public byte[]? LastDatagram { get; private set; }

            /// <summary>The destination endpoint of the most recent datagram (for asserting address resolution).</summary>
            public AunEndpoint LastTo { get; private set; }

            public void Register(AunEndpoint at, FakeChannel channel) => _channels[at] = channel;
            public void Deliver(AunEndpoint to, AunEndpoint from, byte[] data)
            {
                LastDatagram = data;
                LastTo = to;
                if (_channels.TryGetValue(to, out FakeChannel? channel)) channel.Fire(from, data);
            }
        }

        private sealed class FakeChannel : IAunDatagramChannel
        {
            private readonly AunEndpoint _self;
            private readonly FakeFabric _fabric;
            public FakeChannel(AunEndpoint self, FakeFabric fabric) { _self = self; _fabric = fabric; }
            public event AunDatagramReceived? OnDatagram;
            public void Send(AunEndpoint to, ReadOnlySpan<byte> datagram) => _fabric.Deliver(to, _self, datagram.ToArray());
            public void Fire(AunEndpoint from, byte[] data) => OnDatagram?.Invoke(from, data);
        }

        private static uint ReadSeq(byte[] datagram)
            => (uint)(datagram[4] | (datagram[5] << 8) | (datagram[6] << 16) | (datagram[7] << 24));

        [Test]
        public void AunFourWay_Outbound_ScoutAckedLocally_DataSentAsAun_FinalAckOnRemoteAck()
        {
            FakeFabric fabric = new FakeFabric();
            AunEndpoint epA = new AunEndpoint("a", 32768);
            AunEndpoint epB = new AunEndpoint("b", 32768);
            FakeChannel chA = new FakeChannel(epA, fabric); fabric.Register(epA, chA);

            EconetBus bus = new EconetBus();
            TestStation rom = new TestStation(1);
            bus.AddDevice(rom);
            EconetAunGateway gw = new EconetAunGateway(bus, chA, localStation: 1, EconetWireFormat.Aun);
            gw.MapStation(2, epB);

            // 1) ROM transmits the scout to station 2. The AUN peer never sees a scout, so the
            //    gateway answers it locally → the ROM receives the 4-byte scout-ack [1,0,2,0].
            rom.Send(new byte[] { 2, 0, 1, 0, 0x80, 0x99 });
            Assert.That(rom.Received.Count, Is.EqualTo(1));
            Assert.That(rom.Received[0], Is.EqualTo(new byte[] { 1, 0, 2, 0 }));
            Assert.That(fabric.LastDatagram, Is.Null, "the scout is not sent over AUN");

            // 2) ROM transmits the data frame → exactly one AUN DATA packet on the wire.
            rom.Send(new byte[] { 2, 0, 1, 0, 0xDE, 0xAD });
            Assert.That(fabric.LastDatagram, Is.Not.Null);
            byte[] dg = fabric.LastDatagram!;
            Assert.That(dg[0], Is.EqualTo((byte)AunPacketType.Unicast));
            Assert.That(dg[1], Is.EqualTo((byte)0x99), "AUN port");
            Assert.That(dg[2], Is.EqualTo((byte)0x00), "ctrl high bit stripped on the AUN wire");
            Assert.That(new byte[] { dg[8], dg[9] }, Is.EqualTo(new byte[] { 0xDE, 0xAD }), "the data payload");
            Assert.That(rom.Received.Count, Is.EqualTo(1), "no final ack to the ROM until the remote acknowledges");

            // 3) The remote AUN ACK arrives → the gateway releases the ROM's final data-ack.
            byte[] ack = new byte[AunPacket.HeaderSize];
            AunPacket.Encode(ack, AunPacketType.Ack, 0x99, 0x80, 4, ReadOnlySpan<byte>.Empty);
            chA.Fire(epB, ack);
            Assert.That(rom.Received.Count, Is.EqualTo(2));
            Assert.That(rom.Received[1], Is.EqualTo(new byte[] { 1, 0, 2, 0 }), "final data-ack to the ROM");
        }

        [Test]
        public void AunFourWay_Inbound_ScoutThenDataInjected_RomAcksTriggerAunAck()
        {
            FakeFabric fabric = new FakeFabric();
            AunEndpoint epA = new AunEndpoint("a", 32768);
            AunEndpoint epB = new AunEndpoint("b", 32768);
            FakeChannel chA = new FakeChannel(epA, fabric); fabric.Register(epA, chA);

            EconetBus bus = new EconetBus();
            TestStation rom = new TestStation(1);
            bus.AddDevice(rom);
            EconetAunGateway gw = new EconetAunGateway(bus, chA, localStation: 1, EconetWireFormat.Aun);
            gw.MapStation(2, epB);

            // 1) A remote AUN DATA arrives (port 0x90, ctrl 0x80, seq 8, payload 11 22). The gateway
            //    presents the scout to the ROM: [1,0,2,0,0x80,0x90] (ctrl high bit restored).
            byte[] data = new byte[AunPacket.HeaderSize + 2];
            AunPacket.Encode(data, AunPacketType.Unicast, 0x90, 0x80, 8, new byte[] { 0x11, 0x22 });
            chA.Fire(epB, data);
            Assert.That(rom.Received.Count, Is.EqualTo(1));
            Assert.That(rom.Received[0], Is.EqualTo(new byte[] { 1, 0, 2, 0, 0x80, 0x90 }), "scout to the ROM");

            // 2) ROM scout-acks → the gateway hands it the data frame.
            rom.Send(new byte[] { 2, 0, 1, 0 });
            Assert.That(rom.Received.Count, Is.EqualTo(2));
            Assert.That(rom.Received[1], Is.EqualTo(new byte[] { 1, 0, 2, 0, 0x11, 0x22 }), "data to the ROM");

            // 3) ROM data-acks → the gateway sends one AUN ACK to the remote, echoing the sequence.
            rom.Send(new byte[] { 2, 0, 1, 0 });
            Assert.That(fabric.LastDatagram, Is.Not.Null);
            byte[] dg = fabric.LastDatagram!;
            Assert.That(dg[0], Is.EqualTo((byte)AunPacketType.Ack));
            Assert.That(ReadSeq(dg), Is.EqualTo(8u), "the ACK echoes the inbound DATA sequence");
        }

        [Test]
        public void AunImmediate_Outbound_SentAsImm_ReplyInjectedToRom()
        {
            FakeFabric fabric = new FakeFabric();
            AunEndpoint epA = new AunEndpoint("a", 32768);
            AunEndpoint epB = new AunEndpoint("b", 32768);
            FakeChannel chA = new FakeChannel(epA, fabric); fabric.Register(epA, chA);

            EconetBus bus = new EconetBus();
            TestStation rom = new TestStation(1);
            bus.AddDevice(rom);
            EconetAunGateway gw = new EconetAunGateway(bus, chA, localStation: 1, EconetWireFormat.Aun);
            gw.MapStation(2, epB);

            // ROM transmits an immediate op (port 0, control 0x88 → masked 0x08, outside 0x02-0x05),
            // with one arg byte. The gateway sends it as one AUN IMM — no four-way, no local ack.
            rom.Send(new byte[] { 2, 0, 1, 0, 0x88, 0x00, 0xAA });
            Assert.That(rom.Received.Count, Is.EqualTo(0), "an immediate gets no synthesised scout-ack");
            byte[] dg = fabric.LastDatagram!;
            Assert.That(dg[0], Is.EqualTo((byte)AunPacketType.Immediate));
            Assert.That(dg[1], Is.EqualTo((byte)0x00), "immediate port is 0");
            Assert.That(dg[2], Is.EqualTo((byte)0x08), "ctrl 0x88 stripped to 0x08 on the AUN wire");
            Assert.That(dg[8], Is.EqualTo((byte)0xAA), "the immediate arg");

            // The remote replies with an AUN IMMREP → the gateway hands the reply to the ROM.
            byte[] rep = new byte[AunPacket.HeaderSize + 2];
            AunPacket.Encode(rep, AunPacketType.ImmediateReply, 0x00, 0x88, 4, new byte[] { 0x12, 0x34 });
            chA.Fire(epB, rep);
            Assert.That(rom.Received.Count, Is.EqualTo(1));
            Assert.That(rom.Received[0], Is.EqualTo(new byte[] { 1, 0, 2, 0, 0x12, 0x34 }), "immediate reply to the ROM");
        }

        [Test]
        public void AunImmediate_Inbound_PresentedToRom_ReplySentAsImmRep()
        {
            FakeFabric fabric = new FakeFabric();
            AunEndpoint epA = new AunEndpoint("a", 32768);
            AunEndpoint epB = new AunEndpoint("b", 32768);
            FakeChannel chA = new FakeChannel(epA, fabric); fabric.Register(epA, chA);

            EconetBus bus = new EconetBus();
            TestStation rom = new TestStation(1);
            bus.AddDevice(rom);
            EconetAunGateway gw = new EconetAunGateway(bus, chA, localStation: 1, EconetWireFormat.Aun);
            gw.MapStation(2, epB);

            // A remote immediate arrives → presented to the ROM as one 6-byte-header frame (ctrl restored).
            byte[] imm = new byte[AunPacket.HeaderSize + 1];
            AunPacket.Encode(imm, AunPacketType.Immediate, 0x00, 0x88, 9, new byte[] { 0x05 });
            chA.Fire(epB, imm);
            Assert.That(rom.Received.Count, Is.EqualTo(1));
            Assert.That(rom.Received[0], Is.EqualTo(new byte[] { 1, 0, 2, 0, 0x88, 0x00, 0x05 }), "immediate to the ROM");

            // ROM replies (a 4-byte-header frame + result) → one AUN IMMREP echoing the sequence.
            rom.Send(new byte[] { 2, 0, 1, 0, 0x99, 0x88 });
            byte[] dg = fabric.LastDatagram!;
            Assert.That(dg[0], Is.EqualTo((byte)AunPacketType.ImmediateReply));
            Assert.That(ReadSeq(dg), Is.EqualTo(9u), "the IMMREP echoes the IMM sequence");
            Assert.That(new byte[] { dg[8], dg[9] }, Is.EqualTo(new byte[] { 0x99, 0x88 }), "the reply result");
        }

        [Test]
        public void Subnet_ResolvesUnmappedStation_BothDirections()
        {
            FakeFabric fabric = new FakeFabric();
            AunEndpoint epA = new AunEndpoint("a", 32768);
            FakeChannel chA = new FakeChannel(epA, fabric); fabric.Register(epA, chA);

            EconetBus bus = new EconetBus();
            TestStation rom = new TestStation(5);
            bus.AddDevice(rom);
            EconetAunGateway gw = new EconetAunGateway(bus, chA, localStation: 5, EconetWireFormat.Aun);
            gw.SetSubnet("192.168.140.0", 32768);   // no explicit peers — station N maps to 192.168.140.N

            // Outbound to (unmapped) station 254: scout then data → the AUN DATA goes to 192.168.140.254.
            rom.Send(new byte[] { 254, 0, 5, 0, 0x80, 0x99 });   // scout (auto-acked locally)
            rom.Send(new byte[] { 254, 0, 5, 0, 0xDE });         // data
            Assert.That(fabric.LastTo, Is.EqualTo(new AunEndpoint("192.168.140.254", 32768)),
                "an unmapped station resolves to <subnet>.<station>");

            // Complete the outbound transaction (remote ACK) so the gateway returns to Idle.
            byte[] ack = new byte[AunPacket.HeaderSize];
            AunPacket.Encode(ack, AunPacketType.Ack, 0x99, 0x80, 4, ReadOnlySpan<byte>.Empty);
            chA.Fire(new AunEndpoint("192.168.140.254", 32768), ack);

            // Inbound from 192.168.140.254 → recognised as station 254 (its last octet).
            byte[] data = new byte[AunPacket.HeaderSize + 1];
            AunPacket.Encode(data, AunPacketType.Unicast, 0x99, 0x80, 8, new byte[] { 0x11 });
            chA.Fire(new AunEndpoint("192.168.140.254", 32768), data);
            Assert.That(rom.Received[rom.Received.Count - 1], Is.EqualTo(new byte[] { 5, 0, 254, 0, 0x80, 0x99 }),
                "a subnet source IP resolves back to its station number");
        }

        [Test]
        public void BeebEmRawMode_SendsFrameVerbatim_AndCrosses()
        {
            FakeFabric fabric = new FakeFabric();
            AunEndpoint epA = new AunEndpoint("a", 1);
            AunEndpoint epB = new AunEndpoint("b", 1);
            FakeChannel chA = new FakeChannel(epA, fabric); fabric.Register(epA, chA);
            FakeChannel chB = new FakeChannel(epB, fabric); fabric.Register(epB, chB);

            // Both gateways in BeebEm raw mode — the easiest way to talk to a BeebEm peer.
            EconetBus busA = new EconetBus(); TestStation a = new TestStation(1); busA.AddDevice(a);
            EconetAunGateway gwA = new EconetAunGateway(busA, chA, 1, EconetWireFormat.BeebEmRaw); gwA.MapStation(2, epB);
            EconetBus busB = new EconetBus(); TestStation b = new TestStation(2); busB.AddDevice(b);
            EconetAunGateway gwB = new EconetAunGateway(busB, chB, 2, EconetWireFormat.BeebEmRaw); gwB.MapStation(1, epA);

            byte[] frame = { 2, 0, 1, 0, 0x80, 0x99, 0xDE, 0xAD };
            a.Send(frame);

            // The datagram on the wire is the raw Econet frame verbatim — NO 8-byte AUN header.
            Assert.That(fabric.LastDatagram, Is.EqualTo(frame), "BeebEm raw mode puts the Econet frame on the wire verbatim");
            // And it arrives on station B's bus intact.
            Assert.That(b.Received.Count, Is.EqualTo(1));
            Assert.That(b.Received[0], Is.EqualTo(frame), "the raw frame crosses + injects unchanged");
        }
    }
}
