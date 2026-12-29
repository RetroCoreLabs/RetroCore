//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Buses.NDBus.HDLC;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using NUnit.Framework;
using static RetroCore.Machines.ND100.Tests.NDBusDevices.HdlcSintranRig;

namespace RetroCore.Machines.ND100.Tests.NDBusDevices
{
    /// <summary>
    /// Defects in the ND HDLC card found by reading its code, each proved by a test that failed
    /// before the fix (DOCS/ND_HDLC_COM5025_REMOVAL_PLAN_2026-12-20.md section 3.5 and 7.2, and two
    /// more found while writing these tests).
    /// </summary>
    /// <remarks>
    /// The card runs with <see cref="FakeHdlcModem"/>, so everything happens on the test thread and
    /// the line bytes are put in by the test.
    /// </remarks>
    [TestFixture]
    public class TestNDHDLCDefects
    {
        private FakeHdlcModem modem = null!;
        private HdlcSintranRig card = null!;

        [SetUp]
        public void SetUp()
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            modem = new FakeHdlcModem();
            card = new HdlcSintranRig("A", "", modem);
            modem.SetLineUp(true);
        }

        [TearDown]
        public void TearDown()
        {
            card?.Dispose();
        }

        /// <summary>
        /// INITIALIZE keeps Displacement 1, Displacement 2 and the maximum receive block length in
        /// DMA module registers 5, 6 and 7, and DUMP REGISTERS gives them back. Register 7 was loaded
        /// with Displacement 2 (copy mistake, DMAEngine.CommandInitialize), so DUMP REGISTERS 7 gave
        /// the wrong word. Which registers the real DMA module uses for these is NOT VERIFIED (no
        /// register map found); this test checks that what INITIALIZE read is what DUMP gives back.
        /// </summary>
        [Test]
        public void Initialize_ThenDumpRegisters5To7_GivesDisplacementsAndMaxReceiveBlockLength()
        {
            uint param = Oct("40000");
            card.Mem[param + 0] = 0;
            card.Mem[param + 1] = 0;
            card.Mem[param + 2] = 0;
            card.Mem[param + 3] = 3;                 // Displacement 1
            card.Mem[param + 4] = 5;                 // Displacement 2
            card.Mem[param + 5] = Oct16("1160");     // maximum receive block length, 624 bytes
            card.Mem[param + 6] = 0;
            card.Wr(WDMA, (ushort)param);
            card.Wr(WDCR, Oct16("400"));             // INITIALIZE

            uint dump = Oct("41000");
            card.Mem[dump + 0] = 5;                  // first register
            card.Mem[dump + 1] = 3;                  // number of registers
            card.Wr(WDMA, (ushort)dump);
            card.Wr(WDCR, Oct16("3000"));            // DUMP REGISTERS

            Assert.That(O(card.Mem[dump + 2]), Is.EqualTo(O(3)), "register 5 = Displacement 1");
            Assert.That(O(card.Mem[dump + 3]), Is.EqualTo(O(5)), "register 6 = Displacement 2");
            Assert.That(O(card.Mem[dump + 4]), Is.EqualTo(O(Oct16("1160"))), "register 7 = maximum receive block length");
        }

        /// <summary>
        /// "The checksum is set to 0 by driver software and set to 102164 by the DMA processor when INITIALIZE
        /// is finished" (ND-12.018.01, the INITIALIZE parameter buffer). The card wrote it only when the word was
        /// 0 already, so a driver that did not clear it first never got 102164 back.
        /// </summary>
        [Test]
        public void Initialize_WritesChecksum102164_WhateverTheWordHeld()
        {
            uint param = Oct("40000");
            for (uint i = 0; i < 6; i++) card.Mem[param + i] = 0;
            card.Mem[param + 5] = Oct16("1160");     // maximum receive block length
            card.Mem[param + 6] = Oct16("1234");     // the driver did not clear the checksum word
            card.Wr(WDMA, (ushort)param);
            card.Wr(WDCR, Oct16("400"));             // INITIALIZE

            Assert.That(O(card.Mem[param + 6]), Is.EqualTo(O(Oct16("102164"))), "checksum written back by INITIALIZE");
        }

