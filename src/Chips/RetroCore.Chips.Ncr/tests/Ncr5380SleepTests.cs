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

using RetroCore.Abstractions.Scheduling;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Ncr.SCSI.NCR5380;
using NUnit.Framework;

namespace RetroCore.Chips.Ncr.Tests
{
    /// <summary>
    /// Sleeping: the chip asks for no clock while no wait runs, and one call for K clocks leaves
    /// the chip exactly where K single clocks leave it. The waits are the times of the manual
    /// (tables 11.3 to 11.10, pages 27 to 33), so that there is something to count.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public sealed class Ncr5380SleepTests
    {
        private const int ClockHz = 20_000_000;

        private int _wakes;

        /// <summary>
        /// A story of arbitration, selection, a DMA receive, a loss of BSY and a bus reset is run twice:
        /// once with single bus clocks, once with one call per gap.
        /// </summary>
        /// <param name="gap">
        /// Number of clocks between two steps of the story.
        /// </param>
        /// <remarks>
        /// After every gap both chips show the same registers, lines and pins. Gaps of 1 to 17 clocks.
        /// </remarks>
        [Test]
        public void OneCallForKClocks_EqualsKSingleClocks([Range(1, 17)] int gap)
        {
            Ncr5380Bench single = NewBench();
            Ncr5380Bench skipping = NewBench();
            bool sawInterrupt = false;
            bool sawData = false;
            for (int step = 0; ; step++)
            {
                bool more = Act(single, step);
                Act(skipping, step);
                if (!more) break;
                single.Clock(gap);
                skipping.Bus.Run(gap);
                Assert.That(Snapshot(skipping), Is.EqualTo(Snapshot(single)), "after step " + step);
                sawInterrupt |= single.Irq;
                sawData |= single.Other.Received.Count > 0;
            }
            Assert.That(sawInterrupt, Is.True, "the story must reach an interrupt, or it compares nothing");
            Assert.That(sawData, Is.True, "the story must move bytes, or it compares nothing");
        }

        /// <summary>
        /// The same for the chip's own clock entry: one call with K clocks equals K calls with
        /// one clock. The wait is the 2200 ns before arbitration (table 11.10).
        /// </summary>
        /// <param name="clocks">
        /// Number of clocks.
        /// </param>
        [Test]
        public void ChipClock_WithKClocks_EqualsKTicks([Values(1, 2, 43, 44, 45, 100)] int clocks)
        {
            Ncr5380Bench single = NewBench();
            Ncr5380Bench skipping = NewBench();
            Assert.That(single.Chip.Timing.ArbitrationStart, Is.EqualTo(44), "2200 ns at 50 ns a clock");
            single.BusComesFree();
            skipping.BusComesFree();
            single.Write(Ncr5380Bench.Data, 0x80);
            single.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeArbitrate);
            skipping.Write(Ncr5380Bench.Data, 0x80);
            skipping.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeArbitrate);

            for (int i = 0; i < clocks; i++) single.Chip.Tick();
            skipping.Chip.Clock(new SchedulerTick(0, 0, clocks));

