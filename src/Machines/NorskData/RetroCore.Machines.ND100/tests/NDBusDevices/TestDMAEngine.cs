//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using NUnit.Framework;
using static RetroCore.Machines.ND100.Tests.NDBusDevices.HdlcSintranRig;

namespace RetroCore.Machines.ND100.Tests.NDBusDevices
{
    /// <summary>
    /// The HDLC card's DMA commands (IOX+17), each with the memory words and status bits it must leave behind.
    /// </summary>
    /// <remarks>
    /// This file used to hold five tests whose checks all returned true ("Simplified for compilation"), driving the
    /// COM5025 chip model's clock instead of the DMA engine; they could not fail. They now run the real commands
    /// through the card, with <see cref="FakeHdlcModem"/> as the line, so everything happens on the test thread.
    /// </remarks>
    [TestFixture]
    public class TestDMAEngine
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
        /// INITIALIZE reads the parameter block (mode, sync, length, displacements, maximum receive block length),
        /// writes 0102164 back into its last word, and clears the command register. DUMP DATA MODULE then gives back
        /// mode, sync and length as INITIALIZE stored them.
        /// </summary>
        [Test]
        public void ExecuteCommand_Initialize()
        {
            uint param = Oct("40000");
            card.Mem[param + 0] = Oct16("123");      // mode (parameter control)
            card.Mem[param + 1] = Oct16("26");       // sync/address
            card.Mem[param + 2] = Oct16("7");        // character length
            card.Mem[param + 3] = 0;                 // Displacement 1
            card.Mem[param + 4] = 0;                 // Displacement 2
            card.Mem[param + 5] = Oct16("1160");     // maximum receive block length, 624 bytes
            card.Mem[param + 6] = 0;

            card.Wr(WDMA, (ushort)param);
            card.Wr(WDCR, Oct16("400"));             // INITIALIZE

            Assert.That(O(card.Mem[param + 6]), Is.EqualTo("102164"), "the card writes 0102164 back into the parameter block");
            Assert.That(O(card.Rd(RDCR)), Is.EqualTo(O(0)), "the command register is clear: the command has completed");

            uint dump = Oct("41000");
            card.Wr(WDMA, (ushort)dump);
            card.Wr(WDCR, Oct16("2400"));            // DUMP DATA MODULE
            Assert.That(O(card.Mem[dump + 0]), Is.EqualTo(O(Oct16("123"))), "DUMP word 0: mode");
            Assert.That(O(card.Mem[dump + 1]), Is.EqualTo(O(Oct16("26"))), "DUMP word 1: sync");
            Assert.That(O(card.Mem[dump + 2]), Is.EqualTo(O(Oct16("7"))), "DUMP word 2: length");
        }

        /// <summary>
        /// RECEIVER START turns the receiver on (receive enable and receive DMA in the control register) and sets
        /// receiver active (receive transfer status bit 2), then clears the command register.
        /// </summary>
        [Test]
        public void ExecuteCommand_ReceiverStart()
        {
            card.SintranStartUp();
            Assert.That(card.Rd(RRTS) & 4, Is.EqualTo(0), "before RECEIVER START the receiver is not active");

            card.SintranReceiverStart();

            Assert.That(O(card.Rd(RDCR)), Is.EqualTo(O(0)), "the command register is clear: the command has completed");
            Assert.That(card.Rd(RRTS) & 4, Is.EqualTo(4), "receive transfer status bit 2: receiver active");
        }

        /// <summary>
        /// TRANSMITTER START with one block to send, and the transmitter then switched on with DMA (IOX+13 = 001134):
        /// the frame goes to the line whole, and the block's key is written back as sent.
        /// </summary>
        [Test]
        public void ExecuteCommand_TransmitterStart()
        {
            card.SintranStartUp();
            byte[] payload = { 1, 2, 3, 4, 5 };
            ushort[] lows = card.SintranPutSendList(payload, MaxFrame);
            Assert.That(O(card.Rd(RDCR)), Is.EqualTo(O(0)), "the command register is clear: the command has completed");
            Assert.That(modem.Sent.Count, Is.EqualTo(0), "nothing goes out before the transmitter is on");

            card.Wr(WTTC, Oct16("1134"));
            card.Tick(200);

            Assert.That(modem.Sent.ToArray(), Is.EqualTo(HdlcLineCodec.Encode(payload)), "the frame on the line, flag to flag");
            Assert.That(O(card.SendKey(0)), Is.EqualTo(O(KeySent | lows[0])), "the block key is written back as sent");
        }

        /// <summary>
        /// A frame from the line after RECEIVER START lands in the first empty block: the bytes in memory, the key
        /// written back as full with start and end of message, and the receive status byte (IOX+2) = start and end of
        /// message.
        /// </summary>
        [Test]
        public void DMAReceiver_ProcessesHDLCFrame()
        {
            card.SintranStartUp();
            card.SintranReceiverStart();
            card.Wr(WRTC, Oct16("1734"));
            if (card.Level(13)) card.Ident(13);      // modem status change interrupt at set-up
            card.Rd(RRTS);
            card.Wr(WRTC, Oct16("1734"));

            byte[] payload = { 0x10, 0x20, 0x7E, 0x7D, 0x30 };
            modem.Receive(HdlcLineCodec.Encode(payload));
            card.Tick(2000);

            Assert.That(O(card.Mem[RxList]), Is.EqualTo(O(KeyFullRx | KeyRsom | KeyReom)), "first block key: full, start and end of message");
            Assert.That(card.Mem[RxList + 1], Is.EqualTo(payload.Length), "first block byte count");
            uint data = card.EntryAddress(RxList);
            byte[] got = new byte[payload.Length];
            for (uint i = 0; i < got.Length; i++)
            {
                got[i] = card.MemByte(data, i);
            }
            Assert.That(got, Is.EqualTo(payload), "the bytes in the block");
            Assert.That(O(card.Rd(RRSR)), Is.EqualTo(O(3)), "IOX+2: start and end of message");
        }

        /// <summary>
        /// A frame split over two blocks (RSOM on the first, REOM on the second) goes out as ONE frame, and both keys
        /// are written back as sent.
        /// </summary>
        [Test]
        public void DMATransmitter_TransmitsHDLCFrame()
        {
            card.SintranStartUp();
            byte[] payload = { 1, 2, 3, 4, 5, 6, 7, 8 };
            ushort[] lows = card.SintranPutSendList(payload, 5);
            Assert.That(lows.Length, Is.EqualTo(2), "two blocks");

            card.Wr(WTTC, Oct16("1134"));
            card.Tick(200);

            Assert.That(modem.Sent.ToArray(), Is.EqualTo(HdlcLineCodec.Encode(payload)), "one frame with all eight bytes");
            Assert.That(O(card.SendKey(0)), Is.EqualTo(O(KeySent | lows[0])), "first block written back as sent");
            Assert.That(O(card.SendKey(1)), Is.EqualTo(O(KeySent | lows[1])), "second block written back as sent");
        }
    }
}