        /// <summary>
        /// Load/Dump and Initialize "is started by first writing the least significant 16 bits of a buffer address
        /// to the interface (IOX GP + 15 (octal)) and then writing the two most significant buffer address bits
        /// (bank bits) together with the command bits" (ND-12.018.01 A.5.2). So a command with bank bits 0 works
        /// in bank 0. The card kept the bank of the command before when the bits were 0, so after a LOAD in bank 1 a
        /// DUMP meant for bank 0 went to bank 1. TPE HDLC-MEGALIN's DMA test does a DUMP high in memory and then a
        /// LOAD in bank 0; the LOAD read its header from the wrong bank and filled registers 345-377 with
        /// whatever was there (DOCS/ND_HDLC_COM5025_REMOVAL_PLAN_2026-12-20.md, TPE).
        /// </summary>
        [Test]
        public void LoadThenDumpRegisters_DumpWithBankBitsZero_GoesToBankZero()
        {
            uint load = Bank(1) + Oct("20000");
            card.Mem[load + 0] = Oct16("40");        // first register
            card.Mem[load + 1] = 1;                  // number of registers
            card.Mem[load + 2] = Oct16("1234");
            card.Wr(WDMA, (ushort)(load & 0xFFFF));
            card.Wr(WDCR, (ushort)(Oct16("3400") | 1)); // LOAD REGISTERS, bank 1

            uint dump = Oct("41000");                // bank 0
            card.Mem[dump + 0] = Oct16("40");
            card.Mem[dump + 1] = 1;
            card.Wr(WDMA, (ushort)dump);
            card.Wr(WDCR, Oct16("3000"));            // DUMP REGISTERS, bank 0

            Assert.That(O(card.Mem[dump + 2]), Is.EqualTo(O(Oct16("1234"))), "register 40 dumped to bank 0");
        }

        /// <summary>
        /// Request To Send (the card's RQTS output) follows IOX+13 bit 6 (manual: "cleared by MASTER
        /// CLEAR and by DEVICE CLEAR"; RQTS logic ND-12.018.01 page A-19). The DMA DEVICE CLEAR
        /// cleared the control register but never recomputed RQTS ("//TODO: FIX ? UpdateRQTS();" in
        /// DMAEngine.CommandDeviceClear), so the modem line stayed ON after the clear.
        /// </summary>
        [Test]
        public void DmaDeviceClear_TurnsRequestToSendOff()
        {
            modem.SetSignalDetector(true);           // RQTS needs SD on (full duplex NOR gate, page A-19)
            card.Wr(WTTC, Oct16("100"));             // IOX+13: request to send
            Assert.That(modem.RequestToSend, Is.True, "IOX+13 bit 6 turns RQTS on");

            card.Wr(WDCR, 0);                        // DMA DEVICE CLEAR
            Assert.That(modem.RequestToSend, Is.False, "after DEVICE CLEAR the control bit is 0, so RQTS is off");
        }

        /// <summary>
        /// Attaching another modem to the card (ConnectionManager's line hand-over,
        /// IStreamDevice.AttachModem) built a NEW DMA engine: the INITIALIZE parameters and the
        /// receive list SINTRAN gave the card were gone, so frames on the new line went nowhere, and
        /// the old engine's receive buffer (rented from ArrayPool) was never given back.
        /// </summary>
        [Test]
        public void AttachModem_AfterReceiverStart_FramesOnTheNewLineStillLandInTheRing()
        {
            card.SintranStartUp();
            card.SintranReceiverStart();
            card.Wr(WRTC, Oct16("1734"));
            if (card.Level(13)) card.Ident(13);
            card.Rd(RRTS);
            card.Wr(WRTC, Oct16("1734"));

            var second = new FakeHdlcModem();
            ((IStreamDevice)card.Card).AttachModem(second);
            second.SetLineUp(true);

            byte[] payload = { 1, 2, 3, 4, 5 };
            second.Receive(HdlcLineCodec.Encode(payload));
            Assert.That(TickUntil(() => card.Level(13), 20000), Is.True, "the frame from the new line raises level 13");
            card.Ident(13);
            card.Rd(RRTS);

            var keys = new List<ushort>();
            Assert.That(card.TakeFrame(keys), Is.EqualTo(payload), "the frame stands in SINTRAN's receive ring");
        }

