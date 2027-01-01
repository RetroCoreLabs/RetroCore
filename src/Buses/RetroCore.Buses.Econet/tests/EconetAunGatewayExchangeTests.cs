//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Buses.Econet.Aun;

namespace RetroCore.Buses.Econet.Tests
{
    /// <summary>
    /// The gateway between Econet frames and AUN messages when things go wrong or come out of order: rejections,
    /// wrong numbers, silence, two messages at once, broadcasts and immediate operations.
    /// </summary>
    /// <remarks>
    /// Sources: Acorn, "AUN Manager's Guide", "Technical information" (acknowledge and reject, 5 seconds, 8192 bytes,
    /// addresses); Acorn, "Econet Advanced User Guide" (the four frames, broadcast, immediate operations); J. G.
    /// Harston, "Econet over IP" (types and numbers of the messages).
    /// </remarks>
    [TestFixture]
    public class EconetAunGatewayExchangeTests
    {
        private const string FarHost = "192.168.140.2";
        private static readonly AunEndpoint Far = new AunEndpoint(FarHost, 32768);
        private static readonly AunEndpoint Other = new AunEndpoint("192.168.140.3", 32768);

        private static readonly byte[] Acknowledge = { 1, 0, 2, 0 };
        private static readonly byte[] MachineAcknowledge = { 2, 0, 1, 0 };
        private static readonly byte[] Scout = { 2, 0, 1, 0, 0x80, 0x99 };
        private static readonly byte[] Data = { 2, 0, 1, 0, 0xDE, 0xAD };

        private sealed class Machine : EconetDevice
        {
            public readonly List<byte[]> Received = new List<byte[]>();
            public Machine() : base(1) { }
            public void Send(params byte[] frame) => SendFrame(frame);
            protected override void OnFrameReceived(ReadOnlySpan<byte> frame) => Received.Add(frame.ToArray());
        }

        private sealed class Network : IAunDatagramChannel
        {
            public readonly List<(AunEndpoint To, byte[] Bytes)> Sent = new List<(AunEndpoint, byte[])>();
            public event AunDatagramReceived? OnDatagram;
            public void Send(AunEndpoint to, ReadOnlySpan<byte> datagram) => Sent.Add((to, datagram.ToArray()));
            public void Arrive(AunEndpoint from, AunPacketType type, byte port, byte control, uint number, params byte[] data)
            {
                byte[] bytes = new byte[AunPacket.HeaderSize + data.Length];
                AunPacket.Encode(bytes, type, port, control, number, data);
                OnDatagram?.Invoke(from, bytes);
            }
            public byte[] Last => Sent[^1].Bytes;
            public uint LastNumber => BitConverter.ToUInt32(Last, 4);
        }

        private sealed class HandClock : TimeProvider
        {
            private long _milliseconds;
            public override long TimestampFrequency => 1000;
            public override long GetTimestamp() => _milliseconds;
            public void Pass(long milliseconds) => _milliseconds += milliseconds;
        }

        private Machine _machine = null!;
        private Network _network = null!;
        private HandClock _clock = null!;
        private EconetAunGateway _gateway = null!;

        [SetUp]
        public void SetUp()
        {
            EconetBus bus = new EconetBus();
            _machine = new Machine();
            bus.AddDevice(_machine);
            _network = new Network();
            _clock = new HandClock();
            _gateway = new EconetAunGateway(bus, _network, 1) { Clock = _clock };
            _gateway.MapStation(2, Far);
            _gateway.MapStation(3, Other);
        }

        private void Pass(long milliseconds)
        {
            _clock.Pass(milliseconds);
            _gateway.ServiceTimeouts();
        }

        // ── The machine sends ────────────────────────────────────────────────

