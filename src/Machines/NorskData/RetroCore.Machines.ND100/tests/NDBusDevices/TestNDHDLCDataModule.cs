//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using NUnit.Framework;
using static RetroCore.Machines.ND100.Tests.NDBusDevices.HdlcSintranRig;

namespace RetroCore.Machines.ND100.Tests.NDBusDevices
{
    /// <summary>
    /// The ND HDLC card's data module registers as SINTRAN and the DMA commands see them: the
    /// offsets IOX+1 to IOX+7, DUMP DATA MODULE, the receive status byte, the status bits the
    /// data module puts in IOX+10 and IOX+12.
    /// </summary>
    /// <remarks>
    /// These were the COM5025 chip's registers (the data module's MPCC). The card no longer uses
    /// the chip model; a small block of signals does the work (Emulated.HW/ND/CPU/NDBUS/HDLC/
    /// HdlcSignals.cs, DOCS/ND_HDLC_COM5025_REMOVAL_PLAN_2026-12-20.md section 4). These values
    /// were measured on the card WITH the chip and are the same without it.
    /// </remarks>
    [TestFixture]
    public class TestNDHDLCDataModule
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

        [Test]
        public void NewCard_DataModuleStatus()
        {
            // Measured on today's code: +12 = 000100, Ready For Sending (bit 6) from the modem's
            // clear-to-send, which the fake modem raises when the line comes up. Transmit buffer
            // empty (bit 0) is NOT set on a new card: the chip is never reset at power-on, only by
            // DMA DEVICE CLEAR (see DmaDeviceClear_ClearsModeSyncAndTransmitControl). What the real
            // card shows here is NOT VERIFIED.
            Assert.That(O(card.Rd(RTTS) & 0xFF), Is.EqualTo(O(Oct16("100"))), "+12 low byte after power-on: ready for sending only");
            Assert.That(O(card.Rd(RRTS) & 0xFF), Is.EqualTo(O(0)), "+10 low byte after power-on");
        }

        [Test]
        public void WriteOnlyOffsets_And_Iox0_ReadZero_OnANewCard()
        {
            Assert.That(O(card.Rd(RRDR)), Is.EqualTo(O(0)), "IOX+0 on a new card");
            Assert.That(O(card.Rd(WPCR)), Is.EqualTo(O(0)), "IOX+1 is write-only");
            Assert.That(O(card.Rd(WSAR)), Is.EqualTo(O(0)), "IOX+3 is write-only");
            Assert.That(O(card.Rd(WTDR)), Is.EqualTo(O(0)), "IOX+5 is write-only");
            Assert.That(O(card.Rd(WTCR)), Is.EqualTo(O(0)), "IOX+7 is write-only");
            Assert.That(O(card.Rd(WRTC)), Is.EqualTo(O(0)), "IOX+11 is write-only");
            Assert.That(O(card.Rd(WTTC)), Is.EqualTo(O(0)), "IOX+13 is write-only");
            Assert.That(O(card.Rd(WDCR)), Is.EqualTo(O(0)), "IOX+17 is write-only");
        }

        [Test]
        public void Iox1AndIox3_AreKept_ForDumpDataModule()
        {
            card.Wr(WPCR, Oct16("123"));
            card.Wr(WSAR, Oct16("345"));

            uint dump = Oct("42000");
            card.Wr(WDMA, (ushort)dump);
            card.Wr(WDCR, Oct16("2400"));            // DUMP DATA MODULE

            Assert.That(O(card.Mem[dump + 0]), Is.EqualTo(O(Oct16("123"))), "word 1: parameter control (mode) from IOX+1");
            Assert.That(O(card.Mem[dump + 1]), Is.EqualTo(O(Oct16("345"))), "word 2: sync/address from IOX+3");
        }

