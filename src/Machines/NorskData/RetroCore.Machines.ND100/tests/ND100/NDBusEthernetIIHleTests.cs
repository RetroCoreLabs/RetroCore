//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: NDBusEthernetIIHleTests.cs
// PURPOSE: Unit tests for the native high-level-emulation ND Ethernet II card
//          (NDBusEthernetIIHle) - NO SINTRAN, NO 68K firmware. Validates:
//            1. Register semantics (status reset/halt bits).
//            2. Boot/init handshake (firmware-alive signature 0x404 = 0x5473,
//               STARTED 0x4c0 = 1, SCIP raised) - host-protocol spec section 5.
//            3. Mailbox supervisory channel (STOP request clears STARTED).
//            4. The WIRE PATH end to end: two HLE cards on one in-process
//               Ethernet segment; a frame submitted on card A is received,
//               passes the receive gates, and is delivered on card B.
//          The 68K controller stays the byte-accurate oracle; these tests pin
//          the HLE's ND-100-facing behaviour so it can be compared against it.
// ============================================================================
//

using System;
using RetroCore.Buses.NDBus.Network;
using RetroCore.Buses.NDBus;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests
{
    [TestFixture]
    public class NDBusEthernetIIHleTests
    {
        // ND-100 register ordinals (STATUS read at +0/+2, CONTROL write at +1/+3).
        private const int REG_STATUS = 2;
        private const int REG_CONTROL = 3;

        // Control-word bits.
        private const ushort CTRL_INTEN = 1 << 0;
        private const ushort CTRL_NDINT = 1 << 2;
        private const ushort CTRL_RESET = 1 << 4;
        private const ushort CTRL_HALT = 1 << 5;

        // Mailbox cells (68K DRAM offsets).
        private const uint MB_SIGNATURE = 0x404;
        private const uint MB_REQUEST = 0x408;
        private const uint MB_POST_CODE = 0x40c;
        private const uint MB_STARTED = 0x4c0;

        // ---- helpers -------------------------------------------------------------------

        // Brings the card out of ND-100 reset with interrupts enabled. The firmware-alive signature +
        // boot report are DEFERRED a few clock ticks after release (so the host sees a genuine
        // 0 -> 0x5473 edge), so this alone does not boot the card - clock it (or use ReleaseAndBoot).
        private static void ReleaseFromReset(NDBusEthernetIIHle card)
        {
            // Starts in reset+halt (ctor Reset). Clear both, enable SCIP interrupt.
            card.Write(REG_CONTROL, CTRL_INTEN);
        }

        // Releases from reset AND clocks past the deferred-boot delay so the signature + STARTED + boot
        // report are published (BOOT_DELAY_TICKS in the controller is 64; clock generously past it).
        private static void ReleaseAndBoot(NDBusEthernetIIHle card)
        {
            ReleaseFromReset(card);
            for (int i = 0; i < 80; i++) card.Clock();
        }

        private static byte[] Mac(byte last) => new byte[] { 0x08, 0x00, 0x26, 0x64, 0x00, last };

        // Builds a minimal, gate-clean 802.3 frame: dst+src+lengthField+payload, >= 60 bytes,
        // with the 802.3 length field consistent with the payload (passes RX gate 2).
        private static byte[] Build8023Frame(byte[] dst, byte[] src, int payloadLen)
        {
            int total = 14 + payloadLen;
            byte[] f = new byte[total];
            for (int i = 0; i < 6; i++) f[i] = dst[i];
            for (int i = 0; i < 6; i++) f[6 + i] = src[i];
            f[12] = (byte)(payloadLen >> 8);
            f[13] = (byte)(payloadLen & 0xFF);
            for (int i = 0; i < payloadLen; i++) f[14 + i] = (byte)(0xA0 + (i & 0x0F));
            return f;
        }

        // Builds a DIX / Ethernet II frame carrying IPv4 (EtherType 0x0800). This is what a TCP/IP
        // stack puts on the wire. Bytes 12-13 = 0x0800 = 2048, which is >= 0x0600 (1536) so it is an
        // EtherType, NOT an 802.3 length. On the real ENCOS firmware, mode-8023 non-zero DROPS every
        // such frame (counter 0x188b0 "bad MA length field"); the HLE does per-frame dual-stack and
        // MUST carry it while still validating true 802.3 frames for COSMOS.
        private static byte[] BuildDixIpv4Frame(byte[] dst, byte[] src, int payloadLen)
        {
            int total = 14 + payloadLen;
            byte[] f = new byte[total];
            for (int i = 0; i < 6; i++) f[i] = dst[i];
            for (int i = 0; i < 6; i++) f[6 + i] = src[i];
            f[12] = 0x08; // EtherType 0x0800 = IPv4 (the DIX discriminator, >= 0x0600)
            f[13] = 0x00;
            // Payload stands in for the IPv4 + TCP headers; its exact bytes don't matter to the gate,
            // only that the length (payloadLen) deliberately != the EtherType value 0x0800, so a frame
            // wrongly treated as 802.3 would be dropped for a length mismatch.
            for (int i = 0; i < payloadLen; i++) f[14 + i] = (byte)(0x45 + (i & 0x0F));
            return f;
        }

        // ---- 1. register semantics -----------------------------------------------------

        [Test]
        public void Status_AfterConstruct_ShowsResetAndHalt()
        {
            using var card = new NDBusEthernetIIHle(0);
            ushort status = card.Read(REG_STATUS);

            Assert.That((status & CTRL_HALT), Is.Not.Zero, "halt bit (5) should be set at power-on");
            Assert.That((status & CTRL_RESET), Is.Not.Zero, "reset bit (4) should be set at power-on");
            Assert.That((status >> 8), Is.EqualTo(16), "status bits 15-8 = bank 16");
        }

        // ---- 2. boot / init handshake --------------------------------------------------

        [Test]
        public void ReleaseFromReset_PublishesSignatureAndStartedAndRaisesScip()
        {
            using var card = new NDBusEthernetIIHle(0);
            ReleaseAndBoot(card);

            Assert.That(card.DebugPeekDramWord(MB_SIGNATURE), Is.EqualTo(0x5473),
                "firmware-alive signature 'St' must be published at 0x404");
            Assert.That(card.DebugPeekDramWord(MB_STARTED), Is.EqualTo(1),
                "STARTED flag must be 1 at 0x4c0 after boot");
            Assert.That(card.DebugInterruptAsserted, Is.True,
                "boot report must raise the SCIP interrupt (INT12) since interrupts are enabled");
        }

        // ---- 3. mailbox supervisory channel --------------------------------------------

        [Test]
        public void MailboxStopRequest_ClearsStartedAndAcknowledges()
        {
            using var card = new NDBusEthernetIIHle(0);
            ReleaseAndBoot(card);
            Assert.That(card.DebugPeekDramWord(MB_STARTED), Is.EqualTo(1));

            // Stage subfunction word = 1 (STOP) at 0x408, then ring the ND->card doorbell (control bit 2).
            card.DebugPokeDramWord(MB_REQUEST, 1);
            card.Write(REG_CONTROL, (ushort)(CTRL_INTEN | CTRL_NDINT));

            Assert.That(card.DebugPeekDramWord(MB_STARTED), Is.EqualTo(0), "STOP must clear STARTED");
            Assert.That(card.DebugPeekDramWord(MB_POST_CODE), Is.EqualTo(1), "STOP ack posts code 1");
        }

        // ---- 4. wire path: two HLE cards, one segment ----------------------------------

        [Test]
        public void WirePath_FrameSubmittedOnA_IsDeliveredOnB()
        {
            var wire = new InProcessEthernetWire();

            using var cardA = new NDBusEthernetIIHle(0);
            using var cardB = new NDBusEthernetIIHle(0);

            var epA = wire.CreateEndpoint("A"); epA.Start();
            var epB = wire.CreateEndpoint("B"); epB.Start();
            cardA.AttachNetwork(epA, "in-process");
            cardB.AttachNetwork(epB, "in-process");

            byte[] macA = Mac(0xAA);
            byte[] macB = Mac(0xBB);
            cardA.ConfigureStation(macA, promisc: false, mode8023: true);
            cardB.ConfigureStation(macB, promisc: false, mode8023: true);

            // Card B records what it delivers up to the host.
            byte[] delivered = null;
            int deliveredLen = 0;
            cardB.FrameDeliveredToHost += (frame, len) => { delivered = frame; deliveredLen = len; };

            // A transmits a gate-clean 802.3 frame addressed to B.
            byte[] tx = Build8023Frame(macB, macA, 50); // 64 bytes total
            Assert.That(cardA.SubmitTransmitFrame(tx, tx.Length), Is.True, "TX submit should accept the frame");

            // Clock A (transmit) then B (receive + deliver). A few ticks to let the queues drain.
            for (int i = 0; i < 4; i++) cardA.Clock();
            cardB.PollNetwork(); // the frame waits in B's endpoint until B polls (its Clock does it every LanceHostLink.PollIntervalClocks)
            for (int i = 0; i < 4; i++) cardB.Clock();

            byte[] pa = cardB.Lance.GetPhysicalAddress();
            string diag = $"A.Tx={cardA.TxPackets} B.Rx={cardB.RxPackets} B.Accepted={cardB.Lance.RxAccepted} B.Filtered={cardB.Lance.RxFiltered} B.Missed={cardB.Lance.RxMissed} B.RxOff={cardB.Lance.RxDroppedRxOff} B.MAC={pa[0]:X2}:{pa[1]:X2}:{pa[2]:X2}:{pa[3]:X2}:{pa[4]:X2}:{pa[5]:X2}";
            Assert.That(cardA.TxPackets, Is.GreaterThanOrEqualTo(1), "card A should count one TX. " + diag);
            Assert.That(delivered, Is.Not.Null, "card B should deliver the received frame to the host. " + diag);
            Assert.That(deliveredLen, Is.EqualTo(tx.Length), "delivered length must equal the transmitted frame length");

            // Byte-for-byte identity of the delivered frame.
            for (int i = 0; i < tx.Length; i++)
                Assert.That(delivered[i], Is.EqualTo(tx[i]), $"delivered byte {i} mismatch");
        }

        [Test]
        public void WirePath_FrameToDifferentMac_IsFilteredOut()
        {
            var wire = new InProcessEthernetWire();

            using var cardA = new NDBusEthernetIIHle(0);
            using var cardB = new NDBusEthernetIIHle(0);

            var epA = wire.CreateEndpoint("A"); epA.Start();
            var epB = wire.CreateEndpoint("B"); epB.Start();
            cardA.AttachNetwork(epA, "in-process");
            cardB.AttachNetwork(epB, "in-process");

            cardA.ConfigureStation(Mac(0xAA), promisc: false, mode8023: true);
            cardB.ConfigureStation(Mac(0xBB), promisc: false, mode8023: true);

            bool deliveredSomething = false;
            cardB.FrameDeliveredToHost += (frame, len) => deliveredSomething = true;

            // Addressed to a THIRD station (0xCC) - card B's LANCE address filter must drop it.
            byte[] tx = Build8023Frame(Mac(0xCC), Mac(0xAA), 50);
            cardA.SubmitTransmitFrame(tx, tx.Length);
            for (int i = 0; i < 4; i++) cardA.Clock();
            cardB.PollNetwork(); // the frame waits in B's endpoint until B polls (its Clock does it every LanceHostLink.PollIntervalClocks)
            for (int i = 0; i < 4; i++) cardB.Clock();

            Assert.That(deliveredSomething, Is.False, "a frame not addressed to card B must not be delivered");
        }

        // ---- 4b. TCP/IP (DIX) vs 802.3: the mode-word flop (0x1888a) is FAITHFUL to the firmware ----

        // "bad MA length field" counter - the firmware bumps this for every DIX frame while the mode
        // word is set (§2.1 gate 2). The HLE reproduces the flop exactly: DIX is dropped while set.
        private const uint STAT_RX_8023_LEN_MISMATCH = 0x188b0;

        // Proves the mode word 0x1888a behaves as a GLOBAL flop, like the real firmware:
        //   - while it is SET (802.3 / COSMOS), a DIX/IPv4 frame is DROPPED and the "bad MA length
        //     field" counter bumps - TCP/IP cannot ride alongside 802.3;
        //   - once the host CLEARS it, the very same DIX frame is delivered intact.
        // This is the switch a TCP/IP stack must flip before it can send DIX frames through the card.
        [Test]
        public void WirePath_DixIpv4Frame_DroppedWhile8023Set_CarriedOnceCleared()
        {
            var wire = new InProcessEthernetWire();

            using var cardA = new NDBusEthernetIIHle(0);
            using var cardB = new NDBusEthernetIIHle(0);

            var epA = wire.CreateEndpoint("A"); epA.Start();
            var epB = wire.CreateEndpoint("B"); epB.Start();
            cardA.AttachNetwork(epA, "in-process");
            cardB.AttachNetwork(epB, "in-process");

            byte[] macA = Mac(0xAA);
            byte[] macB = Mac(0xBB);
            // Both cards start in 802.3 / COSMOS mode - the flop is SET.
            cardA.ConfigureStation(macA, promisc: false, mode8023: true);
            cardB.ConfigureStation(macB, promisc: false, mode8023: true);

            byte[] delivered = null;
            int deliveredLen = 0;
            cardB.FrameDeliveredToHost += (frame, len) => { delivered = frame; deliveredLen = len; };

            // A DIX/IPv4 frame > 60 bytes (so it does NOT slip through the firmware's <=60 shortcut and
            // genuinely exercises the length-field gate).
            byte[] tx = BuildDixIpv4Frame(macB, macA, 60); // 74 bytes total

            // --- Phase 1: flop SET -> the DIX frame must be dropped by card B's 802.3 length gate. ---
            Assert.That(cardA.SubmitTransmitFrame(tx, tx.Length), Is.True, "TX submit should accept the DIX frame");
            for (int i = 0; i < 4; i++) cardA.Clock();
            cardB.PollNetwork(); // the frame waits in B's endpoint until B polls (its Clock does it every LanceHostLink.PollIntervalClocks)
            // 64 card clocks: the frame has passed on the cable (784 clocks of the 10 MHz chip, 40 of the card).
            for (int i = 0; i < 64; i++) cardB.Clock();

            string diag1 = $"A.Tx={cardA.TxPackets} B.Rx={cardB.RxPackets} lenMismatch={cardB.DebugPeekDramWord(STAT_RX_8023_LEN_MISMATCH)}";
            Assert.That(delivered, Is.Null, "while the mode word is SET a DIX frame must be DROPPED, not delivered. " + diag1);
            Assert.That(cardB.DebugPeekDramWord(STAT_RX_8023_LEN_MISMATCH), Is.EqualTo(1),
                "the dropped DIX frame must bump the 'bad MA length field' counter exactly once. " + diag1);

            // --- Phase 2: host CLEARS the flop on card B -> the same DIX frame is now delivered. ------
            cardB.ConfigureStation(macB, promisc: false, mode8023: false);
            Assert.That(cardA.SubmitTransmitFrame(tx, tx.Length), Is.True, "TX submit should accept the DIX frame again");
            for (int i = 0; i < 4; i++) cardA.Clock();
            cardB.PollNetwork(); // the frame waits in B's endpoint until B polls (its Clock does it every LanceHostLink.PollIntervalClocks)
            // 64 card clocks: the frame has passed on the cable (784 clocks of the 10 MHz chip, 40 of the card).
            for (int i = 0; i < 64; i++) cardB.Clock();

            string diag2 = $"A.Tx={cardA.TxPackets} B.Rx={cardB.RxPackets} lenMismatch={cardB.DebugPeekDramWord(STAT_RX_8023_LEN_MISMATCH)}";
            Assert.That(delivered, Is.Not.Null, "once the mode word is CLEARED the DIX/IPv4 frame must be delivered. " + diag2);
            Assert.That(deliveredLen, Is.EqualTo(tx.Length), "delivered DIX frame length must match. " + diag2);
            Assert.That(cardB.DebugPeekDramWord(STAT_RX_8023_LEN_MISMATCH), Is.EqualTo(1),
                "clearing the flop must NOT bump the length-mismatch counter again. " + diag2);

            // Byte-for-byte identity, including the 0x0800 EtherType surviving as a TYPE.
            for (int i = 0; i < tx.Length; i++)
                Assert.That(delivered[i], Is.EqualTo(tx[i]), $"delivered DIX byte {i} mismatch");
        }

        // ---- 5. networking command channel (host command ring) -------------------------

        // Command / delivery node field offsets (68K DRAM) - spec section 6.
        private const uint NODE_NEXT = 0x00;
        private const uint NODE_OPCODE = 0x0a;
        private const uint NODE_TYPE = 0x14;
        private const uint NODE_DESC_BASE = 0x18;
        private const uint NODE_DESC_HDRL = 0x1e;
        private const uint NODE_DESC_TOTAL = 0x20;

        private const uint HOST_CMD_MAGIC_OFF = 0x18848;
        private const uint HOST_CMD_HEAD_OFF = 0x1884c;
        private const ushort HOST_CMD_MAGIC = 0xAAAF;
        private const uint RXPOOL_COUNT_OFF = 0x188c6;
        private const uint RXPOOL_FREEHEAD_OFF = 0x188ca;
        private const uint HOST_READY_RING_OFF = 0x188d6;

        private const ushort OPCODE_POST_RX_BUFFER = 0x12;

        // Publishes a single command node onto the host command ring (posi magic + chain head).
        private static void PublishCommand(NDBusEthernetIIHle card, uint node)
        {
            card.DebugPokeDramWord(HOST_CMD_MAGIC_OFF, HOST_CMD_MAGIC);
            card.DebugPokeDramLong(HOST_CMD_HEAD_OFF, node);
        }

        [Test]
        public void CommandRing_TransmitNode_DeliversFrameToPeer()
        {
            var wire = new InProcessEthernetWire();
            using var cardA = new NDBusEthernetIIHle(0);
            using var cardB = new NDBusEthernetIIHle(0);
            var epA = wire.CreateEndpoint("A"); epA.Start();
            var epB = wire.CreateEndpoint("B"); epB.Start();
            cardA.AttachNetwork(epA, "in-process");
            cardB.AttachNetwork(epB, "in-process");

            ReleaseFromReset(cardA);
            ReleaseFromReset(cardB);
            byte[] macA = Mac(0xAA), macB = Mac(0xBB);
            cardA.ConfigureStation(macA, false, true);
            cardB.ConfigureStation(macB, false, true);

            byte[] delivered = null;
            cardB.FrameDeliveredToHost += (f, l) => delivered = f;

            // Build a TRANSMIT command node in card A DRAM (dispatched by the verified type==1
            // discriminator; the buffer holds the fully-built 802.3 frame addressed to card B).
            const uint NODE = 0x10000, BUF = 0x10100;
            byte[] frame = Build8023Frame(macB, macA, 50);
            cardA.DebugPokeDramBytes(BUF, frame);
            cardA.DebugPokeDramLong(NODE + NODE_NEXT, 0);
            cardA.DebugPokeDramWord(NODE + NODE_OPCODE, 0);
            cardA.DebugPokeDramLong(NODE + NODE_TYPE, 1);            // type = frame
            cardA.DebugPokeDramLong(NODE + NODE_DESC_BASE, BUF);
            cardA.DebugPokeDramWord(NODE + NODE_DESC_HDRL, 14);
            cardA.DebugPokeDramWord(NODE + NODE_DESC_TOTAL, (ushort)frame.Length);
            PublishCommand(cardA, NODE);

            // Ring the ND->card doorbell (control bit 2) -> ServiceCommandRing dispatches the node.
            cardA.Write(REG_CONTROL, (ushort)(CTRL_INTEN | CTRL_NDINT));
            for (int i = 0; i < 4; i++) cardA.Clock();
            cardB.PollNetwork(); // the frame waits in B's endpoint until B polls (its Clock does it every LanceHostLink.PollIntervalClocks)
            for (int i = 0; i < 4; i++) cardB.Clock();

            Assert.That(cardA.TxPackets, Is.GreaterThanOrEqualTo(1), "TRANSMIT command should transmit a frame");
            Assert.That(delivered, Is.Not.Null, "peer should receive the command-transmitted frame");
            for (int i = 0; i < frame.Length; i++)
                Assert.That(delivered[i], Is.EqualTo(frame[i]), $"delivered byte {i} mismatch");

            // The completed command node must be threaded onto the host ready ring.
            Assert.That(cardA.DebugPeekDramLong(HOST_READY_RING_OFF), Is.EqualTo(NODE),
                "completed command node must be appended to host_ready_ring");
        }

        [Test]
        public void CommandRing_PostRxBuffer_ReceivedFrameLandsInHostBuffer()
        {
            var wire = new InProcessEthernetWire();
            using var cardA = new NDBusEthernetIIHle(0);
            using var cardB = new NDBusEthernetIIHle(0);
            var epA = wire.CreateEndpoint("A"); epA.Start();
            var epB = wire.CreateEndpoint("B"); epB.Start();
            cardA.AttachNetwork(epA, "in-process");
            cardB.AttachNetwork(epB, "in-process");

            ReleaseFromReset(cardA);
            ReleaseFromReset(cardB);
            byte[] macA = Mac(0xAA), macB = Mac(0xBB);
            cardA.ConfigureStation(macA, false, true);
            cardB.ConfigureStation(macB, false, true);

            // Card B posts an RX buffer to the pool via POST-RX-BUFFER (verified opcode 0x12). The
            // received frame must be written into that node's descriptor.base buffer.
            const uint RXNODE = 0x11000, RXBUF = 0x11100;
            cardB.DebugPokeDramLong(RXNODE + NODE_NEXT, 0);
            cardB.DebugPokeDramWord(RXNODE + NODE_OPCODE, (ushort)(OPCODE_POST_RX_BUFFER << 10));
            cardB.DebugPokeDramLong(RXNODE + NODE_DESC_BASE, RXBUF);
            PublishCommand(cardB, RXNODE);
            cardB.Write(REG_CONTROL, (ushort)(CTRL_INTEN | CTRL_NDINT)); // doorbell: POST-RX-BUFFER
            cardB.Clock();

            Assert.That(cardB.DebugPeekDramWord(RXPOOL_COUNT_OFF), Is.EqualTo(1), "POST-RX-BUFFER should enable the pool");
            Assert.That(cardB.DebugPeekDramLong(RXPOOL_FREEHEAD_OFF), Is.EqualTo(RXNODE), "posted buffer should be on the free list");

            // Card A transmits a frame to card B.
            byte[] frame = Build8023Frame(macB, macA, 50);
            Assert.That(cardA.SubmitTransmitFrame(frame, frame.Length), Is.True);
            for (int i = 0; i < 4; i++) cardA.Clock();
            cardB.PollNetwork(); // the frame waits in B's endpoint until B polls (its Clock does it every LanceHostLink.PollIntervalClocks)
            for (int i = 0; i < 4; i++) cardB.Clock();

            // The received frame must have been written into the posted host buffer (zero-copy delivery),
            // and the node threaded onto the ready ring with the SCIP raised.
            byte[] landed = cardB.DebugPeekDramBytes(RXBUF, frame.Length);
            for (int i = 0; i < frame.Length; i++)
                Assert.That(landed[i], Is.EqualTo(frame[i]), $"received frame byte {i} not in host buffer");
            Assert.That(cardB.DebugPeekDramLong(HOST_READY_RING_OFF), Is.EqualTo(RXNODE),
                "delivered node must be appended to host_ready_ring");
            Assert.That(cardB.DebugInterruptAsserted, Is.True, "frame delivery must raise the SCIP interrupt");
        }

        [Test]
        public void CommandRing_ChainedNodes_ThreadedOntoReadyRingInOrderNoCycle()
        {
            // Two TRANSMIT command nodes chained in one doorbell must both complete and land on the
            // host ready ring in submission order, with a clean null-terminated tail (regression guard
            // for the PLANC_APPD tail-append: a bug here self-cycles node->next = node).
            using var card = new NDBusEthernetIIHle(0);
            var wire = new InProcessEthernetWire();
            var ep = wire.CreateEndpoint("solo"); ep.Start();
            card.AttachNetwork(ep, "in-process");
            ReleaseFromReset(card);
            card.ConfigureStation(Mac(0xAA), false, true);

            const uint N1 = 0x12000, B1 = 0x12100, N2 = 0x13000, B2 = 0x13100;
            byte[] f1 = Build8023Frame(Mac(0xBB), Mac(0xAA), 50);
            byte[] f2 = Build8023Frame(Mac(0xCC), Mac(0xAA), 50);

            card.DebugPokeDramBytes(B1, f1);
            card.DebugPokeDramLong(N1 + NODE_NEXT, N2);            // node1 -> node2
            card.DebugPokeDramWord(N1 + NODE_OPCODE, 0);
            card.DebugPokeDramLong(N1 + NODE_TYPE, 1);
            card.DebugPokeDramLong(N1 + NODE_DESC_BASE, B1);
            card.DebugPokeDramWord(N1 + NODE_DESC_TOTAL, (ushort)f1.Length);

            card.DebugPokeDramBytes(B2, f2);
            card.DebugPokeDramLong(N2 + NODE_NEXT, 0);             // node2 -> null
            card.DebugPokeDramWord(N2 + NODE_OPCODE, 0);
            card.DebugPokeDramLong(N2 + NODE_TYPE, 1);
            card.DebugPokeDramLong(N2 + NODE_DESC_BASE, B2);
            card.DebugPokeDramWord(N2 + NODE_DESC_TOTAL, (ushort)f2.Length);

            PublishCommand(card, N1);
            card.Write(REG_CONTROL, (ushort)(CTRL_INTEN | CTRL_NDINT));

            Assert.That(card.DebugPeekDramLong(HOST_READY_RING_OFF), Is.EqualTo(N1), "ready-ring head = first node");
            Assert.That(card.DebugPeekDramLong(N1 + NODE_NEXT), Is.EqualTo(N2), "first node links to second (FIFO order)");
            Assert.That(card.DebugPeekDramLong(N2 + NODE_NEXT), Is.EqualTo(0), "tail must be null-terminated (no cycle)");
            Assert.That(card.DebugPeekDramLong(HOST_CMD_HEAD_OFF), Is.EqualTo(0), "command ring head must be cleared (chain stolen)");
        }
    }
}
