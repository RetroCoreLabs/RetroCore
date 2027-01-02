//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 5380-53C80 SCSI Interface Chip Design Manual (NCR Microelectronics, SP-1051, 3/86).
//   "page" in this file is the printed page number of that manual.
//

using RetroCore.Buses.SCSI;
using RetroCore.Chips.Ncr.SCSI.NCR5380;
using NUnit.Framework;

namespace RetroCore.Chips.Ncr.Tests
{
    /// <summary>
    /// The chip as a target: the lines of Target Command, and DMA mode with the automatic REQ
    /// (pages 13, 14, 17 and 25, timing tables 11.3 on page 27 and 11.5 on page 29).
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public sealed class Ncr5380TargetModeTests
    {
        private Ncr5380Bench _b = null!;

        /// <summary>
        /// A new chip on a new bus for every test.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _b = new Ncr5380Bench();
        }

        /// <summary>
        /// Page 14: a target does a programmed handshake with ASSERT REQ, and reads ACK in Bus
        /// and Status. One byte to the initiator, by hand.
        /// </summary>
        [Test]
        public void ProgrammedHandshake_AsTarget_SendsOneByte()
        {
            _b.Other.Role = ScsiTestRole.Initiator;
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeTarget);
            _b.Write(Ncr5380Bench.Data, 0x42);
            _b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrBsy | Ncr5380Bits.IcrDataBus);
            _b.Write(Ncr5380Bench.Tcr, Ncr5380Bits.TcrIo);
            _b.Write(Ncr5380Bench.Tcr, Ncr5380Bits.TcrIo | Ncr5380Bits.TcrReq);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasAck), Is.True, "the initiator answered");
            Assert.That(_b.Other.Received, Is.EqualTo(new byte[] { 0x42 }));
            _b.Write(Ncr5380Bench.Tcr, Ncr5380Bits.TcrIo);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasAck), Is.False);
        }

        /// <summary>
        /// Table 11.5 and page 11: Start DMA Target Receive makes the chip assert REQ; at ACK the
        /// byte is latched in Input Data, REQ goes false and DRQ asks for a DMA read.
        /// </summary>
        [Test]
        public void TargetReceive_AssertsReq_LatchesAtAck_AndRaisesDrq()
        {
            _b.Other.ToSend.Add(0x5A);
            BecomeTarget(0);
            Assert.That(_b.Line(SCSIControl.Request), Is.False, "not started");
            _b.Write(Ncr5380Bench.InputData, 0);

            Assert.That(_b.Drq, Is.True);
            Assert.That(_b.Read(Ncr5380Bench.InputData), Is.EqualTo(0x5A));
            Assert.That(_b.Line(SCSIControl.Request), Is.False, "ACK true to REQ false");
            Assert.That(_b.Line(SCSIControl.Acknowledge), Is.False, "the initiator saw REQ go");
        }

        /// <summary>
        /// Table 11.5: after the DMA read (DACK false) the chip asserts REQ for the next byte.
        /// A block arrives whole and in order.
        /// </summary>
        [Test]
        public void TargetReceive_ABlockOfBytes_ArrivesInOrder()
        {
            byte[] sent = new byte[64];
            for (int i = 0; i < sent.Length; i++) sent[i] = (byte)(0x80 + i);
            _b.Other.ToSend.AddRange(sent);
            BecomeTarget(0);
            _b.Write(Ncr5380Bench.InputData, 0);
            byte[] got = new byte[sent.Length];
            for (int i = 0; i < got.Length; i++)
            {
                Assert.That(_b.Drq, Is.True, "DRQ for byte " + i);
                got[i] = _b.Chip.DmaRead();
            }
            Assert.That(got, Is.EqualTo(sent));
        }

        /// <summary>
        /// Page 25: for a target receive EOP "is the easy way" to stop: after the EOP cycle the
        /// chip asks the initiator for no further byte.
        /// </summary>
        [Test]
        public void TargetReceive_AfterEop_AsksForNoFurtherByte()
        {
            _b.Other.ToSend.AddRange(new byte[] { 0x01, 0x02, 0x03 });
            BecomeTarget(0);
            _b.Write(Ncr5380Bench.InputData, 0);
            Assert.That(_b.Chip.DmaRead(), Is.EqualTo(0x01));
            _b.Chip.SetEop(true);
            Assert.That(_b.Chip.DmaRead(), Is.EqualTo(0x02));
            _b.Chip.SetEop(false);
            _b.Clock(3);
            Assert.That(_b.Line(SCSIControl.Request), Is.False);
            Assert.That(_b.Drq, Is.False);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasEndOfDma), Is.True);
            Assert.That(_b.Read(Ncr5380Bench.InputData), Is.EqualTo(0x02), "the third byte was not asked for");
        }

        /// <summary>
        /// Page 25: without EOP the chip asks for one byte more than the DMA side takes: the
        /// extra byte sits in Input Data, and resetting DMA MODE ends the asking.
        /// </summary>
        [Test]
        public void TargetReceive_WithoutEop_AsksForOneByteMore()
        {
            _b.Other.ToSend.AddRange(new byte[] { 0x01, 0x02, 0x03 });
            BecomeTarget(0);
            _b.Write(Ncr5380Bench.InputData, 0);
            Assert.That(_b.Chip.DmaRead(), Is.EqualTo(0x01));
            Assert.That(_b.Read(Ncr5380Bench.InputData), Is.EqualTo(0x02), "already asked for and taken in");
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeTarget);
            Assert.That(_b.Drq, Is.False);
            Assert.That(_b.Read(Ncr5380Bench.InputData), Is.EqualTo(0x02), "page 25: the byte stays in Input Data");
            _b.Clock(3);
            Assert.That(_b.Line(SCSIControl.Request), Is.False);
        }

        /// <summary>
        /// Table 11.3: Start DMA Send in target mode raises DRQ; the DMA write puts the byte out
        /// with REQ; at ACK REQ goes false and DRQ asks for the next byte.
        /// </summary>
        [Test]
        public void TargetSend_ABlockOfBytes_ArrivesInOrder()
        {
            BecomeTarget(Ncr5380Bits.TcrIo);
            _b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrBsy | Ncr5380Bits.IcrDataBus);
            _b.Write(Ncr5380Bench.BusAndStatus, 0);
            byte[] sent = new byte[64];
            for (int i = 0; i < sent.Length; i++)
            {
                sent[i] = (byte)(0x40 + i);
                Assert.That(_b.Drq, Is.True, "DRQ before byte " + i);
                Assert.That(_b.Line(SCSIControl.Request), Is.False, "no REQ without a byte");
                _b.Chip.DmaWrite(sent[i]);
            }
            Assert.That(_b.Other.Received, Is.EqualTo(sent));
            Assert.That(_b.Line(SCSIControl.Request), Is.False);
        }

        /// <summary>
        /// Page 13: the start register must fit TARGETMODE. Start DMA Target Receive without
        /// TARGETMODE asserts no REQ.
        /// </summary>
        [Test]
        public void TargetReceive_StartedAsInitiator_AssertsNoReq()
        {
            _b.Other.Drive(SCSIControl.Busy);
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeDma);
            _b.Write(Ncr5380Bench.InputData, 0);
            _b.Clock(3);
            Assert.That(_b.Line(SCSIControl.Request), Is.False);

            _b.Other.PutData(0x5A);
            _b.Other.Assert(SCSIControl.Acknowledge);
            Assert.That(_b.Drq, Is.False, "an ACK from outside latches nothing");
            Assert.That(_b.Read(Ncr5380Bench.InputData), Is.EqualTo(0x00));
        }

        /// <summary>
        /// Table 11.5 with the times of the manual: REQ comes 150 ns after the start, and goes
        /// false 110 ns after ACK.
        /// </summary>
        [Test]
        public void TargetReceive_WithManualTimes_ReqWaits()
        {
            const int ClockHz = 20_000_000;
            Ncr5380Bench bench = new Ncr5380Bench(clockHz: ClockHz);
            bench.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrBsy);
            bench.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeTarget | Ncr5380Bits.ModeDma);
            bench.Write(Ncr5380Bench.InputData, 0);

            int on = bench.Chip.Timing.RequestAssert;
            bench.Clock(on - 1);
            Assert.That(bench.Line(SCSIControl.Request), Is.False, "one clock early");
            bench.Clock(1);
            Assert.That(bench.Line(SCSIControl.Request), Is.True);

            bench.Other.PutData(0x5A);
            bench.Other.Assert(SCSIControl.Acknowledge);
            int off = bench.Chip.Timing.RequestRelease;
            bench.Clock(off - 1);
            Assert.That(bench.Line(SCSIControl.Request), Is.True, "one clock early");
            bench.Clock(1);
            Assert.That(bench.Line(SCSIControl.Request), Is.False);
            Assert.That(bench.Read(Ncr5380Bench.InputData), Is.EqualTo(0x5A));
        }

        // The chip is a target that holds BSY; the other device is an initiator that answers
        // every REQ.
        private void BecomeTarget(int targetCommand, int modeBits = 0)
        {
            _b.Other.Role = ScsiTestRole.Initiator;
            _b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrBsy);
            _b.Write(Ncr5380Bench.Tcr, targetCommand);
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeTarget | Ncr5380Bits.ModeDma | modeBits);
        }
    }
}