        [Test]
        public void Initialize_ModeSyncLength_InDumpDataModule()
        {
            uint param = Oct("40000");
            card.Mem[param + 0] = Oct16("22");        // parameter control
            card.Mem[param + 1] = Oct16("176");       // sync/address
            card.Mem[param + 2] = Oct16("40");        // character length
            card.Mem[param + 5] = Oct16("1160");
            card.Wr(WDMA, (ushort)param);
            card.Wr(WDCR, Oct16("400"));              // INITIALIZE

            uint dump = Oct("42000");
            card.Wr(WDMA, (ushort)dump);
            card.Wr(WDCR, Oct16("2400"));             // DUMP DATA MODULE

            Assert.That(O(card.Mem[dump + 0]), Is.EqualTo(O(Oct16("22"))), "word 1: parameter control from INITIALIZE");
            Assert.That(O(card.Mem[dump + 1]), Is.EqualTo(O(Oct16("176"))), "word 2: sync/address from INITIALIZE");
            Assert.That(O(card.Mem[dump + 2]), Is.EqualTo(O(Oct16("40"))), "word 3: character length from INITIALIZE");
            Assert.That(O(card.Mem[dump + 3]), Is.EqualTo(O(0)), "word 4: receive status");
            Assert.That(O(card.Mem[dump + 4]), Is.EqualTo(O(0)), "word 5: transmit status/control");
        }

        [Test]
        public void Iox4Read_GivesZero_AndClearsTheCharacterLength()
        {
            uint param = Oct("40000");
            card.Mem[param + 2] = Oct16("40");
            card.Mem[param + 5] = Oct16("1160");
            card.Wr(WDMA, (ushort)param);
            card.Wr(WDCR, Oct16("400"));

            Assert.That(O(card.Rd(RCHL)), Is.EqualTo(O(0)), "IOX+4 reads 0");

            uint dump = Oct("42000");
            card.Wr(WDMA, (ushort)dump);
            card.Wr(WDCR, Oct16("2400"));
            Assert.That(O(card.Mem[dump + 2]), Is.EqualTo(O(0)), "after IOX+4 the character length is 0");
        }

        [Test]
        public void Iox7_ReadBackOnIox6_WithBit7AsZero()
        {
            card.Wr(WTCR, Oct16("374"));              // all but the two lowest (start/end of message) bits
            Assert.That(O(card.Rd(RTSR)), Is.EqualTo(O(Oct16("174"))), "IOX+6 gives IOX+7 back, bit 7 reads 0");
        }

        [Test]
        public void DmaDeviceClear_ClearsModeSyncAndTransmitControl()
        {
            card.Wr(WPCR, Oct16("123"));
            card.Wr(WSAR, Oct16("345"));
            card.Wr(WTCR, Oct16("74"));
            card.Wr(WDCR, 0);                         // DMA DEVICE CLEAR

            Assert.That(O(card.Rd(RTSR)), Is.EqualTo(O(0)), "transmit control cleared");
            uint dump = Oct("42000");
            card.Wr(WDMA, (ushort)dump);
            card.Wr(WDCR, Oct16("2400"));
            Assert.That(O(card.Mem[dump + 0]), Is.EqualTo(O(0)), "mode cleared");
            Assert.That(O(card.Mem[dump + 1]), Is.EqualTo(O(0)), "sync cleared");
            Assert.That(O(card.Rd(RTTS) & 1), Is.EqualTo(O(1)), "transmit buffer empty again");
        }

        [Test]
        public void TransmitterActive_FollowsIox13Bit2()
        {
            card.Wr(WTTC, Oct16("4"));
            Assert.That(card.Rd(RTTS) & 4, Is.EqualTo(4), "+12 bit 2 on with IOX+13 bit 2");
            card.Wr(WTTC, 0);
            Assert.That(card.Rd(RTTS) & 4, Is.EqualTo(0), "+12 bit 2 off with IOX+13 bit 2 off");
        }

        [Test]
        public void ReceiverActive_FollowsReceiverStart_AndFallsWithIox11Bit2()
        {
            card.SintranStartUp();
            card.SintranReceiverStart();
            Assert.That(card.Rd(RRTS) & 4, Is.EqualTo(4), "RECEIVER START sets +10 bit 2");
            card.Wr(WRTC, Oct16("100"));               // receive enable off
            // RetroCore rule (section 3.4): receive enable falling clears bit 2. nd100x keeps it.
            Assert.That(card.Rd(RRTS) & 4, Is.EqualTo(0), "+10 bit 2 cleared when IOX+11 bit 2 is written 0");
        }

