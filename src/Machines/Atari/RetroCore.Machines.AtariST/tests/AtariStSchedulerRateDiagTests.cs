//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.AtariST.Tests
{
    /// <summary>
    /// Locks the chips to their real-world rates as the HOST actually drives the machine.
    /// </summary>
    /// <remarks>
    /// <para><b>The question this started from, and why the obvious answer was wrong</b></para>
    /// The same fault was found and fixed on the Commodore LCD: its run loop advanced the device
    /// scheduler once per retired INSTRUCTION, while every device is registered by FREQUENCY and
    /// a frequency becomes an interval measured in CPU CYCLES. The panel refreshed 24 times a
    /// second against a rated 80. This machine's run loop does the same thing, and its Shifter is
    /// registered at the 50 Hz PAL field rate, so the same reasoning said it should be cycle-paced
    /// too.
    ///
    /// <para>That reasoning stops at the machine's edge, and past it it is wrong. The host sizes
    /// each frame as <c>CpuClockSpeed / TargetFps</c> INSTRUCTIONS, which is only the right number
    /// if one instruction is one cycle. Both halves have to use the same unit. Pacing the wheel by
    /// cycles underneath an instruction-sized budget floods it by the average
    /// cycles-per-instruction, about eight on a 68000, which would put the 50 Hz field rate near
    /// 400 Hz. Measured on the PC/XT, which has the same shape and a CPU that really does
    /// return cycle counts, that mistake made its PIT fire 19.48 times too often per frame. It was
    /// tried there, measured, and reverted.</para>
    ///
    /// <para><b>What is actually true on this machine today</b></para>
    /// The question is moot here, and it is worth knowing why before reading the numbers. The
    /// MC68K package builds with <c>FastMode=true</c>, which compiles the cycle counting out and
    /// makes <c>ExecuteOne</c> return 1 for every instruction whatever the cycle tables hold -
    /// measured 2026-09-11, 200 000 instructions advanced this wheel by exactly 200 000 ticks with
    /// both cycle counters reading zero. No 68K machine can be cycle-paced while that holds. There
    /// is a note in the MC68K csproj recording that turning the flag off stops the Mac IIci
    /// painting its desktop, so it is emulation work rather than a flag flip.
    ///
    /// <para><b>So this asserts the rate, which is true either way</b></para>
    /// One host frame should advance emulated time by one frame's worth of it, so the wheel owes
    /// <c>CpuClockHz / TargetFps</c> ticks per frame however the pacing is arranged internally.
    /// That is what a person experiences, it does not care which side of the budget is measured in
    /// what, and it catches BOTH directions - a wheel starved of ticks and a wheel flooded with
    /// them.
    ///
    /// <para>The real fix for the underlying muddle is to size the host's slice in CYCLES rather
    /// than instructions, which would let each CPU run at its own rate as well. That touches the
    /// shared host and therefore every machine, so it is not done here. See
    /// <c>src/docs/BUGFIX-LOOP-PLAN.md</c>.</para>
    /// </remarks>
    [TestFixture]
    public class AtariStSchedulerRateDiagTests
    {
        /// <summary>The machine's rated processor clock, which the host uses to size a frame.</summary>
        private const double CpuClockHz = 8_000_000.0;

        /// <summary>Frames per second the host paces to.</summary>
        private const double TargetFps = 60.0;

        /// <summary>
        /// How far the measured rate may drift from the rated one, as a factor.
        /// </summary>
        /// <remarks>
        /// Generous on purpose. The fault this guards against is a factor of about eight in either
        /// direction, so a tolerance of three still catches it while leaving the exact instruction
        /// mix of TOS free to change.
        /// </remarks>
        private const double AllowedFactor = 3.0;

        [Test]
        public void SchedulerAdvances_OneFrameOfEmulatedTime_PerHostFrame()
        {
            AtariSTMachine machine = new AtariSTMachine();
            machine.Reset();

            Assert.That(machine.DeviceScheduler, Is.Not.Null,
                "the machine must have a device scheduler for its chips to be timed at all");

            // The host's own budget, computed the way EmulationEngine computes it.
            int instructionsPerFrame = (int)(CpuClockHz / TargetFps);

            // Settle first, so start-up work is not what gets measured.
            machine.Run(instructionsPerFrame);

            long ticksBefore = machine.DeviceScheduler!.CurrentTick;
            long retired = machine.Run(instructionsPerFrame);
            long ticks = machine.DeviceScheduler!.CurrentTick - ticksBefore;

            // A halted machine retires nothing, and a rate over zero instructions is not a small
            // number - it is no measurement. Say which it is rather than reporting a bare 0.
            Assert.That(retired, Is.GreaterThan(0),
                "the machine retired no instructions, so there is no rate to measure - most likely "
                + "no TOS or EmuTOS image is present");

            double expected = CpuClockHz / TargetFps;

            TestContext.Out.WriteLine(
                "instructions = " + retired
                + "   scheduler ticks = " + ticks
                + "   expected = " + expected.ToString("0")
                + "   ratio = " + (ticks / expected).ToString("0.00"));

            Assert.That(ticks, Is.GreaterThan(expected / AllowedFactor),
                "the device scheduler is being starved: one host frame is advancing emulated time "
                + "by far less than a frame's worth, so the MFP timers, the ACIAs and the "
                + "Shifter's 50 Hz field rate all run slow.");

            Assert.That(ticks, Is.LessThan(expected * AllowedFactor),
                "the device scheduler is being flooded: one host frame is advancing emulated time "
                + "by far more than a frame's worth. The host sizes a frame as CpuClockSpeed / "
                + "TargetFps INSTRUCTIONS, so the run loop must advance the wheel one tick per "
                + "instruction to match it.");
        }
    }
}
