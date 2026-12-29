//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Buses.NDBus.HDLC;
using RetroCore.Common;
using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100.Tests.NDBusDevices;
using static RetroCore.Machines.ND100.Tests.NDBusDevices.HdlcSintranRig;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The HDLC card going from one receive list to another. "If this list change occurs during input
    /// data, it takes too much time to maintain continuously input handling. Therefore, this situation
    /// will give List End interrupt" (ND-12.018.01, page II-3-11, CASE 2). Between two frames the card
    /// follows the pointer without a word.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class HdlcListChangeTests
    {
        private const uint OtherList = 0x3000;
        private const int BlockBytes = 624;         // SINTRAN's receive block, 1160 octal

        // Receiver, receive DMA and the card's DMA interrupt on; of the four reasons for one only List End.
        private static readonly ushort OnlyListEndInterrupts = Oct16("2334");

        private FakeHdlcModem _modem = null!;
        private HdlcSintranRig _card = null!;

        [SetUp]
        public void SetUp()
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            _modem = new FakeHdlcModem();
            _card = new HdlcSintranRig("A", "", _modem);
            _modem.SetLineUp(true);
            _card.SintranStartUp();
        }

        [TearDown]
        public void TearDown()
        {
            _card.Dispose();
        }

        [Test]
        public void AFrameThatRunsOverIntoANewList_GivesListEndInterrupt()
        {
            OneBlockThenANewList();
            Start(OnlyListEndInterrupts);

            _modem.Receive(HdlcLineCodec.Encode(new byte[BlockBytes + 100]));

            Assert.That(TickUntilLevel13(), Is.True, "level 13");
            Assert.That(_card.Rd(RRTS) & (int)RTSBits.ListEnd, Is.Not.Zero, "list end in the status");
            Assert.That(_card.Rd(RRTS) & (int)RTSBits.ListEnd, Is.Zero, "cleared by reading it");
        }

        [Test]
        public void AFrameThatEndsInTheLastBlock_GivesNoListEnd_AndTheNextOneGoesIntoTheNewList()
        {
            OneBlockThenANewList();
            Start(OnlyListEndInterrupts);

            _modem.Receive(HdlcLineCodec.Encode(new byte[] { 1, 2, 3 }));
            _modem.Receive(HdlcLineCodec.Encode(new byte[] { 4, 5 }));
            _card.Tick(20000);

            Assert.That(_card.Mem[OtherList] & KeyMask, Is.EqualTo(KeyFullRx), "the second frame is in the new list");
            Assert.That(_card.Card.DiagReceiverStatus & (int)RTSBits.ListEnd, Is.Zero, "no list end");
            Assert.That(_card.Level(13), Is.False, "no interrupt");
        }

        [Test]
        public void AFrameThatRunsOverIntoTheNextBlockOfTheSameList_GivesNoListEnd()
        {
            _card.PutEntry(RxList, KeyEmptyRx, 0, RxBufBase);
            _card.PutEntry(RxList + 4, KeyEmptyRx, 0, RxBufBase + RxBufWords);
            _card.PutEntry(RxList + 8, KeyEmptyRx, 0, RxBufBase + 2 * RxBufWords);
            Start(OnlyListEndInterrupts);

            _modem.Receive(HdlcLineCodec.Encode(new byte[BlockBytes + 100]));
            _card.Tick(20000);

            Assert.That(_card.Mem[RxList + 4] & KeyMask, Is.EqualTo(KeyFullRx), "the frame went on in the second block");
            Assert.That(_card.Card.DiagReceiverStatus & (int)RTSBits.ListEnd, Is.Zero, "no list end");
            Assert.That(_card.Level(13), Is.False, "no interrupt");
        }

        private void OneBlockThenANewList()
        {
            _card.PutEntry(RxList, KeyEmptyRx, 0, RxBufBase);
            _card.PutEntry(RxList + 4, KeyNewList, 0, OtherList);
            _card.PutEntry(OtherList, KeyEmptyRx, 0, RxBufBase + RxBufWords);
            _card.PutEntry(OtherList + 4, KeyEmptyRx, 0, RxBufBase + 2 * RxBufWords);
        }

        // As SINTRAN's ZSTARC: clear, list pointer, RECEIVER START, then the receive control word.
        private void Start(ushort control)
        {
            _card.Wr(WRTC, Oct16("100"));
            _card.Wr(WDMA, (ushort)RxList);
            _card.Wr(WDCR, Oct16("1000"));
            _card.Wr(WRTC, control);
            if (_card.Level(13)) _card.Ident(13);
            _card.Rd(RRTS);
            _card.Wr(WRTC, control);
        }

        private bool TickUntilLevel13()
        {
            for (int i = 0; i < 20000 && !_card.Level(13); i += 10) _card.Tick(10);
            return _card.Level(13);
        }
    }
}