        /// <summary>
        /// A modem that is already up when it is plugged into the card (ConnectionManager starts the
        /// TCP modem before it attaches it, the path "device add HDLC n --listen= / --connect=" takes)
        /// raised its signals before the card listened. The card kept reading data set ready and the
        /// signal detector as OFF: measured 2026-12-23 on a running D100 and D103, receiver status
        /// 0o4 / 0o14 with the line up. The card must take the modem's levels as they are when it is
        /// attached.
        /// </summary>
        [Test]
        public void AttachModem_ModemAlreadyUp_CardReadsDataSetReadyAndCarrier()
        {
            // SINTRAN has started the card: data terminal ready is on (receiver control word 1734),
            // and the modem answers that with data set ready.
            card.SintranStartUp();
            card.SintranReceiverStart();
            card.Wr(WRTC, Oct16("1734"));

            var second = new FakeHdlcModem();
            second.SetDSR(true);
            second.SetSignalDetector(true);
            second.SetLineUp(true);

            ((IStreamDevice)card.Card).AttachModem(second);

            ushort status = card.Rd(RRTS);
            Assert.That(status & (ushort)RTSBits.DataSetReady, Is.Not.EqualTo(0), $"data set ready in IOX+10, read {O(status)}");
            Assert.That(status & (ushort)RTSBits.SignalDetector, Is.Not.EqualTo(0), $"signal detector in IOX+10, read {O(status)}");

            ushort txStatus = card.Rd(RTTS);
            Assert.That(txStatus & (ushort)TTSBits.ReadyForSending, Is.Not.EqualTo(0), $"ready for sending in IOX+12, read {O(txStatus)}");
        }

        /// <summary>
        /// The line drops (the TCP connection is gone, so the modem's carrier goes off). With
        /// SINTRAN's receiver control word 1734 (modem status change interrupt enabled, bit 7:
        /// "interrupt on level 13 when one or more of the Data Communication Equipment status signals
        /// connected to the receiver changed to a state different from the last reading (SD, DS/I,
        /// RI)", ND-12.018.01) the card must ask for level 13, and the next read of IOX+10 must show
        /// the signal detector off. And the same when the carrier comes back.
        /// </summary>
        [Test]
        public void CarrierDropsAndReturns_RaisesLevel13EachTime_AndReceiverStatusFollows()
        {
            modem.SetDSR(true);
            modem.SetSignalDetector(true);
            card.SintranStartUp();
            card.SintranReceiverStart();
            card.Wr(WRTC, Oct16("1734"));
            if (card.Level(13)) card.Ident(13);
            ushort up = card.Rd(RRTS);
            Assert.That(up & (ushort)RTSBits.SignalDetector, Is.Not.EqualTo(0), $"carrier on before the drop, read {O(up)}");
            card.Wr(WRTC, Oct16("1734"));
            Assert.That(card.Level(13), Is.False, "nothing changed since the last read: no interrupt");

            modem.SetSignalDetector(false);          // the line drops
            Assert.That(card.Level(13), Is.True, "carrier off raises level 13");
            card.Ident(13);
            ushort down = card.Rd(RRTS);
            Assert.That(down & (ushort)RTSBits.SignalDetector, Is.EqualTo(0), $"carrier off in IOX+10, read {O(down)}");
            Assert.That(down & (ushort)RTSBits.DataSetReady, Is.Not.EqualTo(0), $"data set ready stays on, read {O(down)}");

            card.Wr(WRTC, Oct16("1734"));            // IDENT cleared the interrupt enable; SINTRAN writes it again
            Assert.That(card.Level(13), Is.False, "nothing changed since the last read: no interrupt");

            modem.SetSignalDetector(true);           // the line is back
            Assert.That(card.Level(13), Is.True, "carrier on raises level 13");
            card.Ident(13);
            ushort back = card.Rd(RRTS);
            Assert.That(back & (ushort)RTSBits.SignalDetector, Is.Not.EqualTo(0), $"carrier on in IOX+10, read {O(back)}");
        }

