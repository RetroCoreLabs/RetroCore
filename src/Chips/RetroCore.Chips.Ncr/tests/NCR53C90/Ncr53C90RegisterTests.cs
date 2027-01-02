//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 53C90 Enhanced SCSI Processor data sheet, NCR Standard Products Data Book (04/88), pages 29 to 34
//   NCR 53C90A, 53C90B Advanced SCSI Controller data manual (1991), pages 12 to 22
//   NCR 53C94, 53C95, 53C96 Advanced SCSI Controller data sheet (02/90), pages 13 to 27
//

using NUnit.Framework;
using RetroCore.Chips.Ncr.SCSI.NCR53C90;

namespace RetroCore.Chips.Ncr.Tests
{
    /// <summary>
    /// The registers of the chip, bit by bit, as the data manuals describe them.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public class Ncr53C90RegisterTests
    {
        private static readonly Ncr53C90Model[] s_allModels =
        {
            Ncr53C90Model.Ncr53C90, Ncr53C90Model.Ncr53C90A, Ncr53C90Model.Ncr53C94,
        };

        // ── Transfer count and counter: 53C90 data sheet page 29, 53C94 data sheet page 13 ──

        [Test]
        public void TransferCount_WrittenValueIsNotInTheCounterUntilADmaCommand_C94Page13()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Command(CommandCode.NOP, dma: true);
            Assert.That(b.Rd(Ncr53C90Bench.RegCountLow), Is.EqualTo(0));

            b.SetCount(0x1234);
            Assert.That(b.Rd(Ncr53C90Bench.RegCountLow), Is.EqualTo(0x00), "the counter is not loaded by the write");
            Assert.That(b.Rd(Ncr53C90Bench.RegCountHigh), Is.EqualTo(0x00));
            Assert.That(b.Chip.TransferCount, Is.EqualTo(0x1234));
        }

        [Test]
        public void TransferCount_DmaNopLoadsTheCounter_PlainNopDoesNot_C94Page13()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.SetCount(0x1234);
            b.Command(CommandCode.NOP);
            Assert.That(b.Chip.TransferCounter, Is.EqualTo(0), "NOP (00) does not load");

