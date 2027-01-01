//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.Econet.Aun;
using NUnit.Framework;

namespace RetroCore.Buses.Econet.Tests
{
    /// <summary>
    /// The gateway between an Econet cable and a network that carries Econet in datagrams: the exchange of
    /// frames in both directions, immediate operations, broadcasts, numbers and exchanges that stop halfway.
    /// </summary>
    /// <remarks>
    /// Sources: Acorn, "The Econet Advanced User Guide", "Frames and the four-way handshake" (scout,
    /// acknowledgement, data, acknowledgement, and the bytes of each) and "Immediate operations"; Acorn,
    /// RISC OS Programmer's Reference Manual, "AUN", "Transmission strategy" (one datagram with data, one
    /// acknowledgement); BeebWiki, "Econet packet" (which frames follow each immediate operation) and
    /// "Econet over IP" (the eight bytes in front of the data, types 1 to 6, a number that goes up by 4 and
    /// is quoted back).
    /// </remarks>
    [TestFixture]
    public class AunGatewayExchangeTests
    {
        private const int Broadcast = 1;
        private const int Data = 2;
        private const int Acknowledge = 3;
        private const int Immediate = 5;
        private const int ImmediateReply = 6;
        private const byte Port = AunGatewayBench.Port;

        private static readonly byte[] AcknowledgeFromTwo = { 1, 0, 2, 0 };

        private AunGatewayBench _bench = null!;

        /// <summary>
        /// A new cable and network.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _bench = new AunGatewayBench();
        }

        private static byte[] Pattern(int length)
        {
            byte[] data = new byte[length];
            for (int i = 0; i < length; i++)
            {
                data[i] = (byte)((i * 7) + 0x80);
            }

            return data;
        }

        private static byte[] Join(byte[] first, byte[] second)
        {
            byte[] all = new byte[first.Length + second.Length];
            first.CopyTo(all, 0);
            second.CopyTo(all, first.Length);
            return all;
        }

        /// <summary>
        /// The computer sends scout and data to station 2.
        /// </summary>
        private void SendToTwo(byte control, byte[] data)
        {
            _bench.Send(2, 0, 1, 0, control, Port);
            _bench.Send(Join(new byte[] { 2, 0, 1, 0 }, data));
        }

        /// <summary>
        /// From the cable to the network, for data of many lengths: the scout is acknowledged and sends nothing, the
        /// data goes out once, the last acknowledgement waits for the other side.
        /// </summary>
        [Test]
        public void Outbound_FourFrames([Values(0, 1, 2, 3, 255, 256, 1024, 5000)] int length, [Values(0x80, 0x81, 0xFF)] int control)
        {
            byte[] data = Pattern(length);
            _bench.Send(2, 0, 1, 0, (byte)control, Port);
            Assert.That(_bench.Frames.Count, Is.EqualTo(1), "acknowledgement of the scout");
            Assert.That(_bench.Frames[0], Is.EqualTo(AcknowledgeFromTwo));
            Assert.That(_bench.Datagrams.Count, Is.EqualTo(0), "the scout stays on the cable");
            _bench.Send(Join(new byte[] { 2, 0, 1, 0 }, data));
            Assert.That(_bench.Datagrams.Count, Is.EqualTo(1), "one datagram");
            Assert.That(_bench.Targets[0], Is.EqualTo(AunGatewayBench.Two));
            uint number = AunGatewayBench.Number(_bench.Datagrams[0]);
            Assert.That(_bench.Datagrams[0], Is.EqualTo(AunGatewayBench.Datagram(Data, Port, control, number, data)));
            Assert.That(_bench.Frames.Count, Is.EqualTo(1), "no acknowledgement of the data yet");
            _bench.Arrive(AunGatewayBench.Two, AunGatewayBench.Datagram(Acknowledge, Port, control, number));
            Assert.That(_bench.Frames.Count, Is.EqualTo(2), "acknowledgement of the data");
            Assert.That(_bench.Frames[1], Is.EqualTo(AcknowledgeFromTwo));
            _bench.Arrive(AunGatewayBench.Two, AunGatewayBench.Datagram(Acknowledge, Port, control, number));
            Assert.That(_bench.Frames.Count, Is.EqualTo(2), "a second acknowledgement does nothing");
        }