        /// <summary>
        /// A rejection gives the machine no final acknowledge: its message was not taken.
        /// </summary>
        [Test]
        public void Rejection_GivesNoFinalAcknowledge()
        {
            _machine.Send(Scout);
            _machine.Send(Data);
            _network.Arrive(Far, AunPacketType.Nak, 0x99, 0x80, _network.LastNumber);
            _network.Arrive(Far, AunPacketType.Ack, 0x99, 0x80, _network.LastNumber);
            Assert.That(_machine.Received.Count, Is.EqualTo(1), "only the scout acknowledge");
        }

        /// <summary>
        /// Only the acknowledgement with the number of the message, from its station, counts.
        /// </summary>
        [Test]
        public void Acknowledge_OfAnotherMessage_DoesNotCount()
        {
            _machine.Send(Scout);
            _machine.Send(Data);
            uint number = _network.LastNumber;
            _network.Arrive(Far, AunPacketType.Ack, 0x99, 0x80, number - 4);
            _network.Arrive(Other, AunPacketType.Ack, 0x99, 0x80, number);
            Assert.That(_machine.Received.Count, Is.EqualTo(1));
            _network.Arrive(Far, AunPacketType.Ack, 0x99, 0x80, number);
            Assert.That(_machine.Received.Count, Is.EqualTo(2));
            Assert.That(_machine.Received[1], Is.EqualTo(Acknowledge));
        }

        /// <summary>
        /// The number goes up by four with every exchange; an answer is waited for 5 seconds.
        /// </summary>
        [Test]
        public void Answer_IsWaitedForFiveSeconds()
        {
            _machine.Send(Scout);
            _machine.Send(Data);
            uint first = _network.LastNumber;
            Pass(4999);
            _network.Arrive(Far, AunPacketType.Ack, 0x99, 0x80, first);
            Assert.That(_machine.Received.Count, Is.EqualTo(2), "just in time");

            _machine.Send(Scout);
            _machine.Send(Data);
            Assert.That(_network.LastNumber, Is.EqualTo(first + 4));
            Pass(5000);
            _network.Arrive(Far, AunPacketType.Ack, 0x99, 0x80, first + 4);
            Assert.That(_machine.Received.Count, Is.EqualTo(3), "too late");
        }

        /// <summary>
        /// The machine tries again with the same scout: it is acknowledged again and not sent as data.
        /// </summary>
        [Test]
        public void ScoutAgain_IsANewTry()
        {
            _machine.Send(Scout);
            Pass(200);
            _machine.Send(Scout);
            Assert.That(_network.Sent.Count, Is.EqualTo(0));
            Assert.That(_machine.Received.Count, Is.EqualTo(2));
            _machine.Send(Data);
            Assert.That(_network.Sent.Count, Is.EqualTo(1));
        }

        /// <summary>
        /// A station without an address, and another net, are not there: no scout acknowledge.
        /// </summary>
        [Test]
        public void UnknownStation_IsNotListening()
        {
            _machine.Send(9, 0, 1, 0, 0x80, 0x99);
            _machine.Send(2, 7, 1, 0, 0x80, 0x99);
            Assert.That(_machine.Received.Count, Is.EqualTo(0));
        }

        /// <summary>
        /// 8192 bytes are the most AUN takes.
        /// </summary>
        [TestCase(8192, 1)]
        [TestCase(8193, 0)]
        public void MostData(int length, int sent)
        {
            byte[] frame = new byte[4 + length];
            MachineAcknowledge.CopyTo(frame, 0);
            _machine.Send(Scout);
            _machine.Send(frame);
            Assert.That(_network.Sent.Count, Is.EqualTo(sent));
        }

        // ── The machine receives ─────────────────────────────────────────────

        /// <summary>
        /// The machine does not answer the scout, or not the data: the sender gets a rejection.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void MachineSilent_SenderIsRejected(bool isScoutAnswered)
        {
            _network.Arrive(Far, AunPacketType.Unicast, 0x99, 0x80, 77, 1, 2, 3);
            if (isScoutAnswered) _machine.Send(MachineAcknowledge);
            Pass(400);
            Assert.That(_network.Sent.Count, Is.EqualTo(0));
            Pass(4500);
            Assert.That(_network.Sent.Count, Is.EqualTo(1));
            Assert.That(_network.Last, Is.EqualTo(new byte[] { 4, 0x99, 0x00, 0, 77, 0, 0, 0 }));
        }