        /// <summary>
        /// The signal detector is an input of the request-to-send gate (ND-12.018.01 page A-19): with
        /// the control bit set, RQTS is on only while the signal detector is on. The gate was only
        /// worked out when the control register was written, so a carrier that came or went afterwards
        /// left RQTS as it was.
        /// </summary>
        [Test]
        public void RequestToSend_FollowsTheCarrier_WhenTheControlBitIsSet()
        {
            card.Wr(WTTC, Oct16("100"));             // IOX+13: request to send, carrier still off
            Assert.That(modem.RequestToSend, Is.False, "no carrier: RQTS off");

            modem.SetSignalDetector(true);
            Assert.That(modem.RequestToSend, Is.True, "carrier on: RQTS on");

            modem.SetSignalDetector(false);
            Assert.That(modem.RequestToSend, Is.False, "carrier off again: RQTS off");
        }

        /// <summary>
        /// One stray byte between two flags (7E 01 7E) is a frame too short to hold a checksum. The
        /// receiver got null for its bytes and dereferenced it, and the NullReferenceException left
        /// the card's Clock() (only InvalidOperationException was caught): line noise stopped the
        /// machine. It must be counted as a bad frame and dropped, and the next frame must arrive.
        /// </summary>
        [Test]
        public void TooShortFrameFromTheLine_CountedAsBad_NoException_NextFrameArrives()
        {
            StartReceiving();

            modem.Receive(new byte[] { 0x7E, 0x01, 0x7E });
            Assert.DoesNotThrow(() => card.Tick(2000), "a 1-byte frame from the line must not stop the card");
            Assert.That(card.Card.DiagFramesBadFcs, Is.EqualTo(1), "the short frame is counted as a bad frame");

            byte[] payload = { 9, 8, 7 };
            modem.Receive(HdlcLineCodec.Encode(payload));
            Assert.That(TickUntil(() => card.Level(13), 20000), Is.True, "the next frame raises level 13");
            card.Ident(13);
            card.Rd(RRTS);
            var keys = new List<ushort>();
            Assert.That(card.TakeFrame(keys), Is.EqualTo(payload), "the next frame arrives whole");
        }

        /// <summary>
        /// A frame of 1023 bytes (1025 with its checksum) is more than the card's 1024-byte receive
        /// frame buffer takes. The frame code threw InvalidOperationException (HDLCFrame.AddByte);
        /// the receiver caught it and dropped the frame without counting it. It must be counted and
        /// dropped like a bad checksum (no receive block used), and the next frame must arrive.
        /// </summary>
        [Test]
        public void FrameTooLongFromTheLine_CountedAndDropped_NoBlockUsed_NextFrameArrives()
        {
            StartReceiving();

            byte[] tooLong = new byte[MaxFrame + 1];
            for (int i = 0; i < tooLong.Length; i++) tooLong[i] = (byte)i;
            modem.Receive(HdlcLineCodec.Encode(tooLong));
            Assert.DoesNotThrow(() => card.Tick(4000));
            Assert.That(card.Card.DiagFramesTooLong, Is.EqualTo(1), "the frame that is too long is counted");
            Assert.That(card.Level(13), Is.False, "no interrupt for a dropped frame");
            Assert.That(O(card.Mem[RxList]), Is.EqualTo(O(KeyEmptyRx)), "no receive block used");

            byte[] payload = { 4, 5, 6 };
            modem.Receive(HdlcLineCodec.Encode(payload));
            Assert.That(TickUntil(() => card.Level(13), 20000), Is.True, "the next frame raises level 13");
            card.Ident(13);
            card.Rd(RRTS);
            var keys = new List<ushort>();
            Assert.That(card.TakeFrame(keys), Is.EqualTo(payload), "the next frame arrives whole");
        }

