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

using System.Collections.Generic;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Ncr.SCSI.NCR5380;
using NUnit.Framework;

namespace RetroCore.Chips.Ncr.Tests
{
    /// <summary>
    /// DMA mode with the chip as initiator: the start registers, DRQ and DACK, the automatic ACK,
    /// EOP and the ways a transfer is halted (pages 16, 17, 20, 24 and 25, timing tables 11.4 on
    /// page 28 and 11.6 on page 30).
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public sealed class Ncr5380InitiatorDmaTests
    {
        private readonly List<byte> _taken = new List<byte>();
        private int _given;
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
        /// Page 24: the chip raises DRQ when it is ready for a byte; page 16: bit 6 of Bus and
        /// Status shows the DRQ pin. Table 11.4: DACK true takes DRQ away.
        /// </summary>
        [Test]
        public void Send_Start_RaisesDrq_AndDackTakesItAway()
        {
            StartSend(1);
            Assert.That(_b.Drq, Is.True);
            Assert.That(_b.Chip.DrqAsserted, Is.True);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasDrq), Is.True);

            _b.Chip.DmaWrite(0x11);
            Assert.That(_b.Drq, Is.False);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasDrq), Is.False);
            Assert.That(_b.DrqRises, Is.EqualTo(1));
        }

        /// <summary>
        /// Table 11.4: the byte of the DMA write goes on the data lines, ACK answers REQ, and
        /// REQ false brings the next DRQ.
        /// </summary>
        [Test]
        public void Send_OneByte_IsHandshaken_AndTheNextIsAskedFor()
        {
            StartSend(2);
            _b.Chip.DmaWrite(0x11);
            Assert.That(_b.Line(SCSIControl.Acknowledge), Is.False, "no REQ yet");
            Assert.That(_b.Other.BusData, Is.EqualTo(0x11), "the byte waits on the data lines");

            _b.Clock(1);
            Assert.That(_b.Other.Received, Is.EqualTo(new byte[] { 0x11 }), "the target took the byte at ACK");
            Assert.That(_b.Line(SCSIControl.Request), Is.False);
            Assert.That(_b.Drq, Is.True, "REQ false to DRQ true");
            Assert.That(_b.DrqRises, Is.EqualTo(2));
        }

        /// <summary>
        /// Page 10: the Output Data register is "a write-only register"; in a DMA send it is loaded by DACK
        /// together with the write strobe.
        /// </summary>
        /// <remarks>
        /// A DMA cycle with the read strobe during a send loads nothing: the target gets no byte for it.
        /// DACK takes DRQ away (page 24). No document says whether the chip asks again after such a cycle;
        /// it does not, until Start DMA Send is written again.
        /// </remarks>
        [Test]
        public void Send_ADmaCycleWithTheReadStrobe_LoadsNoByte_AndSpendsTheRequest()
        {
            StartSend(1);
            Assert.That(_b.Drq, Is.True);
            _b.Chip.DmaRead();
            _b.Clock(3);
            Assert.That(_b.Other.Received.Count, Is.EqualTo(0));
            Assert.That(_b.Line(SCSIControl.Acknowledge), Is.False);
            Assert.That(_b.Drq, Is.False, "the request is spent");

            _b.Write(Ncr5380Bench.BusAndStatus, 0);
            Assert.That(_b.Drq, Is.True, "started again");
            _b.Chip.DmaWrite(0x3D);
            _b.Clock(2);
            Assert.That(_b.Other.Received, Is.EqualTo(new byte[] { 0x3D }));
        }

        /// <summary>
        /// Page 25: "The NCR 5380 requires DACK to cycle before ACK goes inactive." After a byte
        /// ACK stays true until the next DMA cycle.
        /// </summary>
        [Test]
        public void Send_AckStaysTrue_UntilDackCycles()
        {
            StartSend(2);
            _b.Chip.DmaWrite(0x11);
            _b.Clock(5);
            Assert.That(_b.Line(SCSIControl.Acknowledge), Is.True, "REQ is false, but DACK has not cycled");
            Assert.That(_b.Other.Received.Count, Is.EqualTo(1), "the target cannot ask for the next byte");

            _b.Chip.DmaWrite(0x22);
            Assert.That(_b.Line(SCSIControl.Acknowledge), Is.False, "DACK cycled: ACK goes");
            _b.Clock(1);
            Assert.That(_b.Other.Received, Is.EqualTo(new byte[] { 0x11, 0x22 }));
        }

        /// <summary>
        /// Page 25: after the last byte "the DMA MODE bit must be reset in order to receive ACK"
        /// going false.
        /// </summary>
        [Test]
        public void Send_AfterTheLastByte_ResettingDmaModeLetsAckGo()
        {
            StartSend(1);
            _b.Chip.DmaWrite(0x11);
            _b.Clock(1);
            Assert.That(_b.Line(SCSIControl.Acknowledge), Is.True);
            _b.Write(Ncr5380Bench.Mode, 0);
            Assert.That(_b.Line(SCSIControl.Acknowledge), Is.False);
            Assert.That(_b.Drq, Is.False, "the request for a further byte ends with DMA MODE");
        }

        /// <summary>
        /// A block of bytes sent one DMA cycle per DRQ arrives whole and in order (page 24).
        /// </summary>
        [Test]
        public void Send_ABlockOfBytes_ArrivesInOrder()
        {
            StartSend(256);
            byte[] expected = new byte[256];
            for (int i = 0; i < 256; i++)
            {
                expected[i] = (byte)(i ^ 0x5A);
                Assert.That(_b.Drq, Is.True, "DRQ before byte " + i);
                _b.Chip.DmaWrite(expected[i]);
                _b.Clock(1);
            }
            Assert.That(_b.Other.Received, Is.EqualTo(expected));
            Assert.That(_b.DrqRises, Is.EqualTo(257), "one per byte and one for the byte that never comes");
        }

        /// <summary>
        /// The same for a send: the board writes the next byte inside the chip's DRQ event, the
        /// target asks for the next byte at once, and the whole block goes out inside one call.
        /// </summary>
        [Test]
        public void Send_AWholeBlockInsideOneCall_ArrivesAndTheChipComesToRest()
        {
            const int Length = 150_000;
            StartSend(Length);
            _b.Other.Role = ScsiTestRole.TargetReceivesAtOnce;
            _given = 0;
            _b.Chip.OnDataRequest += GiveByteInsideTheEvent;

            _b.Chip.DmaWrite(ByteToGive(_given++));
            _b.Clock(1);

            Assert.That(_b.Other.Received.Count, Is.EqualTo(Length), "the whole block inside the one clock");
            for (int i = 0; i < Length; i += 997)
            {
                Assert.That(_b.Other.Received[i], Is.EqualTo(ByteToGive(i)), "byte " + i);
            }
        }

        /// <summary>
        /// Page 20: EOP together with DACK and the write strobe sets END OF DMA and, with ENABLE
        /// EOP INTERRUPT, makes an interrupt. Page 24: no further DRQ follows.
        /// </summary>
        [Test]
        public void Send_EopInTheLastCycle_SetsEndOfDma_Interrupts_AndStopsDrq()
        {
            StartSend(2, Ncr5380Bits.ModeEopInterrupt);
            _b.Chip.DmaWrite(0x11);
            _b.Clock(1);
            _b.Chip.SetEop(true);
            _b.Chip.DmaWrite(0x22);
            _b.Chip.SetEop(false);

            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasEndOfDma), Is.True);
            Assert.That(_b.Irq, Is.True);
            _b.Clock(2);
            Assert.That(_b.Other.Received, Is.EqualTo(new byte[] { 0x11, 0x22 }), "the last byte still goes out");
            Assert.That(_b.Drq, Is.False, "no request after EOP");
            Assert.That(_b.DrqRises, Is.EqualTo(2));
        }

        /// <summary>
        /// Page 20: END OF DMA comes at the DMA cycle, and the last byte may not be on the bus
        /// yet: "the END OF DMA bit is set when the DMA finishes its transfer, but the SCSI
        /// transfer may still be in progress".
        /// </summary>
        [Test]
        public void Send_EndOfDma_ComesBeforeTheLastByteIsOut()
        {
            StartSend(1);
            _b.Chip.SetEop(true);
            _b.Chip.DmaWrite(0x11);
            _b.Chip.SetEop(false);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasEndOfDma), Is.True);
            Assert.That(_b.Other.Received.Count, Is.EqualTo(0), "the target has not asked yet");

            _b.Clock(1);
            Assert.That(_b.Other.Received, Is.EqualTo(new byte[] { 0x11 }));
        }

        /// <summary>
        /// Page 20: after a send that ended with EOP, "if connected as an Initiator, a phase
        /// change interrupt can be used to signal the completion of the previous phase". A phase
        /// change needs ACK false (page 25), so after EOP ACK goes with REQ, without a further
        /// DMA cycle.
        /// </summary>
        [Test]
        public void Send_AfterEop_AckGoesWithReq_AndThePhaseChangeInterrupts()
        {
            StartSend(1);
            _b.Chip.SetEop(true);
            _b.Chip.DmaWrite(0x11);
            _b.Chip.SetEop(false);
            _b.Clock(1);
            Assert.That(_b.Other.Received, Is.EqualTo(new byte[] { 0x11 }));
            Assert.That(_b.Line(SCSIControl.Request), Is.False);
            Assert.That(_b.Line(SCSIControl.Acknowledge), Is.False, "no DMA cycle follows EOP: ACK goes with REQ");
            Assert.That(_b.Irq, Is.False);

            // The target goes on to the status phase.
            _b.Other.Role = ScsiTestRole.Manual;
            _b.Other.Drive(SCSIControl.Busy | SCSIControl.Control | SCSIControl.Input);
            _b.Other.Assert(SCSIControl.Request);
            Assert.That(_b.Irq, Is.True, "phase mismatch at REQ");
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasPhaseMatch), Is.False);
        }

        /// <summary>
        /// Page 20: after EOP "it is possible for the Target to request additional data for the
        /// same phase. In this case, a phase change will not occur and both REQ and ACK must be
        /// sampled": REQ is true again and ACK stays false, as the chip has no byte.
        /// </summary>
        [Test]
        public void Send_AfterEop_ATargetThatAsksForMore_GetsNoAck()
        {
            StartSend(2);
            _b.Chip.SetEop(true);
            _b.Chip.DmaWrite(0x11);
            _b.Chip.SetEop(false);
            _b.Clock(3);
            Assert.That(_b.Other.Received, Is.EqualTo(new byte[] { 0x11 }));
            Assert.That(_b.Line(SCSIControl.Request), Is.True, "the target asks for the second byte");
            Assert.That(_b.Line(SCSIControl.Acknowledge), Is.False);
            Assert.That(_b.Drq, Is.False, "no request after EOP");
            Assert.That(_b.Irq, Is.False, "same phase: no interrupt");
        }

        /// <summary>
        /// Page 13: without ENABLE EOP INTERRUPT, EOP sets END OF DMA and makes no interrupt.
        /// </summary>
        [Test]
        public void Send_Eop_WithoutTheEnableBit_DoesNotInterrupt()
        {
            StartSend(1);
            _b.Chip.SetEop(true);
            _b.Chip.DmaWrite(0x11);
            _b.Chip.SetEop(false);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasEndOfDma), Is.True);
            Assert.That(_b.Irq, Is.False);
        }

        /// <summary>
        /// Page 20: "The EOP pulse will not be recognized (END OF DMA bit set) unless EOP, DACK
        /// and either IOR or IOW are concurrently active." EOP alone, or after the cycle, sets
        /// nothing.
        /// </summary>
        [Test]
        public void Eop_WithoutADmaCycle_IsNotRecognised()
        {
            StartSend(2, Ncr5380Bits.ModeEopInterrupt);
            _b.Chip.DmaWrite(0x11);
            _b.Chip.SetEop(true);
            _b.Chip.SetEop(false);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasEndOfDma), Is.False);
            Assert.That(_b.Irq, Is.False);
        }

        /// <summary>
        /// Page 25: "If EOP and DACK are active but IOR or IOW is not active an interrupt will be
        /// generated, but the DMA activity will continue." Page 20: END OF DMA is not set.
        /// </summary>
        [Test]
        public void Eop_WithDackButNoStrobe_Interrupts_AndTheTransferGoesOn()
        {
            StartSend(2, Ncr5380Bits.ModeEopInterrupt);
            _b.Chip.SetDack(true);
            _b.Chip.SetEop(true);
            _b.Chip.SetEop(false);
            _b.Chip.SetDack(false);
            Assert.That(_b.Irq, Is.True);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasEndOfDma), Is.False);

            Assert.That(_b.Drq, Is.True, "the chip still asks for the byte");
            _b.Chip.DmaWrite(0x11);
            _b.Clock(1);
            Assert.That(_b.Other.Received, Is.EqualTo(new byte[] { 0x11 }));
        }

        /// <summary>
        /// Page 16: END OF DMA "is reset when the DMA MODE bit is reset".
        /// </summary>
        [Test]
        public void EndOfDma_IsReset_WithDmaMode()
        {
            StartSend(1);
            _b.Chip.SetEop(true);
            _b.Chip.DmaWrite(0x11);
            _b.Chip.SetEop(false);
            _b.Read(Ncr5380Bench.ResetIrq);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasEndOfDma), Is.True, "a read of address 7 does not reset it");
            _b.Write(Ncr5380Bench.Mode, 0);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasEndOfDma), Is.False);
        }

        /// <summary>
        /// Table 11.6 and page 11: at REQ the byte is latched in Input Data, ACK goes true and
        /// DRQ asks for a DMA read, which gives the byte.
        /// </summary>
        [Test]
        public void Receive_OneByte_IsLatched_Acknowledged_AndRead()
        {
            StartReceive(new byte[] { 0xA1, 0xB2 });
            Assert.That(_b.Drq, Is.False, "nothing received yet");
            _b.Clock(1);
            Assert.That(_b.Drq, Is.True);
            Assert.That(_b.Read(Ncr5380Bench.InputData), Is.EqualTo(0xA1), "Input Data at address 6");
            Assert.That(_b.Line(SCSIControl.Acknowledge), Is.True, "ACK stays until the byte is taken");
            Assert.That(_b.Line(SCSIControl.Request), Is.False, "the target saw ACK");

            Assert.That(_b.Chip.DmaRead(), Is.EqualTo(0xA1));
            Assert.That(_b.Drq, Is.False);
            Assert.That(_b.Line(SCSIControl.Acknowledge), Is.False, "DACK false to ACK false (REQ false)");
        }

        /// <summary>
        /// Page 11: Input Data is a latch: the data lines may change after the byte was taken in.
        /// </summary>
        [Test]
        public void Receive_InputData_HoldsTheByte_WhenTheBusChanges()
        {
            StartReceive(new byte[] { 0xA1 });
            _b.Clock(1);
            _b.Other.PutData(0x00);
            Assert.That(_b.Read(Ncr5380Bench.Data), Is.EqualTo(0x00), "the bus now");
            Assert.That(_b.Read(Ncr5380Bench.InputData), Is.EqualTo(0xA1), "the latch");
        }

        /// <summary>
        /// A block of bytes received one DMA cycle per DRQ arrives whole and in order (page 24).
        /// </summary>
        [Test]
        public void Receive_ABlockOfBytes_ArrivesInOrder()
        {
            byte[] sent = new byte[256];
            for (int i = 0; i < 256; i++) sent[i] = (byte)(i ^ 0xC3);
            StartReceive(sent);
            byte[] got = new byte[256];
            for (int i = 0; i < 256; i++)
            {
                _b.Clock(1);
                Assert.That(_b.Drq, Is.True, "DRQ for byte " + i);
                got[i] = _b.Chip.DmaRead();
            }
            Assert.That(got, Is.EqualTo(sent));
            Assert.That(_b.DrqRises, Is.EqualTo(256));
        }

        /// <summary>
        /// A board that runs its DMA cycle inside the chip's DRQ event and a target that puts the
        /// next byte out at once move a whole block inside one call to the chip. The chip comes
        /// to rest after it, however long the block is, and every byte arrives in order.
        /// </summary>
        [Test]
        public void Receive_AWholeBlockInsideOneCall_ArrivesAndTheChipComesToRest()
        {
            const int Length = 150_000;
            byte[] sent = new byte[Length];
            for (int i = 0; i < Length; i++) sent[i] = (byte)(i * 7);
            _taken.Clear();
            _b.Chip.OnDataRequest += TakeByteInsideTheEvent;
            StartReceive(sent);
            _b.Other.Role = ScsiTestRole.TargetSendsAtOnce;

            _b.Clock(1);

            Assert.That(_taken.Count, Is.EqualTo(Length), "the whole block inside the one clock");
            Assert.That(_taken.ToArray(), Is.EqualTo(sent));
            Assert.That(_b.Drq, Is.False);
        }

        /// <summary>
        /// Page 17: the start register needs DMA MODE; page 13: TARGETMODE must fit. With
        /// TARGETMODE set, Start DMA Initiator Receive takes nothing in.
        /// </summary>
        [Test]
        public void Receive_StartedInTargetMode_TakesNothingIn()
        {
            _b.TargetHoldsBus(SCSIControl.Input);
            _b.Other.ToSend.Add(0xA1);
            _b.Other.Role = ScsiTestRole.TargetSends;
            _b.Write(Ncr5380Bench.Tcr, Ncr5380Bits.TcrIo);
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeDma | Ncr5380Bits.ModeTarget);
            _b.Write(Ncr5380Bench.ResetIrq, 0);
            _b.Clock(3);
            Assert.That(_b.Line(SCSIControl.Request), Is.True, "the byte is offered, in a matching phase");
            Assert.That(_b.Drq, Is.False);
            Assert.That(_b.Line(SCSIControl.Acknowledge), Is.False);
            Assert.That(_b.Read(Ncr5380Bench.InputData), Is.EqualTo(0x00), "nothing latched");
        }

        /// <summary>
        /// Page 22: at a phase mismatch the REQ is not recognised: no byte is latched, no ACK and
        /// no DRQ, and the interrupt comes.
        /// </summary>
        [Test]
        public void Receive_PhaseMismatch_TakesNoByte_AndInterrupts()
        {
            StartReceive(new byte[] { 0xA1 });
            _b.Clock(1);
            _b.Chip.DmaRead();
            Assert.That(_b.Irq, Is.False);

            // The target goes to STATUS and sends one byte.
            _b.Other.Drive(SCSIControl.Busy | SCSIControl.Input | SCSIControl.Control);
            _b.Other.ToSend.Add(0x00);
            _b.Clock(1);
            Assert.That(_b.Line(SCSIControl.Request), Is.True);
            Assert.That(_b.Irq, Is.True);
            Assert.That(_b.Line(SCSIControl.Acknowledge), Is.False);
            Assert.That(_b.Drq, Is.False);
            Assert.That(_b.Read(Ncr5380Bench.InputData), Is.EqualTo(0xA1), "the old byte");
        }

        /// <summary>
        /// Page 54, on the NCR 5380: after EOP the chip still answers the next REQ with ACK, but
        /// asks for no DMA cycle. The byte is in Input Data (Am53C80A sheet, page 1-64).
        /// </summary>
        [Test]
        public void Receive_AfterEop_The5380_AcknowledgesOneMoreByte_WithoutDrq()
        {
            StartReceive(new byte[] { 0xA1, 0xB2 }, Ncr5380Bits.ModeEopInterrupt);
            _b.Clock(1);
            _b.Chip.SetEop(true);
            Assert.That(_b.Chip.DmaRead(), Is.EqualTo(0xA1));
            _b.Chip.SetEop(false);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasEndOfDma), Is.True);
            Assert.That(_b.Irq, Is.True);

            _b.Clock(1);
            Assert.That(_b.Line(SCSIControl.Acknowledge), Is.True, "the next byte is acknowledged");
            Assert.That(_b.Drq, Is.False, "but not asked for");
            Assert.That(_b.Read(Ncr5380Bench.InputData), Is.EqualTo(0xB2));
            Assert.That(_b.DrqRises, Is.EqualTo(1));
        }

        /// <summary>
        /// Page 54, on the NCR 53C80: "no ACK is generated after EOP until the Start DMA
        /// Initiator Receive register is written again".
        /// </summary>
        [Test]
        public void Receive_AfterEop_The53C80_GivesNoAck_UntilStartedAgain()
        {
            Ncr5380Bench bench = new Ncr5380Bench(Ncr5380Variant.Ncr53C80);
            StartReceive(new byte[] { 0xA1, 0xB2 }, 0, bench);
            bench.Clock(1);
            bench.Chip.SetEop(true);
            Assert.That(bench.Chip.DmaRead(), Is.EqualTo(0xA1));
            bench.Chip.SetEop(false);

            bench.Clock(3);
            Assert.That(bench.Line(SCSIControl.Request), Is.True, "the target offers the next byte");
            Assert.That(bench.Line(SCSIControl.Acknowledge), Is.False, "no ACK");
            Assert.That(bench.Read(Ncr5380Bench.InputData), Is.EqualTo(0xA1));

            bench.Write(Ncr5380Bench.Mode, 0);
            bench.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeDma);
            bench.Write(Ncr5380Bench.ResetIrq, 0);
            Assert.That(bench.Line(SCSIControl.Acknowledge), Is.True, "started again: the byte is taken");
            Assert.That(bench.Read(Ncr5380Bench.InputData), Is.EqualTo(0xB2));
        }

        /// <summary>
        /// Page 54: the NCR 53C80 has LAST BYTE SENT in bit 7 of Target Command: set when the
        /// byte of the EOP cycle has gone out on the bus, reset with DMA MODE.
        /// </summary>
        [Test]
        public void LastByteSent_OnThe53C80_IsSetWhenTheEopByteHasGoneOut()
        {
            Ncr5380Bench bench = new Ncr5380Bench(Ncr5380Variant.Ncr53C80);
            bench.TargetHoldsBus(0);
            bench.Other.ToReceive = 1;
            bench.Other.Role = ScsiTestRole.TargetReceives;
            bench.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrDataBus);
            bench.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeDma);
            bench.Write(Ncr5380Bench.BusAndStatus, 0);
            bench.Chip.SetEop(true);
            bench.Chip.DmaWrite(0x11);
            bench.Chip.SetEop(false);
            Assert.That(bench.Bit(Ncr5380Bench.Tcr, Ncr5380Bits.TcrLastByteSent), Is.False, "END OF DMA is set, the byte is not out");

            bench.Clock(1);
            Assert.That(bench.Other.Received, Is.EqualTo(new byte[] { 0x11 }));
            Assert.That(bench.Bit(Ncr5380Bench.Tcr, Ncr5380Bits.TcrLastByteSent), Is.True);

            bench.Write(Ncr5380Bench.Mode, 0);
            Assert.That(bench.Bit(Ncr5380Bench.Tcr, Ncr5380Bits.TcrLastByteSent), Is.False);
        }

        /// <summary>
        /// Page 14: the NCR 5380 has no LAST BYTE SENT: bit 7 of Target Command reads 0 in the
        /// same run.
        /// </summary>
        [Test]
        public void LastByteSent_OnThe5380_DoesNotExist()
        {
            StartSend(1);
            _b.Chip.SetEop(true);
            _b.Chip.DmaWrite(0x11);
            _b.Chip.SetEop(false);
            _b.Clock(1);
            Assert.That(_b.Other.Received.Count, Is.EqualTo(1));
            Assert.That(_b.Bit(Ncr5380Bench.Tcr, Ncr5380Bits.TcrLastByteSent), Is.False);
        }

        /// <summary>
        /// Page 24, block mode: DRQ comes once; DACK stays true; READY asks for each next byte
        /// and goes false with the strobe.
        /// </summary>
        [Test]
        public void BlockMode_Send_UsesReadyInPlaceOfDrq()
        {
            StartSend(3, Ncr5380Bits.ModeBlock);
            Assert.That(_b.Drq, Is.True, "DRQ signals the beginning");
            _b.Chip.SetDack(true);
            Assert.That(_b.Drq, Is.False);
            Assert.That(_b.Chip.ReadyAsserted, Is.True);

            byte[] bytes = { 0x11, 0x22, 0x33 };
            for (int i = 0; i < 3; i++)
            {
                Assert.That(_b.Chip.ReadyAsserted, Is.True, "READY before byte " + i);
                _b.Chip.DmaWrite(bytes[i]);
                Assert.That(_b.Chip.ReadyAsserted, Is.False, "READY false after the strobe of byte " + i);
                _b.Clock(1);
            }
            _b.Chip.SetDack(false);
            Assert.That(_b.Other.Received, Is.EqualTo(bytes));
            Assert.That(_b.DrqRises, Is.EqualTo(2), "one at the start; one when DACK went false with the chip ready");
        }

        /// <summary>
        /// Page 24, block mode: "READY also does not return to the active state when an EOP pulse
        /// is received."
        /// </summary>
        [Test]
        public void BlockMode_AfterEop_ReadyStaysFalse()
        {
            StartSend(2, Ncr5380Bits.ModeBlock);
            _b.Chip.SetDack(true);
            _b.Chip.DmaWrite(0x11);
            _b.Clock(1);
            _b.Chip.SetEop(true);
            _b.Chip.DmaWrite(0x22);
            _b.Chip.SetEop(false);
            _b.Clock(2);
            Assert.That(_b.Other.Received, Is.EqualTo(new byte[] { 0x11, 0x22 }));
            Assert.That(_b.Chip.ReadyAsserted, Is.False);
        }

        /// <summary>
        /// Page 24, block mode receive: the end of the read strobe ends the byte, so ACK goes
        /// false and the next byte comes in with DACK still true.
        /// </summary>
        [Test]
        public void BlockMode_Receive_TakesBytesWithDackHeld()
        {
            byte[] sent = { 0xA1, 0xB2, 0xC3 };
            StartReceive(sent, Ncr5380Bits.ModeBlock);
            _b.Clock(1);
            Assert.That(_b.Drq, Is.True);
            _b.Chip.SetDack(true);
            byte[] got = new byte[3];
            for (int i = 0; i < 3; i++)
            {
                Assert.That(_b.Chip.ReadyAsserted, Is.True, "READY for byte " + i);
                got[i] = _b.Chip.DmaRead();
                Assert.That(_b.Chip.ReadyAsserted, Is.False);
                _b.Clock(1);
            }
            _b.Chip.SetDack(false);
            Assert.That(got, Is.EqualTo(sent));
            Assert.That(_b.DrqRises, Is.EqualTo(1));
        }

        /// <summary>
        /// Table 11.6: outside block mode the byte ends when DACK goes false. With DACK held
        /// true after the read, ACK stays and no further byte comes in.
        /// </summary>
        [Test]
        public void NormalMode_Receive_ByteEndsWhenDackGoesFalse()
        {
            StartReceive(new byte[] { 0xA1, 0xB2 });
            _b.Clock(1);
            _b.Chip.SetDack(true);
            Assert.That(_b.Chip.DmaRead(), Is.EqualTo(0xA1));
            _b.Clock(3);
            Assert.That(_b.Line(SCSIControl.Acknowledge), Is.True, "DACK still true");
            _b.Chip.SetDack(false);
            Assert.That(_b.Line(SCSIControl.Acknowledge), Is.False);
            _b.Clock(1);
            Assert.That(_b.Read(Ncr5380Bench.InputData), Is.EqualTo(0xB2));
        }

        /// <summary>
        /// Table 11.4 with the times of the manual: ACK comes 150 ns after REQ, not at once.
        /// </summary>
        [Test]
        public void Send_WithManualTimes_AckFollowsReqAfterTheWait()
        {
            const int ClockHz = 20_000_000;
            Ncr5380Bench bench = new Ncr5380Bench(clockHz: ClockHz);
            int wait = bench.Chip.Timing.RequestToAcknowledge;
            Assert.That(wait, Is.EqualTo(3), "150 ns at 50 ns a clock");

            bench.TargetHoldsBus(0);
            bench.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrDataBus);
            bench.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeDma);
            bench.Write(Ncr5380Bench.BusAndStatus, 0);
            Assert.That(bench.Drq, Is.True, "before the first byte there is no handshake to wait for");
            bench.Chip.DmaWrite(0x11);

            bench.Other.Assert(SCSIControl.Request);
            bench.Clock(wait - 1);
            Assert.That(bench.Line(SCSIControl.Acknowledge), Is.False, "one clock early");
            bench.Clock(1);
            Assert.That(bench.Line(SCSIControl.Acknowledge), Is.True);

            // "REQ false to DRQ true", 100 ns: two clocks.
            int request = bench.Chip.Timing.SendDataRequest;
            Assert.That(request, Is.EqualTo(2));
            bench.Other.Release(SCSIControl.Request);
            bench.Clock(request - 1);
            Assert.That(bench.Drq, Is.False, "one clock early");
            bench.Clock(1);
            Assert.That(bench.Drq, Is.True);

            // "DACK false to ACK false", 140 ns: three clocks after the DMA cycle.
            int release = bench.Chip.Timing.AcknowledgeRelease;
            Assert.That(release, Is.EqualTo(3));
            bench.Chip.DmaWrite(0x22);
            bench.Clock(release - 1);
            Assert.That(bench.Line(SCSIControl.Acknowledge), Is.True, "one clock early");
            bench.Clock(1);
            Assert.That(bench.Line(SCSIControl.Acknowledge), Is.False);
        }

        /// <summary>
        /// Table 11.6 with the times of the manual: in a receive ACK comes 150 ns after REQ, and
        /// goes 140 ns after the byte has been read and REQ is false.
        /// </summary>
        [Test]
        public void Receive_WithManualTimes_AckFollowsReqAfterTheWait()
        {
            const int ClockHz = 20_000_000;
            Ncr5380Bench bench = new Ncr5380Bench(clockHz: ClockHz);
            int wait = bench.Chip.Timing.RequestToAcknowledge;
            Assert.That(wait, Is.EqualTo(3), "150 ns at 50 ns a clock");

            bench.TargetHoldsBus(SCSIControl.Input);
            bench.Write(Ncr5380Bench.Tcr, Ncr5380Bits.TcrIo);
            bench.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeDma);
            bench.Write(Ncr5380Bench.ResetIrq, 0);

            bench.Other.PutData(0x5C);
            bench.Other.Assert(SCSIControl.Request);
            bench.Clock(wait - 1);
            Assert.That(bench.Line(SCSIControl.Acknowledge), Is.False, "one clock early");
            Assert.That(bench.Drq, Is.False);
            bench.Clock(1);
            Assert.That(bench.Line(SCSIControl.Acknowledge), Is.True);
            Assert.That(bench.Drq, Is.True, "DRQ comes with the step that took the byte");

            int release = bench.Chip.Timing.AcknowledgeRelease;
            Assert.That(release, Is.EqualTo(3), "140 ns at 50 ns a clock");
            bench.Other.Release(SCSIControl.Request);
            Assert.That(bench.Chip.DmaRead(), Is.EqualTo(0x5C));
            bench.Clock(release - 1);
            Assert.That(bench.Line(SCSIControl.Acknowledge), Is.True, "one clock early");
            bench.Clock(1);
            Assert.That(bench.Line(SCSIControl.Acknowledge), Is.False);
        }

        private static byte ByteToGive(int index) => (byte)(index * 13 + 5);

        // A board that answers DRQ of a send with its DMA cycle inside the event.
        private void GiveByteInsideTheEvent(bool asserted)
        {
            if (asserted && _given < _b.Other.ToReceive) _b.Chip.DmaWrite(ByteToGive(_given++));
        }

        // A board that answers DRQ with its DMA cycle inside the event.
        private void TakeByteInsideTheEvent(bool asserted)
        {
            if (asserted) _taken.Add(_b.Chip.DmaRead());
        }

        // The other device is a target in DATA OUT that asks for bytes; the chip is set up for a
        // DMA send (page 16: DMA MODE first, then the start register).
        private void StartSend(int bytes, int modeBits = 0)
        {
            _b.TargetHoldsBus(0);
            _b.Other.ToReceive = bytes;
            _b.Other.Role = ScsiTestRole.TargetReceives;
            _b.Write(Ncr5380Bench.Tcr, 0);
            _b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrDataBus);
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeDma | modeBits);
            _b.Write(Ncr5380Bench.BusAndStatus, 0);
        }

        // The other device is a target in DATA IN that sends bytes; the chip is set up for a DMA
        // initiator receive (page 17).
        private void StartReceive(byte[] bytes, int modeBits = 0, Ncr5380Bench? bench = null)
        {
            Ncr5380Bench b = bench ?? _b;
            b.TargetHoldsBus(SCSIControl.Input);
            b.Other.ToSend.AddRange(bytes);
            b.Other.Role = ScsiTestRole.TargetSends;
            b.Write(Ncr5380Bench.Tcr, Ncr5380Bits.TcrIo);
            b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeDma | modeBits);
            b.Write(Ncr5380Bench.ResetIrq, 0);
        }
    }
}