        [Test]
        public void ReceiveGate_BytesWhileReceiverInactive_AreDropped()
        {
            card.SintranStartUp();
            // No RECEIVER START yet: +10 bit 2 is 0, the card drops line bytes.
            modem.Receive(HdlcLineCodec.Encode(new byte[] { 1, 2, 3 }));
            Assert.That(card.Card.DiagDropsReceiverInactive, Is.EqualTo(1), "one line read dropped");

            card.SintranReceiverStart();
            card.Wr(WRTC, Oct16("1734"));
            if (card.Level(13)) card.Ident(13);       // the modem-status interrupt, not a frame
            card.Rd(RRTS);
            card.Wr(WRTC, Oct16("1734"));
            card.Tick(2000);
            Assert.That(card.Level(13), Is.False, "the dropped frame never reaches the ring");
            Assert.That(O(card.Mem[RxList]), Is.EqualTo(O(KeyEmptyRx)), "no receive block used");
        }

        [Test]
        public void ReceivedFrame_Iox2_GivesStartAndEndOfMessage_ThenClears()
        {
            StartReceiving();
            modem.Receive(HdlcLineCodec.Encode(new byte[] { 1, 2, 3 }));
            Assert.That(TickUntil(() => card.Level(13)), Is.True, "the frame raises level 13");
            card.Ident(13);
            ushort rrts = card.Rd(RRTS);
            Assert.That(rrts & 2, Is.EqualTo(0), "+10 bit 1 (status available) reads 0 in DMA mode");

            Assert.That(O(card.Rd(RRSR)), Is.EqualTo(O(3)), "IOX+2: start of message (bit 0) + end of message (bit 1)");
            Assert.That(O(card.Rd(RRSR)), Is.EqualTo(O(1)), "IOX+2 again: end of message cleared by the read");
        }

        [Test]
        public void ReceivedFrame_DumpDataModule_Word4_IsTheReceiveStatus()
        {
            StartReceiving();
            modem.Receive(HdlcLineCodec.Encode(new byte[] { 1, 2, 3 }));
            Assert.That(TickUntil(() => card.Level(13)), Is.True);
            card.Ident(13);
            card.Rd(RRTS);

            uint dump = Oct("42000");
            card.Wr(WDMA, (ushort)dump);
            card.Wr(WDCR, Oct16("2400"));
            Assert.That(O(card.Mem[dump + 3]), Is.EqualTo(O(3)), "word 4: receive status, start + end of message");
            Assert.That(O(card.Rd(RRSR)), Is.EqualTo(O(1)), "the DUMP read cleared end of message, like IOX+2");
        }

        [Test]
        public void TwoCards_AreIndependent()
        {
            using var other = new HdlcSintranRig("B", "", new FakeHdlcModem());
            card.Wr(WPCR, Oct16("123"));
            card.Wr(WTTC, Oct16("4"));
            Assert.That(other.Rd(RTTS) & 4, Is.EqualTo(0), "the other card's transmitter is not active");
            uint dump = Oct("42000");
            other.Wr(WDMA, (ushort)dump);
            other.Wr(WDCR, Oct16("2400"));
            Assert.That(O(other.Mem[dump + 0]), Is.EqualTo(O(0)), "the other card's mode is not the first card's");
        }

        /// <summary>SINTRAN's start-up and receiver set-up; the modem-status interrupt from the first 001734 is answered.</summary>
        private void StartReceiving()
        {
            card.SintranStartUp();
            card.SintranReceiverStart();
            card.Wr(WRTC, Oct16("1734"));
            if (card.Level(13)) card.Ident(13);
            card.Rd(RRTS);
            card.Wr(WRTC, Oct16("1734"));
        }

        private bool TickUntil(System.Func<bool> condition)
        {
            for (int i = 0; i < 20000; i += 10)
            {
                if (condition()) return true;
                card.Tick(10);
            }
            return condition();
        }
    }
}