        /// <summary>
        /// A scout that got lost is given again, and the data only once.
        /// </summary>
        [Test]
        public void Scout_IsGivenAgain()
        {
            _network.Arrive(Far, AunPacketType.Unicast, 0x99, 0x80, 77, 1);
            Pass(150);
            Assert.That(_machine.Received.Count, Is.EqualTo(2));
            Assert.That(_machine.Received[1], Is.EqualTo(new byte[] { 1, 0, 2, 0, 0x80, 0x99 }));
            _machine.Send(MachineAcknowledge);
            Pass(150);
            Assert.That(_machine.Received.Count, Is.EqualTo(3));
            Assert.That(_machine.Received[2], Is.EqualTo(new byte[] { 1, 0, 2, 0, 1 }));
        }

        /// <summary>
        /// Messages from two stations go to the machine one after the other.
        /// </summary>
        [Test]
        public void SecondMessage_WaitsForTheFirst()
        {
            _network.Arrive(Far, AunPacketType.Unicast, 0x99, 0x80, 8, 1);
            _network.Arrive(Other, AunPacketType.Unicast, 0x98, 0x80, 8, 2);
            Assert.That(_machine.Received.Count, Is.EqualTo(1));
            _machine.Send(MachineAcknowledge);
            _machine.Send(MachineAcknowledge);
            Assert.That(_network.Sent[0].To, Is.EqualTo(Far));
            Pass(20);
            Assert.That(_machine.Received[2], Is.EqualTo(new byte[] { 1, 0, 3, 0, 0x80, 0x98 }));
            _machine.Send(3, 0, 1, 0);
            Assert.That(_machine.Received[3], Is.EqualTo(new byte[] { 1, 0, 3, 0, 2 }));
            _machine.Send(3, 0, 1, 0);
            Assert.That(_network.Sent[1].To, Is.EqualTo(Other));
        }

        /// <summary>
        /// The same number again before the answer is the same message, not a second one.
        /// </summary>
        [Test]
        public void SameNumberAgain_IsTheSameMessage()
        {
            _network.Arrive(Far, AunPacketType.Unicast, 0x99, 0x80, 8, 1);
            _network.Arrive(Far, AunPacketType.Unicast, 0x99, 0x80, 8, 1);
            _machine.Send(MachineAcknowledge);
            _machine.Send(MachineAcknowledge);
            Pass(20);
            Assert.That(_machine.Received.Count, Is.EqualTo(2));
            Assert.That(_network.Sent.Count, Is.EqualTo(1));
        }

        /// <summary>
        /// More messages than the gateway keeps are rejected, so that their senders know.
        /// </summary>
        [Test]
        public void TooManyMessages_AreRejected()
        {
            for (uint i = 0; i < 5; i++) _network.Arrive(Far, AunPacketType.Unicast, 0x99, 0x80, 4 * i, 1);
            Assert.That(_network.Sent.Count, Is.EqualTo(1));
            Assert.That(_network.Last[0], Is.EqualTo((byte)AunPacketType.Nak));
            Assert.That(_network.LastNumber, Is.EqualTo(16u));
        }

        /// <summary>
        /// Both ends send at the same moment: the one that comes while the machine waits for the same station is
        /// rejected, and the machine's own message goes on.
        /// </summary>
        [Test]
        public void CrossedMessages()
        {
            _machine.Send(Scout);
            _machine.Send(Data);
            uint number = _network.LastNumber;
            _network.Arrive(Far, AunPacketType.Unicast, 0x99, 0x80, 1000, 1);
            Assert.That(_network.Last[0], Is.EqualTo((byte)AunPacketType.Nak));
            Assert.That(_network.LastNumber, Is.EqualTo(1000u));
            _network.Arrive(Far, AunPacketType.Ack, 0x99, 0x80, number);
            Assert.That(_machine.Received[^1], Is.EqualTo(Acknowledge));
        }

