//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using NUnit.Framework;
using static RetroCore.Machines.ND100.Tests.NDBusDevices.HdlcSintranRig;

namespace RetroCore.Machines.ND100.Tests.NDBusDevices
{
    /// <summary>
    /// The ND HDLC card driven through IOX exactly in the order SINTRAN K was measured to use
    /// (DOCS/ND_HDLC_COM5025_REMOVAL_PLAN_2026-12-20.md section 2), with every IOX value, status
    /// bit, interrupt level and DMA memory word checked.
    /// </summary>
    /// <remarks>
    /// The card runs with its real TCP modem, connected to a socket on 127.0.0.1 that the test
    /// holds (<see cref="HdlcLoopbackPeer"/>), so the modem signals and the line bytes are the ones
    /// a running RetroCore ND-100 has. The far end decodes and encodes the line with the written
    /// line rule (<see cref="HdlcLineCodec"/>), not with the card's own code.
    ///
    /// The recorded values are from nd100x, and RetroCore gives the same (nd100x since its commit
    /// 2eea19c for the two values with carrier). These tests pin the
    /// card as it is before the chip model is taken out, so the change can be measured against
    /// them.
    /// </remarks>
    [TestFixture]
    public class TestNDHDLCSintranOrder
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

        private HdlcLoopbackPeer peer = null!;
        private HdlcSintranRig card = null!;

