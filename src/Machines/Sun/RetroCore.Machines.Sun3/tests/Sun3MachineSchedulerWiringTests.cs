//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Base.Scheduler;
using RetroCore.Machines.Sun3.Devices;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Verifies that <see cref="Sun3Machine"/> stands up its
    /// <see cref="Machines.Base.Scheduler.DeviceScheduler"/>, registers every
    /// time-driven chip, ticks them once per CPU instruction inside
    /// <see cref="Sun3Machine.Run"/>, and aggregates chip interrupt events
    /// through <see cref="Sun3InterruptRegister"/> into
    /// <see cref="RetroCore.CPU.MC68K.MC68KCpu.PendingInterruptLevel"/>.
    /// </summary>
    /// <remarks>
    /// These tests do not depend on PROM execution making forward progress --
    /// they only need the machine's Run() loop to step the CPU at least once
    /// per instruction and the chip-event plumbing to be subscribed. The
    /// existing <c>Sun3_60BootTests</c> covers the full-stack boot path.
    /// </remarks>
    [TestFixture]
    public class Sun3MachineSchedulerWiringTests
    {
        [Test]
        public void Construct_EnablesDeviceSchedulerWithAllSevenChips()
        {
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            Assert.That(m.DeviceScheduler, Is.Not.Null,
                "Sun3Machine must construct the DeviceScheduler in its ctor.");
            // RTC + 2 x SCC + LANCE + SCSI + BwTwo + serial mouse = 7 chips, and the poll that takes
            // the network frames waiting at the host (EthernetManager.HostPollHz).
            Assert.That(m.DeviceScheduler!.DeviceCount, Is.EqualTo(8),
                "Sun3Machine must register every time-driven chip with the scheduler.");
        }

        [Test]
        public void Run_TicksSchedulerOncePerCpuInstruction()
        {
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            m.Reset();
            int before = DeviceScheduler.DebugProcessTickCallCount;
            long executed = m.Run(maxInstructions: 5_000);
            int after = DeviceScheduler.DebugProcessTickCallCount;
            int delta = after - before;
            // The scheduler is ticked once per instruction inside Run(). Other
            // tests in the same process may also be advancing the counter
            // concurrently, so we assert against the LOWER bound of the
            // executed-instruction count.
            Assert.That(executed, Is.GreaterThan(0), "Run() must retire some instructions.");
            Assert.That((long)delta, Is.GreaterThanOrEqualTo(executed),
                $"DeviceScheduler.ProcessTick must fire at least once per CPU instruction (executed={executed:N0}, delta={delta:N0}).");
        }

        [Test]
        public void ScsiInterrupt_GatedByIntsEnab_FlowsThroughToCpu()
        {
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            m.Reset();

            // INTS_ENAB must be set for SCSI to reach the CPU.
            m.InterruptRegister.WriteByte(
                Sun3InterruptRegister.OBIO_BASE, Sun3InterruptRegister.IREG_INTS_ENAB);

            Assert.That(m.M68K.PendingInterruptLevel, Is.EqualTo(0));
            m.InterruptRegister.SetScsiPending(true);
            Assert.That(m.M68K.PendingInterruptLevel, Is.EqualTo(Sun3InterruptRegister.IplScsi),
                "SCSI assert must drive PendingInterruptLevel to IPL 2 via the aggregator -> CPU bridge.");

            m.InterruptRegister.SetScsiPending(false);
            Assert.That(m.M68K.PendingInterruptLevel, Is.EqualTo(0));
        }

        [Test]
        public void SccInterrupt_DrivesIpl6_ThroughTheCpuBridge()
        {
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            m.Reset();
            m.InterruptRegister.WriteByte(
                Sun3InterruptRegister.OBIO_BASE, Sun3InterruptRegister.IREG_INTS_ENAB);

            m.InterruptRegister.SetSccConsolePending(true);
            Assert.That(m.M68K.PendingInterruptLevel, Is.EqualTo(Sun3InterruptRegister.IplScc));
        }

        [Test]
        public void ClockInterrupt_ToIpl7_GatedByIntsEnab_ReachesCpuOnlyWhenEnabled()
        {
            // Legacy semantics: master INTS_ENAB gates EVERY interrupt source
            // including the clock NMI at IPL 7. Matches
            // MachineSun3Memory.IplCheck (whole evaluation inside the
            // INTS_ENAB block) + legacy MC68K Cpu68K.Interrupts.cs:312 where
            // the `&& (pendingInterruptLevel != 7)` rider is DELIBERATELY
            // commented out.
            //
            // Earlier wiring asserted IPL 7 bypassed INTS_ENAB; that produced
            // a 1054-deep NMI storm during SunOS 4.1.1 boot (trace at commit
            // d885eb7f3 / Sun3_60_KernelExceptionTraceTests).
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            m.Reset();

            // CLOCK_ENAB_7 set; INTS_ENAB CLEAR -- clock NMI MUST be gated.
            m.InterruptRegister.WriteByte(
                Sun3InterruptRegister.OBIO_BASE, Sun3InterruptRegister.IREG_CLOCK_ENAB_7);
            m.InterruptRegister.SetClockPending(true);
            Assert.That(m.M68K.PendingInterruptLevel, Is.EqualTo(0),
                "Clock at IPL 7 must NOT reach CPU when INTS_ENAB is clear.");

            // Enable master -- the latched clock-at-7 must now reach the CPU.
            m.InterruptRegister.WriteByte(
                Sun3InterruptRegister.OBIO_BASE,
                (byte)(Sun3InterruptRegister.IREG_CLOCK_ENAB_7 | Sun3InterruptRegister.IREG_INTS_ENAB));
            Assert.That(m.M68K.PendingInterruptLevel, Is.EqualTo(7),
                "With INTS_ENAB set, clock NMI at IPL 7 must reach the CPU.");
        }

        [Test]
        public void Reset_DropsLatchedPendingInterrupt()
        {
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            m.Reset();
            m.InterruptRegister.WriteByte(
                Sun3InterruptRegister.OBIO_BASE, Sun3InterruptRegister.IREG_INTS_ENAB);
            m.InterruptRegister.SetScsiPending(true);
            Assert.That(m.M68K.PendingInterruptLevel, Is.EqualTo(Sun3InterruptRegister.IplScsi));

            m.Reset();
            Assert.That(m.M68K.PendingInterruptLevel, Is.EqualTo(0),
                "Reset must drop any latched PendingInterruptLevel on the CPU.");
            Assert.That(m.InterruptRegister.LastIplDriven, Is.EqualTo(0),
                "Reset must clear the aggregator's last-driven IPL latch.");
        }
    }
}