        /// <summary>
        /// From the network to the cable: the scout with bit 7 of the control byte set, after its acknowledgement the
        /// data, after the next one the acknowledgement for the sender with the number of its datagram.
        /// </summary>
        [Test]
        public void Inbound_FourFrames([Values(0, 1, 2, 3, 255, 256, 1024, 5000)] int length, [Values(0x80, 0x81, 0xFF)] int control)
        {
            byte[] data = Pattern(length);
            const uint number = 0x89ABCDEC;
            _bench.Arrive(AunGatewayBench.Two, AunGatewayBench.Datagram(Data, Port, control, number, data));
            Assert.That(_bench.Frames.Count, Is.EqualTo(1), "scout");
            Assert.That(_bench.Frames[0], Is.EqualTo(new byte[] { 1, 0, 2, 0, (byte)control, Port }));
            Assert.That(_bench.Datagrams.Count, Is.EqualTo(0), "nothing back yet");
            _bench.Send(2, 0, 1, 0);
            Assert.That(_bench.Frames.Count, Is.EqualTo(2), "data");
            Assert.That(_bench.Frames[1], Is.EqualTo(Join(new byte[] { 1, 0, 2, 0 }, data)));
            Assert.That(_bench.Datagrams.Count, Is.EqualTo(0), "not received yet");
            _bench.Send(2, 0, 1, 0);
            Assert.That(_bench.Datagrams.Count, Is.EqualTo(1), "acknowledgement");
            Assert.That(_bench.Targets[0], Is.EqualTo(AunGatewayBench.Two));
            Assert.That(_bench.Datagrams[0], Is.EqualTo(AunGatewayBench.Datagram(Acknowledge, Port, control, number)));
            Assert.That(_bench.Frames.Count, Is.EqualTo(2), "nothing more on the cable");
        }

        /// <summary>
        /// Many exchanges one after another, there and back: none disturbs the next, and each datagram the gateway
        /// begins has a number 4 higher than the one before.
        /// </summary>
        [Test]
        public void ManyExchanges_NumbersGoUpByFour()
        {
            uint last = 0;
            for (int i = 0; i < 50; i++)
            {
                byte[] data = Pattern(i + 1);
                SendToTwo(0x80, data);
                byte[] sent = _bench.Datagrams[_bench.Datagrams.Count - 1];
                uint number = AunGatewayBench.Number(sent);
                Assert.That(sent.Length, Is.EqualTo(8 + data.Length), "exchange " + i);
                if (i > 0)
                {
                    Assert.That(number, Is.EqualTo(last + 4), "number of exchange " + i);
                }

                last = number;
                _bench.Arrive(AunGatewayBench.Two, AunGatewayBench.Datagram(Acknowledge, Port, 0x80, number));
                Assert.That(_bench.Frames[_bench.Frames.Count - 1], Is.EqualTo(AcknowledgeFromTwo), "end of exchange " + i);

                int before = _bench.Frames.Count;
                _bench.Arrive(AunGatewayBench.Three, AunGatewayBench.Datagram(Data, 0x90, 0x85, (uint)(1000 + i), data));
                _bench.Send(3, 0, 1, 0);
                _bench.Send(3, 0, 1, 0);
                Assert.That(_bench.Frames[before], Is.EqualTo(new byte[] { 1, 0, 3, 0, 0x85, 0x90 }), "scout of the answer " + i);
                Assert.That(_bench.Frames[before + 1], Is.EqualTo(Join(new byte[] { 1, 0, 3, 0 }, data)), "data of the answer " + i);
                byte[] back = _bench.Datagrams[_bench.Datagrams.Count - 1];
                Assert.That(back, Is.EqualTo(AunGatewayBench.Datagram(Acknowledge, 0x90, 0x85, (uint)(1000 + i))), "acknowledgement " + i);
                Assert.That(_bench.Targets[_bench.Targets.Count - 1], Is.EqualTo(AunGatewayBench.Three), "to station 3");
            }
        }