        [SetUp]
        public void SetUp()
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            peer = new HdlcLoopbackPeer();
            card = new HdlcSintranRig("A", peer.ClientProxy);
            Assert.That(peer.Accept(Timeout), Is.True, "the card's modem connected to the test's line");
            Assert.That(TickUntil(() => card.Card.Modem.IsConnected && card.Card.Modem.ClearToSend), Is.True,
                "the card's modem reports the line up (connected, clear to send)");
        }

        [TearDown]
        public void TearDown()
        {
            card?.Dispose();
            peer?.Dispose();
        }

        [Test]
        public void StartUp_InSintranOrder()
        {
            ushort first = card.SintranStartUp();

            // Signal detect + data set ready, from the modem. Until 2026-12-21 RetroCore read 000000
            // here: the card's constructor started the modem before it listened to it, so it never
            // latched the two signals the modem raises as it starts.
            Assert.That(O(first), Is.EqualTo(O(Oct16("140"))),
                "step 1: first +10 read (nd100x: 000140)");
            Assert.That(O(card.Rd(RDCR)), Is.EqualTo(O(0)), "step 12: +16 reads 0 after INITIALIZE");
            Assert.That(O(card.Mem[RecParam + 6]), Is.EqualTo(O(Oct16("102164"))),
                "INITIALIZE writes the checksum 0102164 back into word 7 of the parameter block");
            Assert.That(card.Level(12), Is.False, "start-up raises no level 12");
            Assert.That(card.Level(13), Is.False, "start-up raises no level 13");
        }

        [Test]
        public void ReceiverSetup_InSintranOrder()
        {
            card.SintranStartUp();
            card.SintranReceiverStart();

            Assert.That(O(card.Rd(RDCR)), Is.EqualTo(O(0)), "+16 reads 0 after RECEIVER START");
            Assert.That(card.Level(13), Is.False, "no level 13 before the 001734 write");

            card.Wr(WRTC, Oct16("1734"));
            // A modem status change: data set ready differs from the last +10 read (as nd100x).
            Assert.That(card.Level(13), Is.True, "001734 raises one level 13, for the modem status change");
            Assert.That(O(card.Ident(13)), Is.EqualTo(O(IdentCode)), "IDENT level 13 gives 150");
            // Carrier (bit 5, 040) stays on: it is an input from the line, and SINTRAN's IOX+11 device
            // clear on the card cannot take it away. nd100x gave this value without carrier until its
            // commit 2eea19c (BUGS.md H6, 2026-12-21: its reset erased the stored modem flags and the
            // modem reports carrier only once); it now gives the same as RetroCore.
            Assert.That(O(card.Rd(RRTS)), Is.EqualTo(O(Oct16("144"))),
                "+10 after the receiver set-up (000144 = carrier, data set ready, receiver active; nd100x since 2eea19c: the same)");

            card.Wr(WRTC, Oct16("1734"));
            Assert.That(card.Level(13), Is.False, "the second 001734 raises no level 13");
        }

        [Test]
        public void OneSend_InSintranOrder_FrameOnTheLine_Key002403_Level12Reads007505()
        {
            card.SintranStartUp();
            card.SintranReceiverStart();
            card.Wr(WRTC, Oct16("1734"));
            if (card.Level(13)) card.Ident(13);
            card.Rd(RRTS);
            card.Wr(WRTC, Oct16("1734"));

            byte[] payload = { 0x01, 0x3F, 0x7E, 0x7D, 0x00, 0xFF, 0x42 };
            ushort[] lows = card.SintranPutSendList(payload, MaxFrame);
            Assert.That(O(card.Rd(RDCR)), Is.EqualTo(O(0)), "+16 reads 0 after TRANSMITTER START");
            card.Wr(WTTC, Oct16("1134"));

            Assert.That(TickUntil(() => card.Level(12)), Is.True, "the send raises level 12");
            Assert.That(O(card.Ident(12)), Is.EqualTo(O(IdentCode)), "IDENT level 12 gives 150");
            Assert.That(O(card.Rd(RTTS)), Is.EqualTo(O(Oct16("7505"))),
                "+12 after the send (nd100x: 007505 = buffer empty, transmitter active, ready for sending, block/frame/list end, finished)");
            Assert.That(O(card.SendKey(0)), Is.EqualTo(O(KeySent | lows[0])), "send key written back 002403");

            Assert.That(TickUntil(() => { peer.Pump(); return peer.Received.Frames.Count > 0; }), Is.True,
                "the frame arrives at the far end of the line");
            Assert.That(peer.Received.BadCrcFrames, Is.EqualTo(0), "no frame with a bad checksum on the line");
            Assert.That(peer.Received.Frames.Dequeue(), Is.EqualTo(payload), "the frame bytes are the send block's bytes");
            Assert.That(peer.RawReceived.ToArray(), Is.EqualTo(HdlcLineCodec.Encode(payload)),
                "the line bytes are exactly flag, stuffed bytes, stuffed CRC low byte first, flag (section 7.1)");
        }

        [Test]
        public void OneReceive_InSintranOrder_FrameInRing_Key001403_Level13Reads001555()
        {
            card.SintranStartUp();
            card.SintranReceiverStart();
            card.Wr(WRTC, Oct16("1734"));
            if (card.Level(13)) card.Ident(13);
            card.Rd(RRTS);
            card.Wr(WRTC, Oct16("1734"));

            byte[] payload = { 0x03, 0x00, 0x7E, 0x7D, 0x20, 0x5E, 0x99 };
            peer.Send(HdlcLineCodec.Encode(payload));

            Assert.That(TickUntil(() => card.Level(13)), Is.True, "a received frame raises level 13");
            Assert.That(O(card.Ident(13)), Is.EqualTo(O(IdentCode)), "IDENT level 13 gives 150");
            // Carrier (bit 5, 040) stays on: it is an input from the line, and SINTRAN's IOX+11 device
            // clear on the card cannot take it away. nd100x gave this value without carrier until its
            // commit 2eea19c (BUGS.md H6, 2026-12-21: its reset erased the stored modem flags and the
            // modem reports carrier only once); it now gives the same as RetroCore.
            Assert.That(O(card.Rd(RRTS)), Is.EqualTo(O(Oct16("1555"))),
                "+10 after a frame (001555 = data available, receiver active, sync, carrier, data set ready, block end, frame end; nd100x since 2eea19c: the same)");

            var keys = new List<ushort>();
            byte[]? got = card.TakeFrame(keys);
            Assert.That(got, Is.Not.Null, "a complete frame stands in the receive ring");
            Assert.That(keys.Count, Is.EqualTo(1), "a 7-byte frame uses one receive block");
            Assert.That(O(keys[0]), Is.EqualTo(O(Oct16("1403"))), "receive key written back 001403");
            Assert.That(got, Is.EqualTo(payload), "the bytes in the block are the frame's bytes");

            card.Wr(WRTC, Oct16("1734"));
        }

        /// <summary>
        /// Tick the card (and read the line) until the condition holds or the time is up.
        /// The card's receive path waits a few hundred ticks between frames, and the modem's
        /// network thread delivers bytes on its own time, so the wait is on the condition.
        /// </summary>
        private bool TickUntil(Func<bool> condition)
        {
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed < Timeout)
            {
                if (condition()) return true;
                card.Tick(100);
                peer.Pump();
            }
            return condition();
        }
    }
}
