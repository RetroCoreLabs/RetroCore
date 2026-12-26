//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Scheduling;
using RetroCore.Machines.Base.Scheduler;
using NUnit.Framework;
using RetroCore.CPU.IBM3705;
using static RetroCore.Devices.S370.Comm3705.Tests.Comm3705TestRig;

namespace RetroCore.Devices.S370.Comm3705.Tests
{
    /// <summary>
    /// The controller on the real scheduler with the machine's run-behind time
    /// (<see cref="DeviceScheduler.RunBehindNanoseconds"/>, <see cref="IRunBehindDevice"/>): its
    /// processor's timing stays exact, it is called less often, and the channel's reads bring it
    /// up to date first.
    /// </summary>
    [TestFixture]
    public sealed class Ibm3705RunBehindTests
    {
        [Test]
        public void The_controller_allows_32_microseconds_and_not_while_the_adapter_counts_ticks()
        {
            Ibm3705Controller controller = new Ibm3705Controller(Ibm3705Model.Ibm3705IIModelsEToH, 128 * 1024, Image(0x10, 0x0082, 0xA803));
            Assert.That(controller.MaximumRunBehindNanoseconds, Is.EqualTo(32_000));
            Assert.That(controller.CanRunBehindNow, Is.True);
        }

        /// <summary>
        /// A busy processor (a branch to itself, one 1,000 ns cycle, GC30-3004-6 figure 4-1) on a
        /// 1 MHz scheduler: 1,000 instructions in each millisecond of machine time, with the
        /// controller called on every clock or every 33rd. The channel reading the adapter's busy
        /// state brings it up to date, so the count read is exact at any moment.
        /// </summary>
        /// <param name="runBehind">The machine's run-behind time in nanoseconds.</param>
        /// <param name="ticksToNextCall">Scheduler ticks from a call to the next one while busy.</param>
        [TestCase(0L, 1L)]
        [TestCase(32_000L, 33L)]
        [TestCase(1_000_000L, 33L)]
        public void Running_behind_keeps_the_processor_timing_exact(long runBehind, long ticksToNextCall)
        {
            Ibm3705Controller controller = new Ibm3705Controller(Ibm3705Model.Ibm3705IIModelsEToH, 128 * 1024, Image(0x10, 0x0082, 0xA803));
            DeviceScheduler scheduler = new DeviceScheduler(1_000_000);
            scheduler.RegisterDeviceByInterval(controller, 1, "3705");
            scheduler.RunBehindNanoseconds = runBehind;

            // The load (the read-only storage copied in about 256 us), then level 1 for good.
            scheduler.ProcessTicks(1_000);
            _ = controller.Adapter.Busy;
            Assert.That(controller.Cpu.Registers.State.Level, Is.EqualTo(1));
            long before = controller.Cpu.TotalInstructionsExecuted;

            // 1 ms in odd steps; the channel looks at the adapter at the end.
            for (int i = 0; i < 100; i++) scheduler.ProcessTicks(i % 2 == 0 ? 7 : 13);
            _ = controller.Adapter.PendingStatus;
            Assert.That(controller.Cpu.TotalInstructionsExecuted - before, Is.EqualTo(1_000));

            // After a call while busy, the next one comes a clock later, or 32 clocks skipped later.
            long tick = scheduler.CurrentTick;
            scheduler.ProcessTicks(1);
            Assert.That(scheduler.NextDueTick - tick - 1, Is.EqualTo(ticksToNextCall));
        }
    }
}