        /// <summary>
        /// A frame with a bad checksum uses no receive block (the receiver drops it). The receiver moved on to the next receive block after ANY complete frame,
        /// dropped or not, so the next good frame went into block 2 while SINTRAN, which takes the
        /// ring in order, waited on block 1, still empty.
        /// </summary>
        [Test]
        public void BadChecksumFrame_UsesNoBlock_NextFrameGoesIntoTheFirstBlock()
        {
            StartReceiving();

            byte[] bad = HdlcLineCodec.Encode(new byte[] { 1, 2, 3, 4 });
            bad[2] ^= 0x01;                          // a payload byte changed on the line (not 7E/7D)
            modem.Receive(bad);
            card.Tick(2000);
            Assert.That(card.Card.DiagFramesBadFcs, Is.EqualTo(1), "the frame is counted as bad");
            Assert.That(card.Level(13), Is.False, "no interrupt for a dropped frame");

            byte[] payload = { 7, 7, 7 };
            modem.Receive(HdlcLineCodec.Encode(payload));
            Assert.That(TickUntil(() => card.Level(13), 20000), Is.True, "the good frame raises level 13");
            card.Ident(13);
            card.Rd(RRTS);
            Assert.That(O(card.Mem[RxList]), Is.EqualTo(O(KeyFullRx | KeyRsom | KeyReom)), "the good frame is in the FIRST block");
            var keys = new List<ushort>();
            Assert.That(card.TakeFrame(keys), Is.EqualTo(payload));
        }

        /// <summary>
        /// Two bytes between the flags that are a good checksum of nothing: no data for a receive
        /// block. It crashed the card (NullReferenceException out of Clock); now it is dropped and
        /// counted, and the next frame goes into the first block.
        /// </summary>
        [Test]
        public void EmptyFrameWithGoodChecksum_DroppedAndCounted_NextFrameGoesIntoTheFirstBlock()
        {
            StartReceiving();

            modem.Receive(HdlcLineCodec.Encode(Array.Empty<byte>()));
            Assert.DoesNotThrow(() => card.Tick(2000));
            Assert.That(card.Card.DiagFramesEmpty, Is.EqualTo(1), "the empty frame is counted");
            Assert.That(card.Level(13), Is.False, "no interrupt for a dropped frame");

            byte[] payload = { 1 };
            modem.Receive(HdlcLineCodec.Encode(payload));
            Assert.That(TickUntil(() => card.Level(13), 20000), Is.True);
            card.Ident(13);
            card.Rd(RRTS);
            Assert.That(O(card.Mem[RxList]), Is.EqualTo(O(KeyFullRx | KeyRsom | KeyReom)), "the frame is in the FIRST block");
        }

        /// <summary>
        /// The worst case on the line (section 7.2, nd100x c35220b): 1022 frame bytes that are all
        /// 0x7E, every one escaped, 2050 line bytes. Received whole, in two receive blocks.
        /// </summary>
        [Test]
        public void LargestFrameAllFlagBytes_FromTheLine_ArrivesWhole()
        {
            StartReceiving();

            byte[] payload = new byte[MaxFrame];
            Array.Fill(payload, (byte)0x7E);
            byte[] line = HdlcLineCodec.Encode(payload);
            Assert.That(line.Length, Is.GreaterThanOrEqualTo(2048), "nearly every line byte is escaped");
            modem.Receive(line);

            Assert.That(TickUntil(() => card.Level(13), 20000), Is.True, "the frame raises level 13");
            card.Ident(13);
            card.Rd(RRTS);
            var keys = new List<ushort>();
            Assert.That(card.TakeFrame(keys), Is.EqualTo(payload), "1022 bytes of 0x7E arrive whole");
            Assert.That(keys.Count, Is.EqualTo(2), "two receive blocks of at most 624 bytes");
        }

        /// <summary>The same worst case sent by the card: 2050 line bytes, decoded back to the 1022 bytes.</summary>
        [Test]
        public void LargestFrameAllFlagBytes_SentByTheCard_GoesOutWhole()
        {
            StartReceiving();

            byte[] payload = new byte[MaxFrame];
            Array.Fill(payload, (byte)0x7E);
            ushort[] lows = card.SintranPutSendList(payload, MaxFrame);
            card.Wr(WTTC, Oct16("1134"));
            Assert.That(TickUntil(() => card.Level(12), 20000), Is.True, "the send raises level 12");
            card.Ident(12);
            Assert.That(O(card.Rd(RTTS)), Is.EqualTo(O(Oct16("7505"))), "+12 after the send");
            Assert.That(O(card.SendKey(0)), Is.EqualTo(O(KeySent | lows[0])), "send key written back");

            var codec = new HdlcLineCodec();
            codec.Feed(modem.Sent.ToArray());
            Assert.That(codec.BadCrcFrames, Is.EqualTo(0));
            Assert.That(codec.Frames.Count, Is.EqualTo(1), "one frame on the line");
            Assert.That(codec.Frames.Dequeue(), Is.EqualTo(payload), "1022 bytes of 0x7E go out whole");
            Assert.That(modem.Sent.Count, Is.EqualTo(HdlcLineCodec.Encode(payload).Length), "worst-case line length");
        }

