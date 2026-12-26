//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// Diagnostic: how much emulated time one HOST frame advances on this machine.
    /// </summary>
    /// <remarks>
    /// <para><b>The blind spot this exists to cover</b></para>
    /// <see cref="CommodoreLcdSchedulerRateTests"/> measures every device against the processor's
    /// own cycle counter, deliberately, so the host's speed cannot affect the result. That is the
    /// right way to ask "does the panel get its 80 refreshes per emulated second". But it is true
    /// BY CONSTRUCTION once the wheel is paced by cycles, so it cannot see the one thing that
    /// decides what a person actually experiences: whether an emulated second takes a real second.
    ///
    /// <para>That depends on the HOST. <c>EmulationEngine</c> sizes each frame as
    /// <c>CpuClockSpeed / TargetFps</c> INSTRUCTIONS - 16 666 on this 1 MHz machine - which is
    /// only a frame's worth of emulated time if one instruction is one cycle. This machine has no
    /// cycle throttle of its own (unlike the C64, C128, Apple II, CoCo, Dragon, Tiki-100, TDV-2215
    /// and Spectrum, which all call <c>DelayClockSpeedTicks</c> and so pace themselves), so the
    /// host's budget is the only thing setting its speed.</para>
    ///
    /// <para><b>Why this is a report and not an assertion</b></para>
    /// Because the answer decides something that is not mine to decide. If one host frame advances
    /// far more than a frame of emulated time, the machine runs that many times too fast in the
    /// real world - which on this machine would show up as a snappier keyboard and a faster cursor
    /// blink, i.e. it would feel like an improvement rather than a fault. The same mistake was
    /// measured and reverted on the PC/XT, where its PIT fired 19.48 times too often per
    /// frame. See <c>src/docs/BUGFIX-LOOP-PLAN.md</c> item 2.
    /// </remarks>
    [TestFixture]
    [Category("Diagnostic")]
    [Explicit("Reports emulated time advanced per host frame; run by name.")]
    public class CommodoreLcdHostFrameRateDiagTests
    {
        /// <summary>
        /// The machine holds no ROM bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when a required ROM file is not
        /// installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(CommodoreLcdMachine));
        }

        /// <summary>The machine's rated clock, which the host uses to size a frame.</summary>
        private const double CpuClockHz = 1_000_000.0;

        /// <summary>Frames per second the host paces to.</summary>
        private const double TargetFps = 60.0;

        [Test]
        public void Report_EmulatedTimeAdvanced_PerHostFrame()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Reset();

            Assert.That(machine.DeviceScheduler, Is.Not.Null,
                "the machine must have a device scheduler for its devices to be timed at all");

            // The host's own budget, computed the way EmulationEngine computes it.
            int instructionsPerFrame = (int)(CpuClockHz / TargetFps);

            // Settle first, so start-up work is not what gets measured.
            machine.Run(instructionsPerFrame);

            long ticksBefore = machine.DeviceScheduler!.CurrentTick;
            long cyclesBefore = machine.Cpu65C02.TotalCycles;
            long retired = machine.Run(instructionsPerFrame);
            long ticks = machine.DeviceScheduler!.CurrentTick - ticksBefore;
            long cycles = machine.Cpu65C02.TotalCycles - cyclesBefore;

            Assert.That(retired, Is.GreaterThan(0),
                "the machine retired no instructions, so there is no rate to measure");

            double expected = CpuClockHz / TargetFps;

            TestContext.Out.WriteLine(
                "instructions retired   = " + retired
                + "\nCPU cycles consumed    = " + cycles
                + "\nscheduler ticks        = " + ticks
                + "\nticks a frame owes     = " + expected.ToString("0")
                + "\nratio (1.00 is right)  = " + (ticks / expected).ToString("0.00")
                + "\ncycles per instruction = " + ((double)cycles / retired).ToString("0.00"));

            Assert.Pass("Reported.");
        }
    }
}