        /// <summary>
        /// The machine begins to send in place of answering a scout: its message goes first, the other one after.
        /// </summary>
        [Test]
        public void MachineSendsFirst_MessageWaits()
        {
            _network.Arrive(Other, AunPacketType.Unicast, 0x98, 0x80, 8, 1);
            _machine.Send(Scout);
            _machine.Send(Data);
            _network.Arrive(Far, AunPacketType.Ack, 0x99, 0x80, _network.LastNumber);
            Pass(20);
            Assert.That(_machine.Received[^1], Is.EqualTo(new byte[] { 1, 0, 3, 0, 0x80, 0x98 }));
        }

        /// <summary>
        /// A sender without a station number is not passed on.
        /// </summary>
        [Test]
        public void UnknownSender_IsIgnored()
        {
            _network.Arrive(new AunEndpoint("10.0.0.9", 32768), AunPacketType.Unicast, 0x99, 0x80, 8, 1);
            Assert.That(_machine.Received.Count, Is.EqualTo(0));
        }

        // ── Broadcast ────────────────────────────────────────────────────────

        /// <summary>
        /// One frame without acknowledge; one type 1 message to each known station.
        /// </summary>
        [Test]
        public void Broadcast_Out()
        {
            _machine.Send(255, 255, 1, 0, 0x80, 0x9C, 1, 2, 3, 4, 5, 6, 7, 8);
            Assert.That(_machine.Received.Count, Is.EqualTo(0));
            Assert.That(_network.Sent.Count, Is.EqualTo(2));
            Assert.That(_network.Last, Is.EqualTo(new byte[] { 1, 0x9C, 0, 0, 4, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 }));
        }

        /// <summary>
        /// With a subnet it goes to the whole IP network, and not a second time to a station there.
        /// </summary>
        [Test]
        public void Broadcast_OutToASubnet()
        {
            _gateway.SetSubnet("192.168.140.0", 32768);
            _gateway.MapStation(4, new AunEndpoint("10.0.0.4", 32768));
            _machine.Send(255, 255, 1, 0, 0x80, 0x9C, 1, 2, 3, 4, 5, 6, 7, 8);
            Assert.That(_network.Sent.Count, Is.EqualTo(2));
            Assert.That(_network.Sent[0].To, Is.EqualTo(new AunEndpoint("255.255.255.255", 32768)));
            Assert.That(_network.Sent[1].To.Host, Is.EqualTo("10.0.0.4"));
        }

        /// <summary>
        /// From the network: one frame to 255 of net 255, no answer. An own one that comes back is dropped.
        /// </summary>
        [Test]
        public void Broadcast_In()
        {
            _gateway.SetSubnet("192.168.140", 32768);
            _network.Arrive(new AunEndpoint("192.168.140.1", 32768), AunPacketType.Broadcast, 0x9C, 0x80, 4, 9);
            Assert.That(_machine.Received.Count, Is.EqualTo(0), "its own");
            _network.Arrive(Far, AunPacketType.Broadcast, 0x9C, 0x80, 4, 1, 2, 3, 4, 5, 6, 7, 8);
            Assert.That(_machine.Received[0], Is.EqualTo(new byte[] { 255, 255, 2, 0, 0x80, 0x9C, 1, 2, 3, 4, 5, 6, 7, 8 }));
            Pass(6000);
            Assert.That(_network.Sent.Count, Is.EqualTo(0));
        }

        // ── Immediate operations ─────────────────────────────────────────────

        /// <summary>
        /// Poke has all four frames: the 8 address bytes of its scout go in front of the data.
        /// </summary>
        [Test]
        public void Poke_Out()
        {
            _machine.Send(2, 0, 1, 0, 0x82, 0, 1, 2, 3, 4, 5, 6, 7, 8);
            Assert.That(_machine.Received[0], Is.EqualTo(Acknowledge));
            _machine.Send(Data);
            Assert.That(_network.Last, Is.EqualTo(new byte[] { 2, 0, 2, 0, 4, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8, 0xDE, 0xAD }));
        }

