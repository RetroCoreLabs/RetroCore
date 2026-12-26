//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using System.IO;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Raw emulation-throughput probe for the PC/AT 80286. Measures how many emulated
    /// CPU cycles the core retires per wall-clock second with NO real-time throttle, so
    /// we can see whether the 286 can even sustain its nominal 6 MHz in real time (if it
    /// cannot, the SDL host underruns audio and the machine feels slow — the reported
    /// "AT runs slow / sound is white noise" symptom). [Explicit] — needs the staged ROM
    /// and is a benchmark, not a pass/fail unit test.
    /// </summary>
    [TestFixture]
    public class PcAtPerfTests
    {
        private const string Rom =
            @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCAT\ROMs\sweep_award286.rom";

        /// <summary>Nominal 286 AT clock (matches PcAtMachineBase).</summary>
        private const double NominalHz = 6_000_000.0;

        [Test]
        [Explicit("benchmark — needs the staged Award 286 ROM")]
        public void Raw_286_emulation_throughput_vs_realtime()
        {
            if (!File.Exists(Rom)) Assert.Ignore("Award 286 ROM not staged.");

            PcAt286Machine machine = PcAtTestBios.New286(Rom);
            machine.Reset();

            // Warm up (JIT + first-frame allocations) so the measurement is steady-state.
            machine.Run(2_000_000);

            // Measure EMULATED CYCLES (scheduler ticks) per wall-second — the true clock
            // throughput. machine.Run(N) takes/returns INSTRUCTIONS, so the scheduler's
            // CurrentTick delta is the authoritative emulated-cycle count.
            long dev0 = RetroCore.Machines.Base.Scheduler.DeviceScheduler.DebugDeviceExecutionCount;
            long tick0 = machine.DeviceScheduler!.CurrentTick;

            const long targetInstr = 30_000_000;
            long instr = 0;
            Stopwatch sw = Stopwatch.StartNew();
            while (instr < targetInstr)
            {
                instr += machine.Run(2_000_000);
                if (machine.RunState == MachineRunState.Halted) break;
            }
            sw.Stop();

            long cycles = (long)(uint)(machine.DeviceScheduler!.CurrentTick - (int)tick0);
            long devFirings = RetroCore.Machines.Base.Scheduler.DeviceScheduler.DebugDeviceExecutionCount - dev0;
            System.Collections.Generic.List<string> info = machine.DeviceScheduler!.GetScheduledDeviceInfo();


            double sec = sw.Elapsed.TotalSeconds;
            double effHz = sec > 0 ? cycles / sec : 0;
            double realtimeRatio = effHz / NominalHz;
            double mips = sec > 0 ? instr / sec / 1e6 : 0;

            TestContext.Out.WriteLine(
                $"[PcAtPerf] {instr:N0} instr / {cycles:N0} emulated cycles in {sec:F3}s → " +
                $"{effHz / 1e6:F2} MHz effective ({realtimeRatio:F2}× the 6 MHz nominal), {mips:F2} MIPS, " +
                $"{(instr > 0 ? cycles / (double)instr : 0):F1} cyc/instr. " +
                (realtimeRatio >= 1.0 ? "Sustains real time." : "CANNOT sustain real time → underruns + slow."));
            TestContext.Out.WriteLine($"[PcAtPerf] device Clock() firings = {devFirings:N0} " +
                                      $"({(cycles > 0 ? devFirings / (double)cycles : 0):F2} per emulated cycle)");
            for (int i = 0; i < info.Count; i++) TestContext.Out.WriteLine("[PcAtPerf]   " + info[i]);

            Assert.That(cycles, Is.GreaterThan(0), "no cycles retired");
        }
    }
}