            Assert.That(Snapshot(skipping), Is.EqualTo(Snapshot(single)));
            Assert.That(single.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrAipOrTest), Is.EqualTo(clocks >= 44));
        }

        /// <summary>
        /// A tick that carries no clock count is one clock.
        /// </summary>
        [Test]
        public void ChipClock_WithAnEmptyTick_IsOneClock()
        {
            Ncr5380Bench bench = NewBench();
            bench.BusComesFree();
            bench.Write(Ncr5380Bench.Data, 0x80);
            bench.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeArbitrate);
            for (int i = 0; i < 43; i++) bench.Chip.Clock(default(SchedulerTick));
            Assert.That(bench.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrAipOrTest), Is.False);
            bench.Chip.Clock(default(SchedulerTick));
            Assert.That(bench.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrAipOrTest), Is.True);
        }

        /// <summary>
        /// A chip with nothing to wait for asks for no clock at all, and a running wait lets the
        /// bus skip exactly the clocks before the one that ends it.
        /// </summary>
        [Test]
        public void Bus_SleepsUntilAWaitEnds()
        {
            Ncr5380Bench bench = NewBench();
            Assert.That(bench.Bus.ClocksUntilWork(), Is.EqualTo(long.MaxValue), "idle");
            bench.Other.Drive(SCSIControl.Busy);
            Assert.That(bench.Bus.ClocksUntilWork(), Is.EqualTo(long.MaxValue), "a busy bus: nothing to time");
            bench.Other.Drive(0);
            bench.Write(Ncr5380Bench.Data, 0x80);
            bench.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeArbitrate);
            Assert.That(bench.Bus.ClocksUntilWork(), Is.EqualTo(43), "44 clocks of wait before arbitration: 43 can be skipped");
            bench.Clock(40);
            Assert.That(bench.Bus.ClocksUntilWork(), Is.EqualTo(3));
            bench.Clock(3);
            Assert.That(bench.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrAipOrTest), Is.False, "one clock early");
            bench.Clock(1);
            Assert.That(bench.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrAipOrTest), Is.True);
            Assert.That(bench.Bus.ClocksUntilWork(), Is.EqualTo(long.MaxValue), "arbitrating: nothing left to wait for");
        }

        /// <summary>
        /// A wait ends at its own clock and not at a look that comes before it: a register write
        /// one clock before the end makes the chip look at its conditions, and the wait still
        /// runs.
        /// </summary>
        [Test]
        public void ALookOneClockBeforeAWaitEnds_DoesNotEndIt()
        {
            Ncr5380Bench bench = NewBench();
            bench.BusComesFree();
            bench.Write(Ncr5380Bench.Data, 0x80);
            bench.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeArbitrate);
            bench.Clock(43);
            bench.Write(Ncr5380Bench.Tcr, 0);
            Assert.That(bench.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrAipOrTest), Is.False, "43 of 44 clocks");
            bench.Clock(1);
            Assert.That(bench.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrAipOrTest), Is.True);
        }

        /// <summary>
        /// Page 18, the bus-free filter: it times the free bus whether ARBITRATE is set or not,
        /// and the chip stays awake only until the filter is through. After that the bus can
        /// sleep for any time, and arbitration begins with the write of the bit.
        /// </summary>
        [Test]
        public void TheBusFreeFilter_CountsTheClocksOfASleepingBus()
        {
            Ncr5380Bench bench = NewBench();
            bench.Other.Drive(SCSIControl.Busy);
            bench.Other.Drive(0);
            Assert.That(bench.Bus.ClocksUntilWork(), Is.EqualTo(43), "the filter times the free bus");
            bench.Bus.Run(44);
            Assert.That(bench.Bus.ClocksUntilWork(), Is.EqualTo(long.MaxValue), "the filter is through: the chip sleeps");
            bench.Bus.Run(100);
            bench.Write(Ncr5380Bench.Data, 0x80);
            bench.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeArbitrate);
            Assert.That(bench.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrAipOrTest), Is.True);
        }

        /// <summary>
        /// The same through the chip's own clock call, which is how a board without a bus clock
        /// of its own brings the chip up to date after a sleep.
        /// </summary>
        [Test]
        public void TheBusFreeFilter_CountsTheClocksOfOneChipCall()
        {
            Ncr5380Bench bench = NewBench();
            bench.Other.Drive(SCSIControl.Busy);
            bench.Other.Drive(0);
            bench.Chip.Clock(new SchedulerTick(0, 0, 100));
            bench.Write(Ncr5380Bench.Data, 0x80);
            bench.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeArbitrate);
            Assert.That(bench.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrAipOrTest), Is.True);
        }

        /// <summary>
        /// As built, a chip with a clock rate waits the times of the manual. The one switch
        /// <see cref="Ncr5380Timing.ZeroWaits"/> turns every wait of a new chip to zero: such a
        /// chip never asks for a clock, whatever it is doing.
        /// </summary>
        [Test]
        [NonParallelizable]
        public void TheOneSwitch_TurnsEveryWaitOfANewChipToZero()
        {
            Assert.That(Ncr5380Timing.ZeroWaits, Is.False, "off as built");
            Ncr5380Bench real = new Ncr5380Bench(clockHz: ClockHz);
            Assert.That(real.Chip.Timing.ArbitrationStart, Is.EqualTo(44), "the manual's 2200 ns");
            Assert.That(real.Chip.Timing.BusSettle, Is.EqualTo(8), "the manual's 400 ns");

            Ncr5380Bench zero;
            Ncr5380Timing.ZeroWaits = true;
            try
            {
                zero = new Ncr5380Bench(clockHz: ClockHz);
            }
            finally
            {
                Ncr5380Timing.ZeroWaits = false;
            }
            Assert.That(zero.Chip.Timing, Is.SameAs(Ncr5380Timing.None));
            zero.Write(Ncr5380Bench.Data, 0x80);
            zero.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeArbitrate);
            Assert.That(zero.Bus.ClocksUntilWork(), Is.EqualTo(long.MaxValue));
            Assert.That(zero.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrAipOrTest), Is.True, "no wait: arbitration began in the write");
        }

        /// <summary>
        /// Every time the manual gives, as clocks of a 20 MHz bus (50 ns a clock), rounded up to
        /// whole clocks. Bus settle delay 400 ns (pages 18, 19 and 22); bus free to arbitration
        /// 2200 ns and bus clear from SEL 600 ns (section 11.10, page 33); bus clear after RST
        /// 800 ns (page 21); the handshake times are the typical values of tables 11.3 to 11.6
        /// (pages 27 to 30).
        /// </summary>
        [Test]
        public void ManualTimes_AreCountedInWholeClocks_RoundedUp()
        {
            Ncr5380Timing timing = Ncr5380Timing.FromManual(ClockHz);
            Assert.That(timing.BusSettle, Is.EqualTo(8), "400 ns");
            Assert.That(timing.ArbitrationStart, Is.EqualTo(44), "2200 ns");
            Assert.That(timing.BusClearFromSel, Is.EqualTo(12), "600 ns");
            Assert.That(timing.BusClearFromRst, Is.EqualTo(16), "800 ns");
            Assert.That(timing.RequestToAcknowledge, Is.EqualTo(3), "150 ns");
            Assert.That(timing.AcknowledgeRelease, Is.EqualTo(3), "140 ns is 2.8 clocks");
            Assert.That(timing.SendDataRequest, Is.EqualTo(2), "100 ns");
            Assert.That(timing.RequestAssert, Is.EqualTo(3), "140 ns is 2.8 clocks");
            Assert.That(timing.RequestRelease, Is.EqualTo(3), "110 ns is 2.2 clocks");

            // A slow bus clock: every wait is at least one clock.
            Ncr5380Timing slow = Ncr5380Timing.FromManual(1_000_000);
            Assert.That(slow.SendDataRequest, Is.EqualTo(1));
            Assert.That(slow.ArbitrationStart, Is.EqualTo(3), "2200 ns at 1000 ns a clock");
        }

        /// <summary>
        /// A chip that is given no clock rate cannot count time: it waits nowhere.
        /// </summary>
        [Test]
        public void AChipWithNoClockRate_WaitsNowhere()
        {
            Ncr5380Bench bench = new Ncr5380Bench(clockHz: 0);
            Assert.That(bench.Chip.Timing.ArbitrationStart, Is.EqualTo(0));
            Assert.That(bench.Chip.Timing.RequestToAcknowledge, Is.EqualTo(0));
            bench.Write(Ncr5380Bench.Data, 0x80);
            bench.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeArbitrate);
            Assert.That(bench.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrAipOrTest), Is.True);
        }

        /// <summary>
        /// The chip wakes its board first in every register access, DMA cycle and pin change.
        /// </summary>
        [Test]
        public void HostWake_IsCalledOnEveryAccess()
        {
            Ncr5380Bench bench = new Ncr5380Bench();
            _wakes = 0;
            bench.Chip.HostWake = CountWake;
            bench.Read(Ncr5380Bench.Status);
            Assert.That(_wakes, Is.EqualTo(1), "register read");
            bench.Write(Ncr5380Bench.Tcr, 0);
            Assert.That(_wakes, Is.EqualTo(2), "register write");
            bench.Chip.DmaWrite(0);
            Assert.That(_wakes, Is.EqualTo(3), "DMA write");
            bench.Chip.DmaRead();
            Assert.That(_wakes, Is.EqualTo(4), "DMA read");
            bench.Chip.SetEop(false);
            Assert.That(_wakes, Is.EqualTo(5), "EOP pin");
            bench.Chip.SetDack(false);
            Assert.That(_wakes, Is.EqualTo(6), "DACK pin");
            bench.Chip.Reset();
            Assert.That(_wakes, Is.EqualTo(7), "RESET pin");
            bench.Chip.ReadRegister(Ncr5380Bench.Status, peek: true);
            Assert.That(_wakes, Is.EqualTo(7), "a look wakes nobody");
        }

        private static Ncr5380Bench NewBench()
        {
            Ncr5380Bench bench = new Ncr5380Bench(clockHz: ClockHz);
            return bench;
        }

        // Everything a program or a board can see of the chip, in one line of text.
        private static string Snapshot(Ncr5380Bench bench)
        {
            return string.Join(
                ' ',
                bench.Chip.ReadRegister(0, true).ToString("X2"),
                bench.Chip.ReadRegister(1, true).ToString("X2"),
                bench.Chip.ReadRegister(2, true).ToString("X2"),
                bench.Chip.ReadRegister(3, true).ToString("X2"),
                bench.Chip.ReadRegister(4, true).ToString("X2"),
                bench.Chip.ReadRegister(5, true).ToString("X2"),
                bench.Chip.ReadRegister(6, true).ToString("X2"),
                "lines=" + ((int)bench.Other.BusLines).ToString("X3"),
                "irq=" + bench.Irq + "/" + bench.IrqRises,
                "drq=" + bench.Drq + "/" + bench.DrqRises,
                "ready=" + bench.Chip.ReadyAsserted,
                "got=" + bench.Other.Received.Count,
                "until=" + bench.Bus.ClocksUntilWork());
        }

        // One step of the story both benches live through. Returns false when the story is over.
        private static bool Act(Ncr5380Bench b, int step)
        {
            switch (step)
            {
                case 0:
                    b.Write(Ncr5380Bench.Data, 0x80);
                    b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeArbitrate);
                    return true;
                case 1:
                case 2:
                case 3:
                    return true;
                case 4:
                    b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrBsy | Ncr5380Bits.IcrSel | Ncr5380Bits.IcrDataBus);
                    b.Write(Ncr5380Bench.Data, 0x81);
                    b.Write(Ncr5380Bench.Mode, 0);
                    b.Write(Ncr5380Bench.Status, 0x80);
                    b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrSel | Ncr5380Bits.IcrDataBus);
                    return true;
                case 5:
                    b.Other.Drive(SCSIControl.Busy);
                    b.Write(Ncr5380Bench.Icr, 0);
                    b.Read(Ncr5380Bench.ResetIrq);
                    return true;
                case 6:
                    b.Other.Drive(SCSIControl.Busy | SCSIControl.Input);
                    for (int i = 0; i < 6; i++) b.Other.ToSend.Add((byte)(0xA0 + i));
                    b.Other.Role = ScsiTestRole.TargetSends;
                    b.Write(Ncr5380Bench.Tcr, Ncr5380Bits.TcrIo);
                    b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeDma | Ncr5380Bits.ModeMonitorBusy);
                    b.Write(Ncr5380Bench.ResetIrq, 0);
                    return true;
                case 30:
                    b.Other.Role = ScsiTestRole.Manual;
                    b.Other.Drive(0);
                    return true;
                case 31:
                    b.Other.Drive(SCSIControl.Reset);
                    return true;
                case 33:
                    return false;
                default:
                    if (b.Drq) b.Other.Received.Add(b.Chip.DmaRead());
                    return true;
            }
        }

        private void CountWake()
        {
            _wakes++;
        }
    }
}