        /// <summary>
        /// A send list of more than 1022 bytes threw InvalidOperationException out of the card's
        /// Clock() (HDLCFrame.CreateFrame) and stopped the emulator. The real card's sender has no
        /// length limit, so the frame goes out whole (Ronny's choice, 2026-12-21); the receiving
        /// card drops and counts it (FrameTooLongFromTheLine_*). SINTRAN sees a normal send.
        /// </summary>
        [Test]
        public void SendListLongerThanTheLineLimit_GoesOutWhole_SintranSeesANormalSend()
        {
            StartReceiving();

            byte[] payload = new byte[1100];
            for (int i = 0; i < payload.Length; i++) payload[i] = (byte)(i * 7);
            ushort[] lows = null!;
            Assert.DoesNotThrow(() => lows = card.SintranPutSendList(payload, 600), "two blocks, 600 + 500 bytes");
            card.Wr(WTTC, Oct16("1134"));
            Assert.DoesNotThrow(() => TickUntil(() => card.Level(12), 20000), "the send must not stop the card");
            Assert.That(card.Level(12), Is.True, "the send raises level 12");
            card.Ident(12);
            Assert.That(O(card.Rd(RTTS)), Is.EqualTo(O(Oct16("7505"))), "+12 after the send");
            for (int e = 0; e < lows.Length; e++)
            {
                Assert.That(O(card.SendKey(e)), Is.EqualTo(O(KeySent | lows[e])), $"send key {e} written back");
            }

            var codec = new HdlcLineCodec();
            codec.Feed(modem.Sent.ToArray());
            Assert.That(codec.BadCrcFrames, Is.EqualTo(0));
            Assert.That(codec.Frames.Count, Is.EqualTo(1), "one frame on the line");
            Assert.That(codec.Frames.Dequeue(), Is.EqualTo(payload), "all 1100 bytes go out");
        }

        /// <summary>SINTRAN's start-up and receiver set-up, interrupts from it answered.</summary>
        /// <summary>
        /// Two frames that share one flag: the closing flag of the first is the opening flag of the second
        /// (7E A.. 7E B.. 7E). RFC 1662 section 3.1 allows this ("only one Flag Sequence is required between two
        /// frames"). The receiver reset its frame state to "waiting for a flag" after each frame, so the second
        /// frame's bytes were thrown away until the closing flag, which then opened a frame that never came:
        /// the second frame was lost. RetroCore's own sender and nd100x always write both flags, so this shows
        /// only with a peer that shares them (which peers do: NOT VERIFIED).
        /// </summary>
        [Test]
        public void TwoFramesSharingOneFlag_BothArrive()
        {
            StartReceiving();

            byte[] first = { 1, 2, 3 };
            byte[] second = { 4, 5, 6, 7 };
            byte[] a = HdlcLineCodec.Encode(first);
            byte[] b = HdlcLineCodec.Encode(second);
            byte[] line = new byte[a.Length + b.Length - 1];
            Array.Copy(a, line, a.Length);
            Array.Copy(b, 1, line, a.Length, b.Length - 1); // drop the second frame's own opening flag
            modem.Receive(line);

            var keys = new List<ushort>();
            Assert.That(TickUntil(() => card.Level(13), 20000), Is.True, "level 13 for the first frame");
            card.Ident(13);
            card.Rd(RRTS);
            Assert.That(card.TakeFrame(keys), Is.EqualTo(first), "first frame");
            card.Wr(WRTC, Oct16("1734"));

            TickUntil(() => card.Level(13), 20000);
            if (card.Level(13)) card.Ident(13);
            card.Rd(RRTS);
            Assert.That(card.TakeFrame(keys), Is.EqualTo(second), "second frame, which shared the first frame's closing flag");
        }

