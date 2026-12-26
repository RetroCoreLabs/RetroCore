//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using NUnit.Framework;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// How fast can the C128 go with its own throttle out of the way?
    /// </summary>
    /// <remarks>
    /// Measured through the host, the C128 reaches 15 percent of its rated 985 kHz while the C64
    /// — the same machine without the VDC and MMU — reaches 96. Both self-throttle the same way
    /// (ClockSpeed set to the PAL clock, DelayClockSpeedTicks every 30 000 cycles), so the
    /// throttle is not the difference and the C128 must simply be unable to keep up.
    ///
    /// <para>TurboMode disables that self-throttle, so this measures the machine's CEILING. If
    /// the ceiling is far above the rated clock, the slowness is in pacing; if it is near 15
    /// percent, the machine is genuinely compute-bound and the cost has to be found in its
    /// per-cycle path.</para>
    /// </remarks>
    [TestFixture]
    public class C128ThroughputDiagTests
    {
        /// <summary>
        /// Reports the machine's unthrottled instruction and cycle rate.
        /// </summary>
        [Test]
        [Category("Diagnostic")]
        [Explicit("Throughput ceiling report; run by name.")]
        public void Report_UnthrottledCeiling()
        {
            C128Machine machine = new C128Machine();
            machine.Reset();

            // Out of the way, so what is left is the cost of emulating.
            machine.Cpu.TurboMode = true;

            long cyclesBefore = machine.Cpu.TotalCycles;
            long instrBefore = machine.Cpu.TotalInstructionsExecuted;

            Stopwatch sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 3000)
            {
                machine.Run(100_000);
            }
            sw.Stop();

            double seconds = sw.ElapsedMilliseconds / 1000.0;
            long cycles = machine.Cpu.TotalCycles - cyclesBefore;
            long instr = machine.Cpu.TotalInstructionsExecuted - instrBefore;

            TestContext.Out.WriteLine("C128 ceiling:"
                + "  instr/sec = " + (instr / seconds).ToString("F0")
                + "  cycles/sec = " + (cycles / seconds / 1000.0).ToString("F1") + " kHz"
                + "   (rated 985.2 kHz)");
            TestContext.Out.WriteLine("  = " + ((cycles / seconds) / 985248.0 * 100.0).ToString("F0")
                + "% of real time with no throttle at all");

            // WHICH CPU. The C128 has two, and machine.Cpu is the 8502. If the Z80 is the one
            // executing, every measurement taken from machine.Cpu describes an idle chip - the
            // engine's MeasuredClockHz included, which is where the "C128 runs at 15 percent"
            // reading comes from.
            TestContext.Out.WriteLine("  IsZ80Active=" + machine.IsZ80Active
                + "  8502 instr=" + machine.Cpu.TotalInstructionsExecuted
                + "  z80 instr=" + machine.Z80.TotalInstructionsExecuted
                + "  z80 cycles=" + machine.Z80.TotalCycles);

            Assert.Pass("Reported.");
        }

        /// <summary>
        /// Times raw bus reads, to separate the memory path from everything else.
        /// </summary>
        /// <remarks>
        /// The C128 is 5.5 times slower per cycle than the C64. The structural difference is its
        /// memory map: the C64 uses plain RAM with overlays, the C128 declares BankedRegions
        /// resolved through the MOS 8722 MMU on every access. This times reads alone, so the
        /// memory path can be confirmed or ruled out without guessing from the code.
        /// </remarks>
        [Test]
        [Category("Diagnostic")]
        [Explicit("Bus read timing; run by name.")]
        public void Report_BusReadCost()
        {
            C128Machine machine = new C128Machine();
            machine.Reset();

            const int Reads = 2_000_000;

            // $0400 is plain RAM in every configuration - the cheap case.
            Stopwatch flat = Stopwatch.StartNew();
            uint sinkA = 0;
            for (int i = 0; i < Reads; i++) sinkA += machine.Bus.ReadMemory(0x0400u + (uint)(i & 0xFF));
            flat.Stop();

            // $C000 is the KERNAL banked region, resolved through the MMU.
            Stopwatch banked = Stopwatch.StartNew();
            uint sinkB = 0;
            for (int i = 0; i < Reads; i++) sinkB += machine.Bus.ReadMemory(0xC000u + (uint)(i & 0xFF));
            banked.Stop();

            TestContext.Out.WriteLine("C128 bus reads (" + Reads + " each):");
            TestContext.Out.WriteLine("  flat RAM  $0400 : " + flat.ElapsedMilliseconds + " ms"
                + "  (" + (Reads / (flat.ElapsedMilliseconds / 1000.0) / 1e6).ToString("F1") + " M/s)");
            TestContext.Out.WriteLine("  banked    $C000 : " + banked.ElapsedMilliseconds + " ms"
                + "  (" + (Reads / (banked.ElapsedMilliseconds / 1000.0) / 1e6).ToString("F1") + " M/s)");
            TestContext.Out.WriteLine("  banked / flat = "
                + ((double)banked.ElapsedMilliseconds / Math.Max(1, flat.ElapsedMilliseconds)).ToString("F2") + "x");
            TestContext.Out.WriteLine("  (sinks " + sinkA + "/" + sinkB + " so nothing is optimised away)");

            Assert.Pass("Reported.");
        }

        /// <summary>
        /// Times the scheduler tick itself, which is what runs once per emulated CPU cycle.
        /// </summary>
        /// <remarks>
        /// Memory was ruled out first: banked reads cost only 1.21 times a flat read and both run
        /// above 20 million per second, which is far more than this machine needs. That leaves the
        /// per-cycle device clocking, and ProcessTick is exactly that — so timing it against the
        /// C64's says whether the extra chips are the cost.
        /// </remarks>
        [Test]
        [Category("Diagnostic")]
        [Explicit("Scheduler tick timing; run by name.")]
        public void Report_SchedulerTickCost()
        {
            C128Machine machine = new C128Machine();
            machine.Reset();

            if (machine.DeviceScheduler == null)
            {
                TestContext.Out.WriteLine("no scheduler");
                Assert.Pass("No scheduler.");
                return;
            }

            const int Ticks = 200_000;
            Stopwatch sw = Stopwatch.StartNew();
            for (int i = 0; i < Ticks; i++) machine.DeviceScheduler.ProcessTick();
            sw.Stop();

            double perTickUs = sw.Elapsed.TotalMilliseconds * 1000.0 / Ticks;
            TestContext.Out.WriteLine("C128 ProcessTick: " + sw.ElapsedMilliseconds + " ms for "
                + Ticks + " ticks = " + perTickUs.ToString("F3") + " us/tick"
                + "  -> ceiling " + (1_000_000.0 / perTickUs / 1000.0).ToString("F1") + " kHz");

            Assert.Pass("Reported.");
        }
    }
}
