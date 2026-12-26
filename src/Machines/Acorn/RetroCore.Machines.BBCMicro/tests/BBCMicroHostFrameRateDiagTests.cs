//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// Diagnostic: how much emulated time one HOST frame advances on this machine.
    /// </summary>
    /// <remarks>
    /// <para><b>What this is checking for</b></para>
    /// <c>EmulationEngine</c> sizes each frame as <c>CpuClockSpeed / TargetFps</c> INSTRUCTIONS -
    /// 33 333 on this 2 MHz machine - which is only a frame's worth of emulated time if one
    /// instruction is one cycle. This machine's run loop paces its device wheel by CYCLES, and it
    /// has no cycle throttle of its own (unlike the C64, CoCo, Dragon, Tiki-100, TDV-2215 and
    /// Spectrum, which all call <c>DelayClockSpeedTicks</c> and so set their own speed).
    ///
    /// <para>Where those two disagree the machine runs fast in the real world by the average
    /// cycles-per-instruction, even though every device is at its correct rate RELATIVE to the
    /// processor - so a test measured against the cycle counter cannot see it. The same mistake
    /// was measured and reverted on the PC/XT, whose PIT fired 19.48 times too often per
    /// frame. See <c>src/docs/BUGFIX-LOOP-PLAN.md</c> item 2.</para>
    ///
    /// <para>A report rather than an assertion, because what to do about it is a decision about
    /// the shared host rather than about this machine.</para>
    /// </remarks>
    [TestFixture]
    [Category("Diagnostic")]
    [Explicit("Reports emulated time advanced per host frame; run by name.")]
    public class BBCMicroHostFrameRateDiagTests
    {
        /// <summary>The machine's rated clock, which the host uses to size a frame.</summary>
        private const double CpuClockHz = 2_000_000.0;

        /// <summary>Frames per second the host paces to.</summary>
        private const double TargetFps = 60.0;

        [Test]
        public void Report_EmulatedTimeAdvanced_PerHostFrame()
        {
            BBCMicroMachine machine = new BBCMicroMachine();
            machine.Reset();

            Assert.That(machine.DeviceScheduler, Is.Not.Null,
                "the machine must have a device scheduler for its devices to be timed at all");

            int instructionsPerFrame = (int)(CpuClockHz / TargetFps);

            // Settle first, so start-up work is not what gets measured.
            machine.Run(instructionsPerFrame);

            long ticksBefore = machine.DeviceScheduler!.CurrentTick;
            long retired = machine.Run(instructionsPerFrame);
            long ticks = machine.DeviceScheduler!.CurrentTick - ticksBefore;

            Assert.That(retired, Is.GreaterThan(0),
                "the machine retired no instructions, so there is no rate to measure");

            double expected = CpuClockHz / TargetFps;

            TestContext.Out.WriteLine(
                "instructions retired  = " + retired
                + "\nscheduler ticks       = " + ticks
                + "\nticks a frame owes    = " + expected.ToString("0")
                + "\nratio (1.00 is right) = " + (ticks / expected).ToString("0.00"));

            Assert.Pass("Reported.");
        }
    }
}