        /// <summary>
        /// Immediate operations that are answered at once: peek, halt, continue, machine type and get registers. The
        /// scout with its four bytes goes out as one datagram, with no acknowledgement from the gateway, and
        /// the answer comes as one frame.
        /// </summary>
        [TestCase(0x81, 5)]
        [TestCase(0x86, 0)]
        [TestCase(0x87, 0)]
        [TestCase(0x88, 4)]
        [TestCase(0x89, 12)]
        public void Immediate_FromTheCable(int control, int answerLength)
        {
            _bench.Send(3, 0, 1, 0, (byte)control, 0, 0x00, 0x19, 0x05, 0x00);
            Assert.That(_bench.Frames.Count, Is.EqualTo(0), "no acknowledgement of its own");
            Assert.That(_bench.Datagrams.Count, Is.EqualTo(1));
            Assert.That(_bench.Targets[0], Is.EqualTo(AunGatewayBench.Three));
            uint number = AunGatewayBench.Number(_bench.Datagrams[0]);
            Assert.That(_bench.Datagrams[0], Is.EqualTo(AunGatewayBench.Datagram(Immediate, 0, control, number, 0x00, 0x19, 0x05, 0x00)));
            byte[] answer = Pattern(answerLength);
            _bench.Arrive(AunGatewayBench.Three, AunGatewayBench.Datagram(ImmediateReply, 0, control, number, answer));
            Assert.That(_bench.Frames.Count, Is.EqualTo(1), "the answer");
            Assert.That(_bench.Frames[0], Is.EqualTo(Join(new byte[] { 1, 0, 3, 0 }, answer)));
            _bench.Arrive(AunGatewayBench.Three, AunGatewayBench.Datagram(ImmediateReply, 0, control, number, answer));
            Assert.That(_bench.Frames.Count, Is.EqualTo(1), "a second answer does nothing");
        }

        /// <summary>
        /// The same from the network: one frame to the computer, its answer goes back with the number.
        /// </summary>
        [TestCase(0x81, 5)]
        [TestCase(0x86, 0)]
        [TestCase(0x87, 0)]
        [TestCase(0x88, 4)]
        [TestCase(0x89, 12)]
        public void Immediate_FromTheNetwork(int control, int answerLength)
        {
            _bench.Arrive(AunGatewayBench.Two, AunGatewayBench.Datagram(Immediate, 0, control, 0x01020304, 0x11, 0x22, 0x33, 0x44));
            Assert.That(_bench.Frames.Count, Is.EqualTo(1));
            Assert.That(_bench.Frames[0], Is.EqualTo(new byte[] { 1, 0, 2, 0, (byte)control, 0, 0x11, 0x22, 0x33, 0x44 }));
            Assert.That(_bench.Datagrams.Count, Is.EqualTo(0), "nothing back yet");
            byte[] answer = Pattern(answerLength);
            _bench.Send(Join(new byte[] { 2, 0, 1, 0 }, answer));
            Assert.That(_bench.Datagrams.Count, Is.EqualTo(1));
            Assert.That(_bench.Datagrams[0], Is.EqualTo(AunGatewayBench.Datagram(ImmediateReply, 0, control, 0x01020304, answer)));
            Assert.That(_bench.Targets[0], Is.EqualTo(AunGatewayBench.Two));
        }

        /// <summary>
        /// Poke, JSR and the two procedure calls (control 82 to 85 on port 0) have all four frames, so the gateway
        /// acknowledges the scout and waits for the data. On other ports the same control bytes are ordinary
        /// data.
        /// </summary>
        /// <remarks>
        /// That their data travels as an ordinary datagram to port 0, with the four bytes of the scout in front, is
        /// what RetroCore does; the manual says that AUN carries none of these.
        /// </remarks>
        [Test]
        public void Immediate_WithFourFrames([Values(0x82, 0x83, 0x84, 0x85)] int control)
        {
            _bench.Send(2, 0, 1, 0, (byte)control, 0, 0x00, 0x20, 0x00, 0x00);
            Assert.That(_bench.Frames.Count, Is.EqualTo(1), "acknowledgement of the scout");
            Assert.That(_bench.Frames[0], Is.EqualTo(AcknowledgeFromTwo));
            Assert.That(_bench.Datagrams.Count, Is.EqualTo(0));
            _bench.Send(2, 0, 1, 0, 0xAA, 0xBB);
            Assert.That(_bench.Datagrams.Count, Is.EqualTo(1));
            uint number = AunGatewayBench.Number(_bench.Datagrams[0]);
            Assert.That(_bench.Datagrams[0], Is.EqualTo(AunGatewayBench.Datagram(Data, 0, control, number, 0x00, 0x20, 0x00, 0x00, 0xAA, 0xBB)));
        }

