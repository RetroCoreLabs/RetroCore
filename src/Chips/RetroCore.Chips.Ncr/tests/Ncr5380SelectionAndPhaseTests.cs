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
    /// The selection and reselection interrupt (pages 15, 19 and 20) and the phase mismatch
    /// interrupt (pages 16 and 22).
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public sealed class Ncr5380SelectionAndPhaseTests
    {
        private const int OwnIdBit = 0x80;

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
        /// Page 19: the interrupt comes when SEL is true, the chip's ID bit is on the data bus
        /// and BSY is false. Page 20: Current SCSI Bus Status then shows SEL, and the IRQ bit is
        /// set.
        /// </summary>
        [Test]
        public void Selection_WithTheChipsId_Interrupts()
        {
            _b.Write(Ncr5380Bench.Status, OwnIdBit);
            OtherSelects(OwnIdBit | 0x01, 0);

            Assert.That(_b.Irq, Is.True);
            Assert.That(_b.IrqRises, Is.EqualTo(1));
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasIrq), Is.True);
            Assert.That(_b.Read(Ncr5380Bench.Status), Is.EqualTo(Ncr5380Bits.StatusSel), "SEL true, I/O false: a selection");
            Assert.That(_b.Read(Ncr5380Bench.Data), Is.EqualTo(OwnIdBit | 0x01), "the program reads both IDs");
        }

        /// <summary>
        /// Page 19: while BSY is still true (the arbitration of the other device) there is no
        /// interrupt.
        /// </summary>
        [Test]
        public void Selection_WhileBsyIsTrue_DoesNotInterrupt()
        {
            _b.Write(Ncr5380Bench.Status, OwnIdBit);
            _b.Other.PutData(OwnIdBit | 0x01);
            _b.Other.Drive(SCSIControl.Busy | SCSIControl.Select);
            _b.Clock(10);
            Assert.That(_b.Irq, Is.False);
        }

        /// <summary>
        /// Page 15: "This interrupt can be disabled by resetting all bits in this register."
        /// </summary>
        [Test]
        public void Selection_WithSelectEnableZero_DoesNotInterrupt()
        {
            _b.Write(Ncr5380Bench.Status, 0x00);
            OtherSelects(0xFF, 0);
            _b.Clock(10);
            Assert.That(_b.Irq, Is.False);
        }

        /// <summary>
        /// Page 15: only a data line whose Select Enable bit is set counts. Each of the eight
        /// lines is tried against each of the eight bits.
        /// </summary>
        [Test]
        public void Selection_NeedsADataLineThatIsEnabled()
        {
            for (int enabled = 0; enabled < 8; enabled++)
            {
                for (int line = 0; line < 8; line++)
                {
                    Ncr5380Bench bench = new Ncr5380Bench();
                    bench.Write(Ncr5380Bench.Status, 1 << enabled);
                    bench.Other.PutData((byte)(1 << line));
                    bench.Other.Drive(SCSIControl.Select);
                    Assert.That(bench.Irq, Is.EqualTo(enabled == line), "Select Enable bit " + enabled + ", data line " + line);
                }
            }
        }

        /// <summary>
        /// Page 20: a reselection is the same interrupt with I/O true; the program tells the two
        /// apart in Current SCSI Bus Status.
        /// </summary>
        [Test]
        public void Reselection_Interrupts_AndShowsIo()
        {
            _b.Write(Ncr5380Bench.Status, OwnIdBit);
            OtherSelects(OwnIdBit | 0x01, SCSIControl.Input);
            Assert.That(_b.Irq, Is.True);
            Assert.That(_b.Read(Ncr5380Bench.Status), Is.EqualTo(Ncr5380Bits.StatusSel | Ncr5380Bits.StatusIo));
        }

        /// <summary>
        /// One selection makes one interrupt: after address 7 is read the interrupt does not come
        /// back while the same selection stays on the bus. The manual does not say whether the
        /// latch is set by the level or by its start; the start is used.
        /// </summary>
        [Test]
        public void Selection_InterruptsOncePerSelection()
        {
            _b.Write(Ncr5380Bench.Status, OwnIdBit);
            OtherSelects(OwnIdBit, 0);
            _b.Read(Ncr5380Bench.ResetIrq);
            _b.Clock(10);
            Assert.That(_b.Irq, Is.False, "same selection");

            _b.Other.Drive(0);
            OtherSelects(OwnIdBit, 0);
            Assert.That(_b.Irq, Is.True, "a new selection");
            Assert.That(_b.IrqRises, Is.EqualTo(2));
        }

        /// <summary>
        /// Page 19: the condition is made of the levels on the chip's pins, and it does not say
        /// "from another device". A program that selects a target while its own ID is in Select
        /// Enable gets the interrupt from its own selection.
        /// </summary>
        [Test]
        public void Selection_ByTheChipItself_InterruptsWhenItsOwnIdIsEnabled()
        {
            _b.Write(Ncr5380Bench.Status, OwnIdBit);
            _b.Write(Ncr5380Bench.Data, OwnIdBit | 0x01);
            _b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrBsy | Ncr5380Bits.IcrSel | Ncr5380Bits.IcrDataBus);
            Assert.That(_b.Irq, Is.False, "BSY still true");
            _b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrSel | Ncr5380Bits.IcrDataBus);
            Assert.That(_b.Irq, Is.True, "SEL, own ID bit and BSY false on the pins");
        }

        /// <summary>
        /// The same selection with Select Enable zero, as the drivers for real machines do it:
        /// no interrupt.
        /// </summary>
        [Test]
        public void Selection_ByTheChipItself_WithSelectEnableZero_DoesNotInterrupt()
        {
            _b.Write(Ncr5380Bench.Status, 0);
            _b.Write(Ncr5380Bench.Data, OwnIdBit | 0x01);
            _b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrBsy | Ncr5380Bits.IcrSel | Ncr5380Bits.IcrDataBus);
            _b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrSel | Ncr5380Bits.IcrDataBus);
            Assert.That(_b.Irq, Is.False);
        }

        /// <summary>
        /// Page 19: BSY must be false "for at least a bus settle delay" (400 ns). With the times
        /// of the manual the interrupt comes after that delay, and a selection that ends sooner
        /// makes none.
        /// </summary>
        [Test]
        public void Selection_WithManualTimes_WaitsABusSettleDelay()
        {
            const int ClockHz = 5_000_000;
            Ncr5380Bench bench = new Ncr5380Bench(clockHz: ClockHz);
            int settle = bench.Chip.Timing.BusSettle;
            Assert.That(settle, Is.EqualTo(2), "400 ns at 200 ns a clock");

            bench.Write(Ncr5380Bench.Status, OwnIdBit);
            bench.Other.PutData(OwnIdBit);
            bench.Other.Drive(SCSIControl.Select);
            bench.Clock(settle - 1);
            Assert.That(bench.Irq, Is.False, "one clock early");
            bench.Other.Drive(SCSIControl.Select | SCSIControl.Busy);
            bench.Clock(settle);
            Assert.That(bench.Irq, Is.False, "BSY came back inside the delay");

            bench.Other.Drive(SCSIControl.Select);
            bench.Clock(settle);
            Assert.That(bench.Irq, Is.True, "a full delay");
        }

        /// <summary>
        /// Page 22: with DMA MODE active, a phase mismatch when REQ goes from false to true makes
        /// an interrupt.
        /// </summary>
        [Test]
        public void PhaseMismatch_AtReqRising_InDmaMode_Interrupts()
        {
            _b.TargetHoldsBus(0);
            _b.Write(Ncr5380Bench.Tcr, 0);
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeDma);
            _b.Other.Drive(SCSIControl.Busy | SCSIControl.Control | SCSIControl.Input);
            Assert.That(_b.Irq, Is.False, "the lines changed, REQ did not");
            _b.Other.Assert(SCSIControl.Request);
            Assert.That(_b.Irq, Is.True);
            Assert.That(_b.IrqRises, Is.EqualTo(1));
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasPhaseMatch), Is.False, "page 20: the program finds the cause here");
        }

        /// <summary>
        /// Page 22: the interrupt needs DMA MODE. Without it a mismatch at REQ makes none.
        /// </summary>
        [Test]
        public void PhaseMismatch_WithoutDmaMode_DoesNotInterrupt()
        {
            _b.TargetHoldsBus(SCSIControl.Control | SCSIControl.Input);
            _b.Write(Ncr5380Bench.Tcr, 0);
            _b.Other.Assert(SCSIControl.Request);
            _b.Clock(10);
            Assert.That(_b.Irq, Is.False);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasPhaseMatch), Is.False);
        }

        /// <summary>
        /// Page 22: with matching phase lines REQ makes no interrupt.
        /// </summary>
        [Test]
        public void PhaseMatch_AtReqRising_DoesNotInterrupt()
        {
            _b.TargetHoldsBus(SCSIControl.Control | SCSIControl.Input);
            _b.Write(Ncr5380Bench.Tcr, Ncr5380Bits.TcrCd | Ncr5380Bits.TcrIo);
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeDma);
            _b.Other.Assert(SCSIControl.Request);
            Assert.That(_b.Irq, Is.False);
        }

        /// <summary>
        /// Page 22: the moment is REQ going true. Phase lines that change while REQ is already
        /// true make no interrupt.
        /// </summary>
        [Test]
        public void PhaseChange_WhileReqStaysTrue_DoesNotInterrupt()
        {
            _b.TargetHoldsBus(0);
            _b.Write(Ncr5380Bench.Tcr, 0);
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeDma);
            _b.Other.Assert(SCSIControl.Request);
            _b.Other.Drive(SCSIControl.Busy | SCSIControl.Request | SCSIControl.Message);
            _b.Clock(10);
            Assert.That(_b.Irq, Is.False);
        }

        /// <summary>
        /// Page 22: "A phase mismatch prevents the recognition of REQ": in a DMA send the chip
        /// does not answer the REQ with ACK.
        /// </summary>
        [Test]
        public void PhaseMismatch_InDmaSend_GivesNoAck()
        {
            _b.TargetHoldsBus(0);
            _b.Write(Ncr5380Bench.Tcr, 0);
            _b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrDataBus);
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeDma);
            _b.Write(Ncr5380Bench.BusAndStatus, 0);
            _b.Chip.DmaWrite(0x11);

            _b.Other.Drive(SCSIControl.Busy | SCSIControl.Control | SCSIControl.Input);
            _b.Other.Assert(SCSIControl.Request);
            _b.Clock(10);
            Assert.That(_b.Line(SCSIControl.Acknowledge), Is.False);
            Assert.That(_b.Irq, Is.True);

            _b.Other.Drive(SCSIControl.Busy | SCSIControl.Request);
            Assert.That(_b.Line(SCSIControl.Acknowledge), Is.True, "the same byte goes out when the phase matches");
        }

        // Another device wins the bus and selects: SEL and BSY with both ID bits, then BSY goes
        // false.
        private void OtherSelects(byte ids, SCSIControl extra)
        {
            _b.Other.PutData(ids);
            _b.Other.Drive(SCSIControl.Busy | SCSIControl.Select | extra);
            _b.Other.Drive(SCSIControl.Select | extra);
        }
    }
}
