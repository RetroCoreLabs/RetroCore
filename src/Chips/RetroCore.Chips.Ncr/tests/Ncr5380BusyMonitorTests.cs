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
    /// MONITOR BUSY, the BUSY ERROR latch and the loss of BSY interrupt (pages 13, 16 and 22).
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public sealed class Ncr5380BusyMonitorTests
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
        /// Page 13: with MONITOR BUSY set, BSY going false makes an interrupt. Page 16: BUSY
        /// ERROR reads 1.
        /// </summary>
        [Test]
        public void LossOfBsy_WithMonitorBusy_InterruptsAndSetsBusyError()
        {
            _b.Other.Drive(SCSIControl.Busy);
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeMonitorBusy);
            _b.Clock(10);
            Assert.That(_b.Irq, Is.False, "BSY is true");
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasBusyError), Is.False);

            _b.Other.Drive(0);
            Assert.That(_b.Irq, Is.True);
            Assert.That(_b.IrqRises, Is.EqualTo(1));
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasBusyError), Is.True);
        }

        /// <summary>
        /// Page 13: without MONITOR BUSY the chip does not look at BSY.
        /// </summary>
        [Test]
        public void LossOfBsy_WithoutMonitorBusy_DoesNothing()
        {
            _b.Other.Drive(SCSIControl.Busy);
            _b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrAtn);
            _b.Other.Drive(0);
            _b.Clock(10);
            Assert.That(_b.Irq, Is.False);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasBusyError), Is.False);
            Assert.That(_b.Read(Ncr5380Bench.Icr), Is.EqualTo(Ncr5380Bits.IcrAtn));
        }

        /// <summary>
        /// Page 13: at a loss of BSY "the lower 6 bits of the Initiator Command Register are
        /// reset (0) and all signals are removed from the SCSI bus". ASSERT RST is bit 7 and
        /// stays.
        /// </summary>
        [Test]
        public void LossOfBsy_ResetsTheLineBits_AndRemovesTheSignals()
        {
            _b.Other.Drive(SCSIControl.Busy);
            _b.Write(Ncr5380Bench.Data, 0xFF);
            _b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrAtn | Ncr5380Bits.IcrAck | Ncr5380Bits.IcrSel | Ncr5380Bits.IcrDataBus);
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeMonitorBusy);
            Assert.That(_b.Line(SCSIControl.Attention), Is.True);

            _b.Other.Drive(0);
            Assert.That(_b.Read(Ncr5380Bench.Icr), Is.EqualTo(0));
            Assert.That(_b.Other.BusLines, Is.EqualTo((SCSIControl)0));
            Assert.That(_b.Other.BusData, Is.EqualTo(0x00));
        }

        /// <summary>
        /// Page 16: a loss of BSY "will disable any SCSI outputs", so the target lines of a chip
        /// in target mode go too, though Target Command keeps its bits.
        /// </summary>
        [Test]
        public void LossOfBsy_AlsoTurnsTheTargetLinesOff()
        {
            _b.Other.Drive(SCSIControl.Busy);
            _b.Write(Ncr5380Bench.Tcr, Ncr5380Bits.TcrIo | Ncr5380Bits.TcrReq);
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeTarget | Ncr5380Bits.ModeMonitorBusy);
            Assert.That(_b.Line(SCSIControl.Request), Is.True);

            _b.Other.Drive(0);
            Assert.That(_b.Other.BusLines, Is.EqualTo((SCSIControl)0));
            Assert.That(_b.Read(Ncr5380Bench.Tcr), Is.EqualTo(Ncr5380Bits.TcrIo | Ncr5380Bits.TcrReq));
        }

        /// <summary>
        /// Page 16: a loss of BSY "will reset the DMA MODE bit", which ends the DMA request.
        /// </summary>
        [Test]
        public void LossOfBsy_ResetsDmaMode()
        {
            _b.Other.Drive(SCSIControl.Busy);
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeMonitorBusy | Ncr5380Bits.ModeDma);
            _b.Write(Ncr5380Bench.BusAndStatus, 0);
            Assert.That(_b.Drq, Is.True);

            _b.Other.Drive(0);
            Assert.That(_b.Read(Ncr5380Bench.Mode), Is.EqualTo(Ncr5380Bits.ModeMonitorBusy));
            Assert.That(_b.Drq, Is.False);
        }

        /// <summary>
        /// A read of address 7 resets BUSY ERROR, but while its two conditions still hold it is set again, with a
        /// new interrupt.
        /// </summary>
        /// <remarks>
        /// Page 17 has the reset. Page 16 calls it a "level-sensitive latch ... set whenever the MONITOR BUSY bit
        /// is true and BSY is false".
        /// </remarks>
        [Test]
        public void BusyError_IsSetAgain_WhileMonitorBusyIsTrueAndBsyFalse()
        {
            _b.Other.Drive(SCSIControl.Busy);
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeMonitorBusy);
            _b.Other.Drive(0);
            _b.Read(Ncr5380Bench.ResetIrq);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasBusyError), Is.True);
            Assert.That(_b.Irq, Is.True);
            Assert.That(_b.IrqRises, Is.EqualTo(2));
        }

        /// <summary>
        /// Pages 16 and 17: with MONITOR BUSY written 0 first, the read of address 7 clears BUSY
        /// ERROR and the interrupt for good.
        /// </summary>
        [Test]
        public void BusyError_StaysCleared_OnceMonitorBusyIsOff()
        {
            _b.Other.Drive(SCSIControl.Busy);
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeMonitorBusy);
            _b.Other.Drive(0);
            _b.Write(Ncr5380Bench.Mode, 0);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasBusyError), Is.True, "a latch: still set");
            _b.Read(Ncr5380Bench.ResetIrq);
            _b.Clock(10);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasBusyError), Is.False);
            Assert.That(_b.Irq, Is.False);
        }

        /// <summary>
        /// Page 16: BUSY ERROR is a latch: BSY coming back does not clear it.
        /// </summary>
        [Test]
        public void BusyError_StaysWhenBsyComesBack()
        {
            _b.Other.Drive(SCSIControl.Busy);
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeMonitorBusy);
            _b.Other.Drive(0);
            _b.Other.Drive(SCSIControl.Busy);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasBusyError), Is.True);
            _b.Read(Ncr5380Bench.ResetIrq);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasBusyError), Is.False, "BSY is true now: cleared for good");
            Assert.That(_b.Irq, Is.False);
        }

        /// <summary>
        /// Page 16: "set whenever the MONITOR BUSY bit is true and BSY is false": writing
        /// MONITOR BUSY on a free bus sets the latch at once.
        /// </summary>
        [Test]
        public void MonitorBusy_SetOnAFreeBus_SetsBusyErrorAtOnce()
        {
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeMonitorBusy);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasBusyError), Is.True);
            Assert.That(_b.Irq, Is.True);
        }

        /// <summary>
        /// Page 16: while BUSY ERROR is set the outputs stay off, also for bits written after it.
        /// A read of address 7 lets them out again.
        /// </summary>
        [Test]
        public void BusyError_KeepsTheOutputsOff_UntilItIsReset()
        {
            _b.Other.Drive(SCSIControl.Busy);
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeMonitorBusy);
            _b.Other.Drive(0);
            _b.Write(Ncr5380Bench.Mode, 0);
            _b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrAtn);
            Assert.That(_b.Line(SCSIControl.Attention), Is.False, "latch set: off");
            _b.Read(Ncr5380Bench.ResetIrq);
            Assert.That(_b.Line(SCSIControl.Attention), Is.True, "latch reset: on");
        }

        /// <summary>
        /// Page 22: the interrupt comes when BSY has been false "for at least a bus settle
        /// delay" (400 ns). With the times of the manual a shorter gap in BSY makes none.
        /// </summary>
        [Test]
        public void LossOfBsy_WithManualTimes_WaitsABusSettleDelay()
        {
            const int ClockHz = 5_000_000;
            Ncr5380Bench bench = new Ncr5380Bench(clockHz: ClockHz);
            int settle = bench.Chip.Timing.BusSettle;

            bench.Other.Drive(SCSIControl.Busy);
            bench.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeMonitorBusy);
            bench.Other.Drive(0);
            bench.Clock(settle - 1);
            Assert.That(bench.Irq, Is.False, "one clock early");
            bench.Other.Drive(SCSIControl.Busy);
            bench.Clock(settle);
            Assert.That(bench.Irq, Is.False, "BSY came back inside the delay");

            bench.Other.Drive(0);
            bench.Clock(settle);
            Assert.That(bench.Irq, Is.True);
            Assert.That(bench.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasBusyError), Is.True);
        }
    }
}