        /// <summary>
        /// The receiver's status word carries the modem's signal detector (SD) and data set ready (DSR) as the
        /// modem has them. The receive path forced both ON whenever it set a status flag (a block or frame end),
        /// so with the lines off the debugger view showed them on. SINTRAN never saw it, because the IOX+10
        /// read latches both from the modem afresh; here the word is read without that latch.
        /// </summary>
        [Test]
        public void ReceivedFrame_ModemLinesStayAsTheModemHasThem()
        {
            StartReceiving();
            modem.Receive(HdlcLineCodec.Encode(new byte[] { 1, 2, 3 }));
            Assert.That(TickUntil(() => card.Level(13), 20000), Is.True, "level 13 for the frame");

            // DSR is on here for a real reason: the card wires its own DTR (which SINTRAN's IOX+11 turns on) to
            // the modem's DSR (NDBusHDLC.Modem_OnDataTerminalReady). SD stays off, as the modem has it.
            int status = card.Card.DiagReceiverStatus;
            Assert.That(status & (int)RTSBits.SignalDetector, Is.Zero, "SD stays as the modem has it: off");
            Assert.That((status & (int)RTSBits.DataSetReady) != 0, Is.EqualTo(modem.DataSetReady), "DSR as the modem has it");
        }

        /// <summary>
        /// A receive list entry with key 3000 (new list pointer) "does not define a data block. Instead the list
        /// entry in word 3 and 4 contains the address to a new list ... taken as a new list pointer and the
        /// receive procedure continues" (ND-12.018.01, receiver list, CASE 2). The card went back to entry 0 of
        /// the SAME list instead and never read the address. SINTRAN's lists end with an entry that points back
        /// to their own start (S3VS-6.SYMB 045736: NLP;0;0;HILI1), so SINTRAN never saw it; a list that points
        /// to another list lost its second frame (the first list's only block was full).
        /// </summary>
        [Test]
        public void ReceiveListEntryNewListPointer_GoesOnInTheListItPointsTo()
        {
            uint listA = RxList;
            uint listB = Oct("130000");
            card.SintranStartUp();
            card.PutEntry(listA, KeyEmptyRx, 0, RxBufBase);
            card.PutEntry(listA + 4, KeyNewList, 0, listB);
            card.PutEntry(listB, KeyEmptyRx, 0, RxBufBase + RxBufWords);
            card.PutEntry(listB + 4, KeyEmptyRx, 0, RxBufBase + 2 * RxBufWords);
            card.PutEntry(listB + 8, KeyNewList, 0, listB);
            card.Wr(WRTC, Oct16("100"));
            card.Wr(WDMA, (ushort)listA);
            card.Wr(WDCR, Oct16("1000"));            // RECEIVER START, bank 0
            card.Wr(WRTC, Oct16("1734"));
            if (card.Level(13)) card.Ident(13);      // as StartReceiving: the start's own interrupt
            card.Rd(RRTS);
            card.Wr(WRTC, Oct16("1734"));

            modem.Receive(HdlcLineCodec.Encode(new byte[] { 1, 2, 3 }));
            Assert.That(TickUntil(() => card.Level(13), 20000), Is.True, "level 13 for frame 1");
            card.Ident(13);
            card.Rd(RRTS);
            card.Wr(WRTC, Oct16("1734"));
            Assert.That(O(card.Mem[listA] & KeyMask), Is.EqualTo(O(KeyFullRx)), "frame 1 in list A, entry 0");

            modem.Receive(HdlcLineCodec.Encode(new byte[] { 4, 5, 6, 7 }));
            Assert.That(TickUntil(() => card.Level(13), 20000), Is.True, "level 13 for frame 2");
            Assert.That(O(card.Mem[listB] & KeyMask), Is.EqualTo(O(KeyFullRx)), "frame 2 in list B, entry 0");
            Assert.That(card.Mem[listB + 1], Is.EqualTo(4), "frame 2's byte count in list B, entry 0");
        }

        private void StartReceiving()
        {
            card.SintranStartUp();
            card.SintranReceiverStart();
            card.Wr(WRTC, Oct16("1734"));
            if (card.Level(13)) card.Ident(13);
            card.Rd(RRTS);
            card.Wr(WRTC, Oct16("1734"));
        }

        private bool TickUntil(Func<bool> condition, int maxTicks)
        {
            for (int i = 0; i < maxTicks; i += 10)
            {
                if (condition()) return true;
                card.Tick(10);
            }
            return condition();
        }
    }
}
