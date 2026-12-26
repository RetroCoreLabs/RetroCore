//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
namespace RetroCore.Machines.PCXT.Tests
{
    /// <summary>
    /// Locks the peripherals to their real-world rates as the HOST actually drives the machine.
    /// </summary>
    /// <remarks>
    /// <para>The host sizes each frame in CPU CYCLES (<c>EmulationEngine.RunOneFrameOfCycles</c>:
    /// it learns how many cycles one unit of <c>Run</c> costs and asks for a frame's worth of
    /// cycles), and the machine advances its device scheduler by each instruction's cycle count
    /// (since 2026-11-20, as the PC/AT does). So one frame of 4.77 MHz / 60 cycles owes the
    /// 8253 PIT, rated at 1.193 MHz, about 19 900 ticks.</para>
    /// <para>Until 2026-11-20 the host budgeted in instructions and this machine ticked its
    /// scheduler once per instruction to match; that left the PIT about 14 times too slow
    /// against the CPU, and IBM's own XT BIOS stopped in its timer check with error 101.</para>
    /// <para>The check fails in BOTH directions: a wheel starved of ticks and one flooded with
    /// them.</para>
    /// </remarks>
    [TestFixture]
    public class Xt8086SchedulerPacingTests
    {
        /// <summary>The 8253 PIT's rated input clock.</summary>
        private const double PitClockHz = 1_193_182.0;

        /// <summary>The machine's rated CPU clock, which the host uses to size a frame.</summary>
        private const double CpuClockHz = 4_770_000.0;

        /// <summary>Frames per second the host paces to.</summary>
        private const double TargetFps = 60.0;

        /// <summary>How far the measured rate may drift from the rated one, as a factor.</summary>
        private const double AllowedFactor = 1.2;

        [Test]
        public void PitTicks_AtItsRatedRate_ForOneHostFrame()
        {
            PcXtMachine machine = new PcXtMachine();
            machine.Reset();

            Assert.That(machine.DeviceScheduler, Is.Not.Null,
                "the machine must have a device scheduler for its peripherals to be timed at all");

            // Settle first, so start-up work is not what gets measured.
            RunCycles(machine, (long)(CpuClockHz / TargetFps));

            long ticksBefore = machine.DeviceScheduler!.CurrentTick;
            long cycles = RunCycles(machine, (long)(CpuClockHz / TargetFps));
            long ticks = machine.DeviceScheduler!.CurrentTick - ticksBefore;

            double pitInterval = CpuClockHz / PitClockHz;
            double pitFirings = ticks / pitInterval;
            double expected = PitClockHz * cycles / CpuClockHz;

            TestContext.Out.WriteLine(
                "cycles = " + cycles
                + "   scheduler ticks = " + ticks
                + "   PIT firings = " + pitFirings.ToString("0")
                + "   expected = " + expected.ToString("0")
                + "   ratio = " + (pitFirings / expected).ToString("0.00"));

            Assert.That(pitFirings, Is.GreaterThan(expected / AllowedFactor),
                "the 8253 PIT is firing too SLOWLY for the CPU cycles run: the 18.2 Hz timer tick, "
                + "the floppy timing and the speaker all run slow, and IBM's BIOS stops with error 101.");
            Assert.That(pitFirings, Is.LessThan(expected * AllowedFactor),
                "the 8253 PIT is firing too FAST for the CPU cycles run.");
        }

        // Runs the machine the way the host does, in short slices, until at least the given
        // number of CPU cycles has passed; returns the cycles that passed.
        private static long RunCycles(PcXtMachine machine, long wanted)
        {
            long before = machine.Cpu!.TotalCycles;
            while (machine.Cpu.TotalCycles - before < wanted)
            {
                machine.Run(1000);
            }
            return machine.Cpu.TotalCycles - before;
        }
    }
}