            b.Command(CommandCode.NOP, dma: true);
            Assert.That(b.Rd(Ncr53C90Bench.RegCountLow), Is.EqualTo(0x34));
            Assert.That(b.Rd(Ncr53C90Bench.RegCountHigh), Is.EqualTo(0x12));
        }

        [Test]
        public void TransferCount_ZeroStandsFor65536_C94Page13()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Connect2(Ncr53C90Bench.PhaseDataOut, 3);
            b.SetCount(0);
            b.DmaOut.Enqueue(0xAA);
            b.Command(CommandCode.TransferInfo, dma: true);

            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x10, Is.EqualTo(0), "a count of zero is not a finished count");
            b.Run(20);
            Assert.That(b.Chip.TransferCounter, Is.EqualTo(0xFFFF), "one byte of 65536 gone");
            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x10, Is.EqualTo(0));
        }

        [Test]
        public void TransferCount_CountsDownToZeroAndSetsTheStatusBit_C90Page31()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.SetCount(2);
            b.Command(CommandCode.NOP, dma: true);
            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x10, Is.EqualTo(0));

            // A DMA command that sends: the counter counts at each DMA write.
            b.Connect2(Ncr53C90Bench.PhaseDataOut, 2);
            b.SetCount(2);
            b.DmaOut.Enqueue(1);
            b.DmaOut.Enqueue(2);
            b.Command(CommandCode.TransferInfo, dma: true);
            b.Run(4);
            Assert.That(b.Chip.TransferCounter, Is.EqualTo(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x10, Is.EqualTo(0x10), "transfer count zero");
        }

        [Test]
        public void TransferCountZeroBit_IsNotClearedByReadingTheInterruptRegister_C94Page16()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Connect2(Ncr53C90Bench.PhaseDataOut, 1);
            b.AddPhase(Ncr53C90Bench.PhaseStatus, 0x00);
            b.SetCount(1);
            b.DmaOut.Enqueue(0x55);
            b.Command(CommandCode.TransferInfo, dma: true);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x10));
            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x10, Is.EqualTo(0x10), "still set after the read");

            b.SetCount(5);
            b.Command(CommandCode.NOP, dma: true);
            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x10, Is.EqualTo(0), "cleared when the counter is loaded");
        }

        // ── FIFO and FIFO flags: 53C90 data sheet pages 30 and 33, 53C94 data sheet pages 14 and 23 ──

        [Test]
        public void Fifo_HoldsSixteenBytesInOrder_C90Page30()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            for (int i = 0; i < 16; i++)
            {
                b.Wr(Ncr53C90Bench.RegFifo, (byte)(0x40 + i));
                Assert.That(b.Rd(Ncr53C90Bench.RegFlags) & 0x1F, Is.EqualTo(i + 1));
            }

            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x40, Is.EqualTo(0), "sixteen bytes are no error");
            for (int i = 0; i < 16; i++)
            {
                Assert.That(b.Rd(Ncr53C90Bench.RegFifo), Is.EqualTo(0x40 + i));
                Assert.That(b.Rd(Ncr53C90Bench.RegFlags) & 0x1F, Is.EqualTo(15 - i));
            }
        }

        [Test]
        public void Fifo_SeventeenthByteOverwritesTheTopAndSetsGrossError_C94Page15()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            for (int i = 0; i < 17; i++)
            {
                b.Wr(Ncr53C90Bench.RegFifo, (byte)(0x40 + i));
            }

            Assert.That(b.Rd(Ncr53C90Bench.RegFlags) & 0x1F, Is.EqualTo(16));
            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x40, Is.EqualTo(0x40), "gross error: top of FIFO overwritten");
            for (int i = 0; i < 15; i++)
            {
                Assert.That(b.Rd(Ncr53C90Bench.RegFifo), Is.EqualTo(0x40 + i));
            }

            Assert.That(b.Rd(Ncr53C90Bench.RegFifo), Is.EqualTo(0x50), "the top place holds the last byte written");
        }

        [Test]
        public void Fifo_FlushCommandEmptiesIt_C90Page39()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Fill(1, 2, 3);
            b.Command(CommandCode.FlushFIFO);
            Assert.That(b.Rd(Ncr53C90Bench.RegFlags) & 0x1F, Is.EqualTo(0));
            Assert.That(b.Irq, Is.False, "flush gives no interrupt");
        }

        [Test]
        public void Fifo_DmaCyclesReachItWithoutAnAddress_C94Page14()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Chip.DmaWrite(0x11);
            b.Chip.DmaWrite(0x22);
            Assert.That(b.Rd(Ncr53C90Bench.RegFlags) & 0x1F, Is.EqualTo(2));
            Assert.That(b.Chip.DmaRead(), Is.EqualTo(0x11));
            Assert.That(b.Rd(Ncr53C90Bench.RegFifo), Is.EqualTo(0x22));
        }

        // ── Command register: 53C90 data sheet page 31 ──

        [Test]
        public void CommandRegister_ReadsBackTheCommand_C90Page31()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Command(CommandCode.FlushFIFO);
            Assert.That(b.Rd(Ncr53C90Bench.RegCommand), Is.EqualTo(0x01));
            b.Command(CommandCode.NOP, dma: true);
            Assert.That(b.Rd(Ncr53C90Bench.RegCommand), Is.EqualTo(0x80));
        }

        // ── Status register: 53C90 data sheet page 31, 53C90A manual page 12 ──

        [Test]
        public void Status_LowThreeBitsFollowThePhaseLines_C90Page31()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            for (int phase = 0; phase < 8; phase++)
            {
                b.Device.Drive((RetroCore.Buses.SCSI.SCSIControl)phase, (RetroCore.Buses.SCSI.SCSIControl)7);
                Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x07, Is.EqualTo(phase));
            }
        }

        [Test]
        public void Status_Bit7ShowsTheInterruptOnTheLaterChipsOnly_C90APage12()
        {
            for (int i = 0; i < s_allModels.Length; i++)
            {
                Ncr53C90Bench b = new Ncr53C90Bench(s_allModels[i]);
                Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x80, Is.EqualTo(0));
                b.Wr(Ncr53C90Bench.RegCommand, 0x7F);
                Assert.That(b.Irq, Is.True);
                int expected = s_allModels[i] == Ncr53C90Model.Ncr53C90 ? 0 : 0x80;
                Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x80, Is.EqualTo(expected), s_allModels[i].ToString());
            }
        }

        [Test]
        public void Status_LatchedPhaseOnThe53C94_C94Page25()
        {
            Ncr53C90Bench b = new Ncr53C90Bench(Ncr53C90Model.Ncr53C94);
            b.Wr(Ncr53C90Bench.RegConfig2, 0x40);
            b.Device.Drive((RetroCore.Buses.SCSI.SCSIControl)3, (RetroCore.Buses.SCSI.SCSIControl)7);
            b.Wr(Ncr53C90Bench.RegCommand, 0x7F);
            b.Device.Drive((RetroCore.Buses.SCSI.SCSIControl)5, (RetroCore.Buses.SCSI.SCSIControl)7);
            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x07, Is.EqualTo(3), "held from the interrupt");
            b.Rd(Ncr53C90Bench.RegInterrupt);
            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x07, Is.EqualTo(5), "live again after the read");
        }

        // ── Interrupt register: 53C90 data sheet page 32, 53C94 data sheet page 14 ──

        [Test]
        public void Interrupt_ReadClearsRegisterLineSequenceStepAndErrorBits_C90Page32()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            for (int i = 0; i < 17; i++)
            {
                b.Wr(Ncr53C90Bench.RegFifo, 0);
            }

            b.Wr(Ncr53C90Bench.RegCommand, 0x7F);
            Assert.That(b.Irq, Is.True);
            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x40, Is.EqualTo(0x40));

            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x40), "illegal command");
            Assert.That(b.Irq, Is.False);
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x40, Is.EqualTo(0), "gross error cleared with the interrupt");
            Assert.That(b.Rd(Ncr53C90Bench.RegSequence) & 0x07, Is.EqualTo(0));
        }

        [Test]
        public void Interrupt_ReadWithoutAnInterruptClearsNothing_C90Page32()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            for (int i = 0; i < 17; i++)
            {
                b.Wr(Ncr53C90Bench.RegFifo, 0);
            }

            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x40, Is.EqualTo(0x40), "only a read while the line is active clears");
        }

        [Test]
        public void Interrupt_SecondInterruptWaitsBehindTheFirst_C94Page14()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Wr(Ncr53C90Bench.RegCommand, 0x7F);
            b.Command(CommandCode.DisableSelectionReselection);
            Assert.That(b.IrqRises, Is.EqualTo(1));
            Assert.That(b.Chip.InterruptStatus, Is.EqualTo(0x40), "the first is shown alone");

            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x40));
            Assert.That(b.Irq, Is.True, "the line is driven again for the second");
            Assert.That(b.IrqFalls, Is.EqualTo(1));
            Assert.That(b.IrqRises, Is.EqualTo(2));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x08));
            Assert.That(b.Irq, Is.False);
        }

        [Test]
        public void PeekByte_HasNoEffectOnTheChip()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Fill(0x77);
            b.Wr(Ncr53C90Bench.RegCommand, 0x7F);
            Assert.That(b.Chip.PeekByte(Ncr53C90Bench.RegFifo), Is.EqualTo(0x77));
            Assert.That(b.Chip.PeekByte(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x40));
            Assert.That(b.Chip.FifoCount, Is.EqualTo(1));
            Assert.That(b.Irq, Is.True);
        }

        // ── Configuration 1: 53C90 data sheet page 33 ──

        [Test]
        public void Configuration1_EveryBitReadsBack_C90Page33()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            for (int bit = 0; bit < 8; bit++)
            {
                b.Wr(Ncr53C90Bench.RegConfig1, (byte)(1 << bit));
                Assert.That(b.Rd(Ncr53C90Bench.RegConfig1), Is.EqualTo(1 << bit));
            }
        }

        [Test]
        public void Configuration1_SlowCableBitMakesTheDataSetupThreeClocks_C90Page34()
        {
            Assert.That(ClocksFromReqToAck(0x07), Is.EqualTo(2), "two clocks of data setup");
            Assert.That(ClocksFromReqToAck(0x87), Is.EqualTo(3), "three in slow cable mode");
        }

        // ── Clock conversion: 53C90 data sheet page 34, 53C94 data sheet page 24 ──

        [Test]
        public void ClockConversion_HoldsThreeBits_AndResetGivesTwo_C90Page34()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            Assert.That(b.Chip.ClockConversion, Is.EqualTo(2));
            b.Wr(Ncr53C90Bench.RegClock, 0xFD);
            Assert.That(b.Chip.ClockConversion, Is.EqualTo(5));
            Assert.That(b.Rd(Ncr53C90Bench.RegClock), Is.EqualTo(0), "write only");
        }

        // ── Destination ID and time-out: 53C90 data sheet page 32 ──

        [Test]
        public void DestinationIdAndTimeout_AreWriteOnlyAtTheStatusAndInterruptAddresses_C90Page32()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Wr(Ncr53C90Bench.RegDestination, 0xFD);
            b.Wr(Ncr53C90Bench.RegTimeout, 0x99);
            Assert.That(b.Chip.DestinationId, Is.EqualTo(5), "three bits");
            Assert.That(b.Chip.SelectTimeout, Is.EqualTo(0x99));
            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0xF8, Is.EqualTo(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0));
        }

        // ── Test register: 53C90 data sheet page 34 ──

        [Test]
        public void TestRegister_ForcesAModeOnlyWithTheChipTestBit_C90Page34()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Wr(Ncr53C90Bench.RegTest, 0x02);
            Assert.That(b.Chip.CheckValidCommand((byte)CommandCode.SetATN), Is.False, "no test mode: the write is lost");

            b.Wr(Ncr53C90Bench.RegConfig1, 0x0F);
            b.Wr(Ncr53C90Bench.RegTest, 0x02);
            Assert.That(b.Chip.CheckValidCommand((byte)CommandCode.SetATN), Is.True, "forced initiator mode");
            Assert.That(b.Chip.CheckValidCommand((byte)CommandCode.SendData), Is.False);

            b.Wr(Ncr53C90Bench.RegTest, 0x01);
            Assert.That(b.Chip.CheckValidCommand((byte)CommandCode.SendData), Is.True, "forced target mode");
        }

        // ── Configuration 2 and 3, FIFO flags: what each model has ──

        [Test]
        public void Configuration2_FirstChipHasNone_C90AHasFiveBits_C94HasEight_C90APage22_C94Page25()
        {
            byte[] mask = { 0x00, 0x1F, 0xFF };
            for (int i = 0; i < s_allModels.Length; i++)
            {
                Ncr53C90Bench b = new Ncr53C90Bench(s_allModels[i]);
                for (int bit = 0; bit < 8; bit++)
                {
                    b.Wr(Ncr53C90Bench.RegConfig2, (byte)(1 << bit));
                    Assert.That(b.Rd(Ncr53C90Bench.RegConfig2), Is.EqualTo((1 << bit) & mask[i]), s_allModels[i] + " bit " + bit);
                }
            }
        }

        [Test]
        public void Configuration3_OnlyThe53C94HasIt_ThreeBits_C94Page26()
        {
            byte[] mask = { 0x00, 0x00, 0x07 };
            for (int i = 0; i < s_allModels.Length; i++)
            {
                Ncr53C90Bench b = new Ncr53C90Bench(s_allModels[i]);
                b.Wr(Ncr53C90Bench.RegConfig3, 0xFF);
                Assert.That(b.Rd(Ncr53C90Bench.RegConfig3), Is.EqualTo(mask[i]), s_allModels[i].ToString());
            }
        }

        [Test]
        public void ReservedAddresses_ReadZero()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            for (byte register = 9; register < 16; register++)
            {
                b.Wr(register, 0xFF);
            }

            for (byte register = 13; register < 16; register++)
            {
                Assert.That(b.Rd(register), Is.EqualTo(0));
            }
        }

        private static int ClocksFromReqToAck(byte configuration1)
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Connect2(Ncr53C90Bench.PhaseDataOut, 1);
            b.Wr(Ncr53C90Bench.RegConfig1, configuration1);
            b.Fill(0x5A);
            b.Command(CommandCode.TransferInfo);

            // The chip looks at REQ on a clock and puts the byte on the data lines; ACK follows
            // after the setup time.
            int clocks = 0;
            while (b.Bus.DataRead() != 0x5A && clocks < 50)
            {
                b.Clock();
                clocks++;
            }

            Assert.That(b.Bus.DataRead(), Is.EqualTo(0x5A), "the byte is on the data lines");
            int setup = 0;
            while (!b.Line(RetroCore.Buses.SCSI.SCSIControl.Acknowledge) && setup < 50)
            {
                b.Clock();
                setup++;
            }

            return setup;
        }
    }
}