        /// <summary>
        /// The same from the network: 8 bytes in the scout of poke, 4 in those of the calls.
        /// </summary>
        [TestCase(0x82, 8)]
        [TestCase(0x83, 4)]
        [TestCase(0x85, 4)]
        public void FourWayOperation_In(int control, int inScout)
        {
            _network.Arrive(Far, AunPacketType.Unicast, 0, (byte)control, 8, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10);
            Assert.That(_machine.Received[0].Length, Is.EqualTo(6 + inScout));
            Assert.That(_machine.Received[0][^1], Is.EqualTo((byte)inScout));
            _machine.Send(MachineAcknowledge);
            Assert.That(_machine.Received[1].Length, Is.EqualTo(4 + 10 - inScout));
            Assert.That(_machine.Received[1][4], Is.EqualTo((byte)(inScout + 1)));
        }

        /// <summary>
        /// An immediate operation is answered by a type 6 message with its number and by nothing else.
        /// </summary>
        [Test]
        public void Immediate_NeedsTheRightReply()
        {
            _machine.Send(2, 0, 1, 0, 0x88, 0, 0, 0, 0, 0);
            uint number = _network.LastNumber;
            _network.Arrive(Far, AunPacketType.Ack, 0, 0x88, number);
            _network.Arrive(Far, AunPacketType.ImmediateReply, 0, 0x88, number + 4, 1);
            Assert.That(_machine.Received.Count, Is.EqualTo(0));
            _network.Arrive(Far, AunPacketType.ImmediateReply, 0, 0x88, number, 5, 0, 0x20, 3);
            Assert.That(_machine.Received[0], Is.EqualTo(new byte[] { 1, 0, 2, 0, 5, 0, 0x20, 3 }));
        }

        // ── The rest ─────────────────────────────────────────────────────────

        /// <summary>
        /// The observer sees each message, where the gateway stood, and FFFFh for data bytes that are not there.
        /// </summary>
        [Test]
        public void Observer_SeesEveryMessage()
        {
            List<string> seen = new List<string>();
            _gateway.OnAunSend += (type, port, control, length, stage, first, second) =>
                seen.Add($"{type} {port:X2} {control:X2} {length} {stage} {first:X} {second:X}");
            _machine.Send(Scout);
            _machine.Send(Data);
            _network.Arrive(Far, AunPacketType.Ack, 0x99, 0x80, 4);
            _network.Arrive(Far, AunPacketType.Unicast, 0x90, 0x81, 8, 1);
            _machine.Send(MachineAcknowledge);
            _machine.Send(MachineAcknowledge);
            Assert.That(seen, Is.EqualTo(new[] { "Unicast 99 80 2 2 DE AD", "Ack 90 81 0 5 FFFF FFFF" }));
        }

        /// <summary>
        /// A subnet must be an address; blank switches it off.
        /// </summary>
        [Test]
        public void Subnet_Text()
        {
            Assert.Throws<ArgumentException>(() => _gateway.SetSubnet("192.168", 32768));
            Assert.Throws<ArgumentException>(() => _gateway.SetSubnet("192.168.300.0", 32768));
            Assert.Throws<ArgumentException>(() => _gateway.SetSubnet("a.b.c.d", 32768));
            Assert.Throws<ArgumentOutOfRangeException>(() => _gateway.SetSubnet("192.168.140.0", 0));
            _gateway.SetSubnet("192.168.140.0", 32768);
            _machine.Send(9, 0, 1, 0, 0x80, 0x99);
            Assert.That(_machine.Received.Count, Is.EqualTo(1));
            _gateway.SetSubnet(" ", 32768);
            _gateway.Reset();
            _machine.Send(9, 0, 1, 0, 0x80, 0x99);
            Assert.That(_machine.Received.Count, Is.EqualTo(1));
        }
    }
}