        /// <summary>
        /// A peek control byte on another port than 0 is an ordinary scout.
        /// </summary>
        [Test]
        public void ControlByteOnAnotherPort_IsNoImmediate([Values(0x81, 0x86, 0x88)] int control)
        {
            _bench.Send(2, 0, 1, 0, (byte)control, Port);
            Assert.That(_bench.Frames.Count, Is.EqualTo(1), "acknowledgement of the scout");
            Assert.That(_bench.Datagrams.Count, Is.EqualTo(0));
        }

        /// <summary>
        /// A broadcast is one frame with the data in it: it goes to every station once, without acknowledgement, and
        /// the next exchange is not disturbed.
        /// </summary>
        [Test]
        public void Broadcast_FromTheCable()
        {
            _bench.Send(0xFF, 0xFF, 1, 0, 0x82, 0x9C, 1, 2, 3, 4, 5, 6, 7, 8);
            Assert.That(_bench.Frames.Count, Is.EqualTo(0), "no acknowledgement");
            Assert.That(_bench.Datagrams.Count, Is.EqualTo(2), "one for each station");
            Assert.That(_bench.Targets[0], Is.EqualTo(AunGatewayBench.Two));
            Assert.That(_bench.Targets[1], Is.EqualTo(AunGatewayBench.Three));
            for (int i = 0; i < 2; i++)
            {
                uint number = AunGatewayBench.Number(_bench.Datagrams[i]);
                Assert.That(_bench.Datagrams[i], Is.EqualTo(AunGatewayBench.Datagram(Broadcast, 0x9C, 0x82, number, 1, 2, 3, 4, 5, 6, 7, 8)), "station " + (i + 2));
            }

            SendToTwo(0x80, Pattern(3));
            Assert.That(_bench.Datagrams.Count, Is.EqualTo(3), "an ordinary exchange after it");
        }

        /// <summary>
        /// A broadcast from the network is one frame to all stations of the cable, and nothing goes back.
        /// </summary>
        [Test]
        public void Broadcast_FromTheNetwork()
        {
            _bench.Arrive(AunGatewayBench.Three, AunGatewayBench.Datagram(Broadcast, 0x9C, 0x82, 4, 1, 2, 3, 4, 5, 6, 7, 8));
            Assert.That(_bench.Frames.Count, Is.EqualTo(1));
            Assert.That(_bench.Frames[0], Is.EqualTo(new byte[] { 0xFF, 0xFF, 3, 0, 0x82, 0x9C, 1, 2, 3, 4, 5, 6, 7, 8 }));
            Assert.That(_bench.Datagrams.Count, Is.EqualTo(0));
        }

        /// <summary>
        /// A broadcast that comes in the middle of an exchange does not end it.
        /// </summary>
        [Test]
        public void Broadcast_InTheMiddleOfAnExchange()
        {
            _bench.Send(2, 0, 1, 0, 0x80, Port);
            _bench.Arrive(AunGatewayBench.Three, AunGatewayBench.Datagram(Broadcast, 0x9C, 0x80, 4, 9));
            _bench.Send(2, 0, 1, 0, 0x55);
            Assert.That(_bench.Datagrams.Count, Is.EqualTo(1), "the data");
            _bench.Arrive(AunGatewayBench.Two, AunGatewayBench.Datagram(Acknowledge, Port, 0x80, AunGatewayBench.Number(_bench.Datagrams[0])));
            Assert.That(_bench.Frames[_bench.Frames.Count - 1], Is.EqualTo(AcknowledgeFromTwo));
        }

