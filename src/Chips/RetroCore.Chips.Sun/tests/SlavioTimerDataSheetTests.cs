//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Scheduling;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The SLAVIO counter/timers checked against the NCR89C105 data sheet, "Counter-Timers"
    /// section (Table 6-25, Figures 6-14 to 6-18). Every expected value below is worked
    /// out from the rules written there.
    /// </summary>
    [TestFixture]
    public class SlavioTimerDataSheetTests
    {
        private const int Period = 500;           // ns per count step
        private const uint Step = 0x200;          // one count step, bit position 9
        private const uint L = 0x80000000u;       // limit-reached bit

        private const uint Limit = 0x00;
        private const uint Counter = 0x04;
        private const uint LimitNoReset = 0x08;
        private const uint StartStop = 0x0C;
        private const uint Configuration = 0x10;

        [Test]
        public void Counter_StepsBy0x200_Every500ns()
        {
            SlavioTimer t = new SlavioTimer();

            t.Tick(266 * Period);

            Assert.That(t.ReadChannelRegister(0, Counter), Is.EqualTo(266u * Step),
                "\"Each counter increments by one in bit position 9 every 500 nanoseconds\"");
        }

        [Test]
        public void ShortTicks_AddUpToWholePeriods()
        {
            SlavioTimer t = new SlavioTimer();

            for (int i = 0; i < 10; i++)
            {
                t.Tick(250);
            }

            Assert.That(t.ReadChannelRegister(0, Counter), Is.EqualTo(5u * Step),
                "Ten 250 ns calls are 2 500 ns, five periods; a part-period must carry over, not be dropped");
        }

        [Test]
        public void LimitMatch_ResetsTo0x200_SetsL_AndRaisesTheSystemLine()
        {
            SlavioTimer t = new SlavioTimer();
            int raised = 0;
            t.OnSystemTimerIrq += asserted => { if (asserted) raised++; };

            // Writing the limit resets the counter to 0x200; from there 0x1000 is seven steps away.
            t.WriteChannelRegister(0, Limit, 0x1000u);
            t.Tick(6 * Period);
            Assert.That(raised, Is.EqualTo(0), "Six steps reach 0xE00, not the limit");
            Assert.That(t.ReadChannelRegister(0, Counter), Is.EqualTo(0xE00u));

            t.Tick(Period);

            Assert.That(raised, Is.EqualTo(1), "The seventh step reaches the limit and interrupts");
            Assert.That(t.ReadChannelRegister(0, Counter), Is.EqualTo(L | 0x200u),
                "\"it is reset to 500ns (i.e. 0x00000200), the limit-reached bit ... is set\"");
        }

        [Test]
        public void CounterRead_KeepsL_LimitReadClearsItAndDropsTheLine()
        {
            SlavioTimer t = new SlavioTimer();
            bool line = false;
            t.OnSystemTimerIrq += asserted => line = asserted;
            t.WriteChannelRegister(0, Limit, 0x1000u);
            t.Tick(7 * Period);
            Assume.That(line, Is.True);

            uint first = t.ReadChannelRegister(0, Counter);
            uint second = t.ReadChannelRegister(0, Counter);
            Assert.That(first & L, Is.EqualTo(L));
            Assert.That(second & L, Is.EqualTo(L), "\"Reading the counter register does not change the state of the limit bit\"");
            Assert.That(line, Is.True);

            uint limit = t.ReadChannelRegister(0, Limit);
            Assert.That(limit, Is.EqualTo(L | 0x1000u), "The limit read returns L (data sheet text) and the limit");
            Assert.That(line, Is.False, "\"The interrupt is cleared and the limit bits reset by reading the appropriate limit register\"");
            Assert.That(t.ReadChannelRegister(0, Counter) & L, Is.EqualTo(0u));
        }

        [Test]
        public void LimitWrite_ResetsTheCounterTo0x200()
        {
            SlavioTimer t = new SlavioTimer();
            t.Tick(100 * Period);
            Assume.That(t.ReadChannelRegister(0, Counter), Is.EqualTo(100u * Step));

            t.WriteChannelRegister(0, Limit, 0x40000u);

            Assert.That(t.ReadChannelRegister(0, Counter), Is.EqualTo(0x200u),
                "\"Writing the limit register resets the corresponding counter to 500nS (0x200)\"");
        }

        // The data sheet says a free-running counter interrupts when it overflows ("Setting the
        // limit register to 0 causes the corresponding counter to free-run. Interrupts will be
        // generated when the counter overflows"). The SPARCstation LX boot PROM's self-test cannot
        // pass on a chip that does (SlavioTimer remarks), so the model follows the PROM: the
        // counter free-runs and starts over at 0x200, with no L and no interrupt. Decided
        // 2026-11-01; this test used to assert the data sheet sentence.
        [Test]
        public void FreeRun_OverflowStartsOver_WithoutLOrAnInterrupt()
        {
            SlavioTimer t = new SlavioTimer();
            int raised = 0;
            t.OnSystemTimerIrq += asserted => { if (asserted) raised++; };

            // From 0 after reset the 22-bit count reaches its top value 0x7FFFFE00 in
            // 0x3FFFFF steps; the next step overflows. That is 2^22 x 500 ns = 2.097 s.
            t.Tick(0x3FFFFF * Period);
            Assert.That(t.ReadChannelRegister(0, Counter), Is.EqualTo(0x7FFFFE00u));
            Assert.That(raised, Is.EqualTo(0));

            t.Tick(Period);

            Assert.That(raised, Is.EqualTo(0), "a free-running counter raises no interrupt when it overflows");
            Assert.That(t.ReadChannelRegister(0, Counter), Is.EqualTo(0x200u), "it starts over at 0x200, with L clear");

            t.Tick(3 * Period);
            Assert.That(t.ReadChannelRegister(0, Counter), Is.EqualTo(0x800u), "and keeps counting");
        }

        [Test]
        public void NonResettingLimit_BelowTheCount_RunsToTheTopFirst()
        {
            SlavioTimer t = new SlavioTimer();
            int raised = 0;
            t.OnSystemTimerIrq += asserted => { if (asserted) raised++; };
            t.Tick(128 * Period);                                     // count 0x10000

            t.WriteChannelRegister(0, LimitNoReset, 0x1000u);
            Assert.That(t.ReadChannelRegister(0, Counter), Is.EqualTo(0x10000u), "The non-resetting port leaves the count");

            // 0x10000 to the top value 0x7FFFFE00 is (0x7FFFFE00 - 0x10000) / 0x200 steps.
            t.Tick((int)((0x7FFFFE00u - 0x10000u) / Step) * Period);
            Assert.That(t.ReadChannelRegister(0, Counter), Is.EqualTo(0x7FFFFE00u));
            t.Tick(Period);
            Assert.That(t.ReadChannelRegister(0, Counter), Is.EqualTo(0x200u), "It resets at the top ...");
            Assert.That(raised, Is.EqualTo(0), "... without an interrupt, because the limit is not 0");

            t.Tick(7 * Period);

            Assert.That(raised, Is.EqualTo(1),
                "\"the counter will proceed to count to its maximum value, then reset and count up to the new limit value before generating an interrupt\"");
        }

        [Test]
        public void ProcessorCounter_InCounterMode_CountsWithoutTheRunBit_AndRaisesItsOwnLine()
        {
            SlavioTimer t = new SlavioTimer();
            int cpuRaised = 0;
            int systemRaised = 0;
            t.OnCpuTimerIrq += asserted => { if (asserted) cpuRaised++; };
            t.OnSystemTimerIrq += asserted => { if (asserted) systemRaised++; };

            t.WriteChannelRegister(1, Limit, 0x1000u);
            t.Tick(7 * Period);

            Assert.That(cpuRaised, Is.EqualTo(1),
                "The start/stop register \"has no effect if the Processor Counter is configured as a counter\"");
            Assert.That(systemRaised, Is.EqualTo(0), "The system counter free-runs here and has not overflowed");
        }

        [Test]
        public void UserTimer_HasNoInterrupt_CountsOnlyWhileRun_AndCarriesIntoTheMsw()
        {
            SlavioTimer t = new SlavioTimer();
            int cpuRaised = 0;
            t.OnCpuTimerIrq += asserted => { if (asserted) cpuRaised++; };

            t.WriteChannelRegister(0, Configuration, 1u);
            Assert.That(t.ReadChannelRegister(0, Configuration), Is.EqualTo(1u), "T0 reads back");

            t.WriteChannelRegister(1, Counter, 0xFFFFFE00u);          // LSW at its top
            t.Tick(10 * Period);
            Assert.That(t.ReadChannelRegister(1, Counter), Is.EqualTo(0xFFFFFE00u), "Run is 0: the user timer is frozen");

            t.WriteChannelRegister(1, StartStop, 1u);
            t.Tick(Period);

            Assert.That(t.ReadChannelRegister(1, Counter), Is.EqualTo(0u), "LSW rolls over ...");
            Assert.That(t.ReadChannelRegister(1, Limit), Is.EqualTo(1u), "... and carries into the MSW");
            Assert.That(cpuRaised, Is.EqualTo(0), "\"There is no interrupt associated with operation of the Processor Counter in User Timer Mode\"");
        }

        [Test]
        public void UserTimer_PastThe54BitTop_SetsL_AndAWriteClearsIt()
        {
            SlavioTimer t = new SlavioTimer();
            t.WriteChannelRegister(0, Configuration, 1u);
            t.WriteChannelRegister(1, StartStop, 1u);
            t.WriteChannelRegister(1, Limit, 0x7FFFFFFFu);            // MSW at its top
            t.WriteChannelRegister(1, Counter, 0xFFFFFE00u);          // LSW at its top

            t.Tick(Period);

            Assert.That(t.ReadChannelRegister(1, Limit) & L, Is.EqualTo(L),
                "\"The Limit bit is set any time the counter exceeds the maximum count value\"");
            t.WriteChannelRegister(1, Counter, 0u);
            Assert.That(t.ReadChannelRegister(1, Limit) & L, Is.EqualTo(0u), "\"... and is cleared on any write to the register\"");
        }

        [Test]
        public void Clock_CountsTheSchedulersEmulatedNanoseconds()
        {
            SlavioTimer t = new SlavioTimer();

            // The first call after a reset only takes the time as its starting point.
            t.Clock(new SchedulerTick(1_000_000, 0));
            Assert.That(t.ReadChannelRegister(0, Counter), Is.EqualTo(0u));

            t.Clock(new SchedulerTick(1_000_000 + 3 * Period + 499, 0));
            Assert.That(t.ReadChannelRegister(0, Counter), Is.EqualTo(3u * Step), "1 999 ns is three whole periods");

            t.Clock(new SchedulerTick(1_000_000 + 4 * Period, 0));
            Assert.That(t.ReadChannelRegister(0, Counter), Is.EqualTo(4u * Step), "The 499 ns left over makes the fourth");
        }

        [Test]
        public void Reset_ClearsCountsLimitsRunAndT0()
        {
            SlavioTimer t = new SlavioTimer();
            t.WriteChannelRegister(0, Limit, 0x1000u);
            t.WriteChannelRegister(1, Limit, 0x2000u);
            t.WriteChannelRegister(0, Configuration, 1u);
            t.WriteChannelRegister(1, StartStop, 1u);
            t.Tick(9 * Period);

            t.Reset();

            Assert.That(t.ReadChannelRegister(0, Counter), Is.EqualTo(0u));
            Assert.That(t.ReadChannelRegister(0, Limit), Is.EqualTo(0u));
            Assert.That(t.ReadChannelRegister(0, Configuration), Is.EqualTo(0u));
            Assert.That(t.ReadChannelRegister(1, StartStop), Is.EqualTo(0u));
            Assert.That(t.ReadChannelRegister(1, Limit), Is.EqualTo(0u),
                "\"All bits in all count and limit registers are cleared to 0 on reset\"");
        }

        [Test]
        public void RegisterReads_CountsEveryBusRead_ButNotPeeks()
        {
            // Each bus read is one SBus slave read of the 89C105; a machine charges its SBus time
            // (Figure 6-37) per read, so a debugger peek must not count.
            SlavioTimer t = new SlavioTimer();
            t.ReadChannelRegister(0, Counter);
            t.ReadChannelRegister(1, Limit);
            t.ReadChannelRegister(1, Counter, peek: true);
            t.WriteChannelRegister(0, Limit, 0x1000u);

            Assert.That(t.RegisterReads, Is.EqualTo(2L));

            t.Reset();
            Assert.That(t.RegisterReads, Is.EqualTo(2L), "a reset does not clear the count of reads already made");
        }

        [Test]
        public void ARead_SeesTheCountAtItsSampleTime_AndTheSchedulerDoesNotCountThatTimeAgain()
        {
            // A read the bus holds for many clocks samples the count late in its cycle (Figure
            // 6-37); the machine says when through ReadSampleTime. Time counted that way must not
            // be counted again by the scheduler's next call.
            SlavioTimer t = new SlavioTimer();
            long sample = 0;
            t.ReadSampleTime = () => sample;
            t.Clock(new SchedulerTick(0, 0));

            sample = 2 * Period;
            Assert.That(t.ReadChannelRegister(0, Counter), Is.EqualTo(2 * 0x200u), "two steps by the sample time");

            t.Clock(new SchedulerTick(Period, 1));
            t.Clock(new SchedulerTick(2 * Period, 2));
            Assert.That(t.ReadChannelRegister(0, Counter, peek: true), Is.EqualTo(2 * 0x200u), "the scheduler catching up adds nothing");

            t.Clock(new SchedulerTick(3 * Period, 3));
            Assert.That(t.ReadChannelRegister(0, Counter, peek: true), Is.EqualTo(3 * 0x200u), "time after the sample counts as before");
        }

        [Test]
        public void TheConfigurationRegister_HasOneBitForEachProcessor()
        {
            // The boot PROM of the SPARCstation 10 and 20 (OBP 2.25, offset 0x10320) writes all ones
            // and expects F with its four processor counters; bit n is the mode of processor n.
            SlavioTimer first = new SlavioTimer();
            SlavioTimer[] others = { new SlavioTimer(), new SlavioTimer(), new SlavioTimer() };
            first.AttachOtherProcessors(others);
            first.WriteChannelRegister(0, Configuration, 0xFFFF_FFFFu);
            Assert.That(first.ReadChannelRegister(0, Configuration), Is.EqualTo(0xFu));

            first.WriteChannelRegister(0, Configuration, 4u);
            Assert.That(first.UserTimerMode, Is.False);
            Assert.That(others[0].UserTimerMode, Is.False);
            Assert.That(others[1].UserTimerMode, Is.True, "processor 2");
            Assert.That(others[2].UserTimerMode, Is.False);
        }
    }
}
