//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using NUnit.Framework;

namespace RetroCore.Machines.C64.Tests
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
    public class C64ThroughputDiagTests
    {
        /// <summary>
        /// Reports the machine's unthrottled instruction and cycle rate.
        /// </summary>
        [Test]
        [Category("Diagnostic")]
        [Explicit("Throughput ceiling report; run by name.")]
        public void Report_UnthrottledCeiling()
        {
            C64Machine machine = new C64Machine();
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

            TestContext.Out.WriteLine("C64 ceiling:"
                + "  instr/sec = " + (instr / seconds).ToString("F0")
                + "  cycles/sec = " + (cycles / seconds / 1000.0).ToString("F1") + " kHz"
                + "   (rated 985.2 kHz)");
            TestContext.Out.WriteLine("  = " + ((cycles / seconds) / 985248.0 * 100.0).ToString("F0")
                + "% of real time with no throttle at all");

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
            C64Machine machine = new C64Machine();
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
            TestContext.Out.WriteLine("C64 ProcessTick: " + sw.ElapsedMilliseconds + " ms for "
                + Ticks + " ticks = " + perTickUs.ToString("F3") + " us/tick"
                + "  -> ceiling " + (1_000_000.0 / perTickUs / 1000.0).ToString("F1") + " kHz");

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
            C64Machine machine = new C64Machine();
            machine.Reset();

            const int Reads = 2_000_000;

            // $0400 is plain RAM in every configuration - the cheap case.
            Stopwatch flat = Stopwatch.StartNew();
            uint sinkA = 0;
            for (int i = 0; i < Reads; i++) sinkA += machine.Bus.ReadMemory(0x0400u + (uint)(i & 0xFF));
            flat.Stop();

            // $C000 on the C64 - RAM under the KERNAL overlay, the comparable case.
            Stopwatch banked = Stopwatch.StartNew();
            uint sinkB = 0;
            for (int i = 0; i < Reads; i++) sinkB += machine.Bus.ReadMemory(0xC000u + (uint)(i & 0xFF));
            banked.Stop();

            TestContext.Out.WriteLine("C64 bus reads (" + Reads + " each):");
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
        /// Times a fixed number of frames with all sprites on, a multicolour bitmap and three playing
        /// voices, so two builds can be compared.
        /// </summary>
        /// <remarks>
        /// The best of some runs is printed: the others measure what else the PC was doing.
        /// </remarks>
        [Test]
        [Category("Diagnostic")]
        [Explicit("Frame time of a busy machine; run by name.")]
        public void Report_BusyFrames()
        {
            const long Frames = 500;
            const long ClocksPerFrame = 312 * 63;
            const int Runs = 7;
            C64Machine machine = C64TestSupport.BuildBootMachine();
            machine.Cpu.TurboMode = true;
            for (int i = 0; i < 30; i++) machine.Run(100_000);

            double idle = BestFrameTime(machine, Frames, ClocksPerFrame, Runs);

            for (int sprite = 0; sprite < 8; sprite++)
            {
                machine.Poke((uint)(0xD000 + (2 * sprite)), (byte)(40 + (sprite * 22)));
                machine.Poke((uint)(0xD001 + (2 * sprite)), (byte)(60 + (sprite * 15)));
                machine.Poke((uint)(0xD027 + sprite), (byte)(sprite + 1));
            }
            machine.Poke(0xD01C, 0x55);   // every second sprite in multicolour
            machine.Poke(0xD01D, 0x33);   // some wide
            machine.Poke(0xD017, 0x0F);   // some high
            machine.Poke(0xD015, 0xFF);
            machine.Poke(0xD011, 0x3B);   // bitmap
            machine.Poke(0xD016, 0x18);   // multicolour
            machine.Poke(0xD418, 0x0F);
            byte[] waveforms = { 0x11, 0x41, 0x81 };
            for (int voice = 0; voice < 3; voice++)
            {
                uint registers = (uint)(0xD400 + (7 * voice));
                machine.Poke(registers + 1, (byte)(0x11 + (voice * 9)));
                machine.Poke(registers + 3, 0x08);
                machine.Poke(registers + 5, 0x00);
                machine.Poke(registers + 6, 0xF0);
                machine.Poke(registers + 4, waveforms[voice]);
            }
            double busy = BestFrameTime(machine, Frames, ClocksPerFrame, Runs);

            TestContext.Out.WriteLine("C64 frame time, best of " + Runs + " runs of " + Frames + " frames:"
                + "  BASIC prompt " + idle.ToString("F3") + " ms"
                + "  sprites, bitmap and sound " + busy.ToString("F3") + " ms");
            Assert.Pass("Reported.");
        }

        private static double BestFrameTime(C64Machine machine, long frames, long clocksPerFrame, int runs)
        {
            double best = double.MaxValue;
            for (int run = 0; run < runs; run++)
            {
                long end = machine.DeviceScheduler!.CurrentTick + (frames * clocksPerFrame);
                Stopwatch watch = Stopwatch.StartNew();
                while (machine.DeviceScheduler.CurrentTick < end) machine.Run(1_000);
                best = Math.Min(best, watch.Elapsed.TotalMilliseconds / frames);
            }
            return best;
        }

    }
}