        /// <summary>
        /// No scout acknowledgement ("not listening") for a station that is not on the network: the gateway keeps
        /// silent and sends nothing.
        /// </summary>
        [Test]
        public void UnknownStation_GetsNoAnswer()
        {
            _bench.Send(77, 0, 1, 0, 0x80, Port);
            _bench.Send(77, 0, 1, 0, 0x88, 0, 0, 0, 0, 0);
            Assert.That(_bench.Frames.Count, Is.EqualTo(0));
            Assert.That(_bench.Datagrams.Count, Is.EqualTo(0));
            SendToTwo(0x80, Pattern(3));
            Assert.That(_bench.Datagrams.Count, Is.EqualTo(1), "the next exchange works");
        }

        /// <summary>
        /// Without an acknowledgement from the network the computer gets none, and the scout of its next try begins a
        /// new exchange with a new number.
        /// </summary>
        [Test]
        public void NoAcknowledgement_TheNextTryIsNew([Values(false, true)] bool isPolled)
        {
            byte[] data = Pattern(6);
            SendToTwo(0x80, data);
            if (isPolled)
            {
                _bench.Pass(400);
            }

            Assert.That(_bench.Frames.Count, Is.EqualTo(1), "only the acknowledgement of the scout");
            SendToTwo(0x80, data);
            Assert.That(_bench.Frames.Count, Is.EqualTo(2), "the new scout is acknowledged");
            Assert.That(_bench.Datagrams.Count, Is.EqualTo(2), "the data goes out again");
            uint number = AunGatewayBench.Number(_bench.Datagrams[1]);
            Assert.That(number, Is.EqualTo(AunGatewayBench.Number(_bench.Datagrams[0]) + 4), "new number");
            _bench.Arrive(AunGatewayBench.Two, AunGatewayBench.Datagram(Acknowledge, Port, 0x80, number));
            Assert.That(_bench.Frames.Count, Is.EqualTo(3), "acknowledged now");
        }

        /// <summary>
        /// Every exchange that stops halfway is given up after a time, so that a new one from the network gets
        /// through; while it lasts, the one from the network waits.
        /// </summary>
        /// <remarks>
        /// The manual of AUN names 5 seconds for a sender without an answer. That the gateway gives the other
        /// exchanges less, and offers the waiting message by itself, is what RetroCore does; 400 pictures are 8
        /// seconds.
        /// </remarks>
        [TestCase("scout sent")]
        [TestCase("data sent")]
        [TestCase("immediate sent")]
        [TestCase("scout received")]
        [TestCase("data received")]
        [TestCase("immediate received")]
        public void HalfAnExchange_IsGivenUp(string state)
        {
            switch (state)
            {
                case "scout sent":
                    _bench.Send(2, 0, 1, 0, 0x80, Port);
                    break;
                case "data sent":
                    SendToTwo(0x80, Pattern(3));
                    break;
                case "immediate sent":
                    _bench.Send(2, 0, 1, 0, 0x88, 0, 0, 0, 0, 0);
                    break;
                case "scout received":
                    _bench.Arrive(AunGatewayBench.Two, AunGatewayBench.Datagram(Data, Port, 0x80, 8, 1));
                    break;
                case "data received":
                    _bench.Arrive(AunGatewayBench.Two, AunGatewayBench.Datagram(Data, Port, 0x80, 8, 1));
                    _bench.Send(2, 0, 1, 0);
                    break;
                default:
                    _bench.Arrive(AunGatewayBench.Two, AunGatewayBench.Datagram(Immediate, 0, 0x88, 8));
                    break;
            }

            int frames = _bench.Frames.Count;
            byte[] other = AunGatewayBench.Datagram(Data, 0x90, 0x80, 12, 7);
            _bench.Arrive(AunGatewayBench.Three, other);
            Assert.That(_bench.Frames.Count, Is.EqualTo(frames), "the line is taken");
            _bench.Gateway.ServiceTimeouts();
            _bench.Arrive(AunGatewayBench.Three, other);
            Assert.That(_bench.Frames.Count, Is.EqualTo(frames), "still taken after one call");
            _bench.Pass(400);
            for (int i = frames; i < _bench.Frames.Count; i++)
            {
                Assert.That(_bench.Frames[i].Length, Is.EqualTo(6), "only scouts come meanwhile");
            }

            frames = _bench.Frames.Count;
            _bench.Arrive(AunGatewayBench.Three, other);
            Assert.That(_bench.Frames.Count, Is.EqualTo(frames + 1), "the new one");
            Assert.That(_bench.Frames[frames], Is.EqualTo(new byte[] { 1, 0, 3, 0, 0x80, 0x90 }));
        }

