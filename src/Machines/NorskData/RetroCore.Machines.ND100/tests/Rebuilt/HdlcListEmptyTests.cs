//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Buses.NDBus.HDLC;
using RetroCore.Common;
using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100.Tests.NDBusDevices;
using static RetroCore.Machines.ND100.Tests.NDBusDevices.HdlcSintranRig;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The HDLC card with no free receive block left. "Enable Receiver DMA ... is cleared by MASTER
    /// CLEAR and by a 'List Empty' key during DMA operation" (ND-12.018.01, receiver transfer control
    /// register, bit 3): the receiver stands still until the driver starts it with a new list, as
    /// SINTRAN does (MP-P2-HDLC-DRIV.NPL, HIINT to ZSTARC).
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class HdlcListEmptyTests
    {
        private FakeHdlcModem _modem = null!;
        private HdlcSintranRig _card = null!;

        [SetUp]
        public void SetUp()
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            _modem = new FakeHdlcModem();
            _card = new HdlcSintranRig("A", "", _modem);
            _modem.SetLineUp(true);

            // One free block; the entry after it has not been given to the card.
            _card.SintranStartUp();
            _card.PutEntry(RxList, KeyEmptyRx, 0, RxBufBase);
            _card.PutEntry(RxList + 4, 0, 0, 0);
            Start(RxList);
        }

        [TearDown]
        public void TearDown()
        {
            _card.Dispose();
        }

        [Test]
        public void TheLastBlockUsed_GivesListEmpty_AndTurnsReceiveDmaOff()
        {
            Assert.That(ReceiveDmaIsOn, Is.True, "on after the start");

            _modem.Receive(HdlcLineCodec.Encode(new byte[] { 1, 2, 3 }));
            Assert.That(TickUntilLevel13(), Is.True, "the frame raises level 13");

            Assert.That(_card.Mem[RxList] & KeyMask, Is.EqualTo(KeyFullRx), "the frame is in the block");
            Assert.That(_card.Card.DiagReceiverStatus & (int)RTSBits.ListEmpty, Is.Not.Zero, "list empty");
            Assert.That(_card.Card.DiagReceiverStatus & (int)RTSBits.ReceiverActive, Is.Zero, "the receiver stands still");
            Assert.That(ReceiveDmaIsOn, Is.False, "receive DMA is off");
        }

        [Test]
        public void AfterListEmpty_NoBlockIsUsed_BeforeTheDriverStartsTheReceiverAgain()
        {
            _modem.Receive(HdlcLineCodec.Encode(new byte[] { 1, 2, 3 }));
            Assert.That(TickUntilLevel13(), Is.True, "level 13 for the first frame");
            _card.Ident(13);
            _card.Rd(RRTS);

            // The driver frees the next entry but has not started the receiver yet.
            _card.PutEntry(RxList + 4, KeyEmptyRx, 0, RxBufBase + RxBufWords);
            _modem.Receive(HdlcLineCodec.Encode(new byte[] { 4, 5 }));
            _card.Tick(20000);
            Assert.That(_card.Mem[RxList + 4] & KeyMask, Is.EqualTo(KeyEmptyRx), "the free entry is left alone");
            Assert.That(_card.Level(13), Is.False, "and nothing is reported");

            Start(RxList + 4);
            if (!TickUntilLevel13())
            {
                // The frame that came meanwhile was lost, as on the line; the other side sends it again.
                _modem.Receive(HdlcLineCodec.Encode(new byte[] { 4, 5 }));
                Assert.That(TickUntilLevel13(), Is.True, "level 13 after the new start");
            }

            Assert.That(_card.Mem[RxList + 4] & KeyMask, Is.EqualTo(KeyFullRx), "received after the new start");
            Assert.That(_card.Mem[RxList + 5], Is.EqualTo(2), "both bytes");
        }

        [Test]
        public void ASecondFrameAlreadyInTheCard_WaitsForTheNewStart()
        {
            // Both frames come from the line in one go, and there is one free block.
            byte[] first = HdlcLineCodec.Encode(new byte[] { 1, 2, 3 });
            byte[] second = HdlcLineCodec.Encode(new byte[] { 4, 5 });
            byte[] both = new byte[first.Length + second.Length];
            first.CopyTo(both, 0);
            second.CopyTo(both, first.Length);
            _modem.Receive(both);
            Assert.That(TickUntilLevel13(), Is.True, "level 13 for the first frame");
            _card.Ident(13);
            _card.Rd(RRTS);

            _card.PutEntry(RxList + 4, KeyEmptyRx, 0, RxBufBase + RxBufWords);
            _card.Tick(20000);
            Assert.That(_card.Mem[RxList + 4] & KeyMask, Is.EqualTo(KeyEmptyRx), "the free entry is left alone");
            Assert.That(_card.Level(13), Is.False, "and nothing is reported");

            Start(RxList + 4);
            Assert.That(TickUntilLevel13(), Is.True, "level 13 for the second frame");
            Assert.That(_card.Mem[RxList + 4] & KeyMask, Is.EqualTo(KeyFullRx), "received after the new start");
            Assert.That(_card.Mem[RxList + 5], Is.EqualTo(2), "both bytes");
        }

        private bool ReceiveDmaIsOn => (_card.Card.DiagReceiverControl & (int)RTCBits.EnableReceiverDMA) != 0;

        // As SINTRAN's ZSTARC: clear, list pointer, RECEIVER START, then the receive control word.
        private void Start(uint list)
        {
            _card.Wr(WRTC, Oct16("100"));
            _card.Wr(WDMA, (ushort)list);
            _card.Wr(WDCR, Oct16("1000"));
            _card.Wr(WRTC, Oct16("1734"));
            if (_card.Level(13)) _card.Ident(13);
            _card.Rd(RRTS);
            _card.Wr(WRTC, Oct16("1734"));
        }

        private bool TickUntilLevel13()
        {
            for (int i = 0; i < 20000 && !_card.Level(13); i += 10) _card.Tick(10);
            return _card.Level(13);
        }
    }
}