        /// <summary>
        /// Answers without a question do nothing, and neither do datagrams shorter than their eight bytes or of a type
        /// that does not exist.
        /// </summary>
        [Test]
        public void StrayDatagrams_DoNothing()
        {
            _bench.Arrive(AunGatewayBench.Two, AunGatewayBench.Datagram(Acknowledge, Port, 0x80, 4));
            _bench.Arrive(AunGatewayBench.Two, AunGatewayBench.Datagram(4, Port, 0x80, 4));
            _bench.Arrive(AunGatewayBench.Two, AunGatewayBench.Datagram(ImmediateReply, 0, 0x88, 4, 1, 2));
            _bench.Arrive(AunGatewayBench.Two, AunGatewayBench.Datagram(0, Port, 0x80, 4, 1));
            _bench.Arrive(AunGatewayBench.Two, AunGatewayBench.Datagram(0x55, Port, 0x80, 4, 1));
            for (int length = 0; length < 8; length++)
            {
                byte[] cut = new byte[length];
                for (int i = 0; i < length; i++)
                {
                    cut[i] = Data;
                }

                _bench.Arrive(AunGatewayBench.Two, cut);
            }

            Assert.That(_bench.Frames.Count, Is.EqualTo(0), "frames");
            Assert.That(_bench.Datagrams.Count, Is.EqualTo(0), "datagrams");
            SendToTwo(0x80, Pattern(1));
            Assert.That(_bench.Datagrams.Count, Is.EqualTo(1), "an exchange after them");
        }

        /// <summary>
        /// An answer to an immediate operation does not end an exchange of data, and the other way round.
        /// </summary>
        [Test]
        public void WrongKindOfAnswer_IsIgnored()
        {
            SendToTwo(0x80, Pattern(1));
            uint number = AunGatewayBench.Number(_bench.Datagrams[0]);
            _bench.Arrive(AunGatewayBench.Two, AunGatewayBench.Datagram(ImmediateReply, Port, 0x80, number, 1));
            Assert.That(_bench.Frames.Count, Is.EqualTo(1), "an immediate answer to data");
            _bench.Arrive(AunGatewayBench.Two, AunGatewayBench.Datagram(Acknowledge, Port, 0x80, number));
            Assert.That(_bench.Frames.Count, Is.EqualTo(2), "the right one");
            _bench.Send(2, 0, 1, 0, 0x88, 0, 0, 0, 0, 0);
            number = AunGatewayBench.Number(_bench.Datagrams[1]);
            _bench.Arrive(AunGatewayBench.Two, AunGatewayBench.Datagram(Acknowledge, 0, 0x88, number));
            Assert.That(_bench.Frames.Count, Is.EqualTo(2), "an acknowledgement to an immediate operation");
            _bench.Arrive(AunGatewayBench.Two, AunGatewayBench.Datagram(ImmediateReply, 0, 0x88, number, 1));
            Assert.That(_bench.Frames.Count, Is.EqualTo(3), "the right one");
        }

        /// <summary>
        /// A station that gets a new address is reached there, and known by it.
        /// </summary>
        [Test]
        public void MapStation_Again_ReplacesTheAddress()
        {
            AunEndpoint moved = new AunEndpoint("moved", 40000);
            _bench.Gateway.MapStation(2, moved);
            SendToTwo(0x80, Pattern(1));
            Assert.That(_bench.Targets[0], Is.EqualTo(moved));
            _bench.Arrive(moved, AunGatewayBench.Datagram(Acknowledge, Port, 0x80, AunGatewayBench.Number(_bench.Datagrams[0])));
            _bench.Arrive(moved, AunGatewayBench.Datagram(Data, Port, 0x80, 8, 1));
            Assert.That(_bench.Frames[_bench.Frames.Count - 1], Is.EqualTo(new byte[] { 1, 0, 2, 0, 0x80, Port }));
        }
    }
}
