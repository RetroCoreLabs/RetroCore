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

namespace RetroCore.Machines.PCXT.Tests
{
    /// <summary>
    /// Raw emulation-throughput probe for the IBM PC/XT. Mirror of the
    /// PC/AT PcAtPerfTests so the two can be compared directly: emulated CYCLES (scheduler
    /// ticks) per wall-second and cycles-per-instruction. The runner (retrocore-cli) sets a
    /// per-frame budget of CpuClockHz/60 but passes it to Run() as an INSTRUCTION count, so
    /// the over-run factor is exactly the cyc/instr figure measured here — the point of
    /// this test is to see whether the XT's cyc/instr differs from the AT's (which would
    /// explain why the XT "feels ok" while the AT feels slow). [Explicit] benchmark.
    /// </summary>
    [TestFixture]
    public class Xt8086PerfTests
    {
        // PC/XT nominal 8086/8088 clock (see PcXtMachine CpuClockHz).
        private const double NominalHz = 4_772_727.0;

        [Test]
        [Explicit("benchmark — needs the staged GLaBIOS ROM")]
        public void Raw_8086_emulation_throughput_vs_realtime()
        {
            PcXtMachine machine;
            try { machine = new PcXtMachine(); }
            catch (System.Exception ex) { Assert.Ignore("PC/XT could not be constructed (ROM?): " + ex.Message); return; }

            machine.Reset();
            machine.Run(2_000_000);   // warm up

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
            double sec = sw.Elapsed.TotalSeconds;
            double effHz = sec > 0 ? cycles / sec : 0;
            double cycPerInstr = instr > 0 ? cycles / (double)instr : 0;

            TestContext.Out.WriteLine(
                $"[Xt8086Perf] {instr:N0} instr / {cycles:N0} cycles in {sec:F3}s → " +
                $"{effHz / 1e6:F2} MHz effective ({effHz / NominalHz:F2}× the {NominalHz / 1e6:F2} MHz nominal), " +
                $"{instr / sec / 1e6:F2} MIPS, {cycPerInstr:F1} cyc/instr.");
            System.Collections.Generic.List<string> info = machine.DeviceScheduler!.GetScheduledDeviceInfo();
            for (int i = 0; i < info.Count; i++) TestContext.Out.WriteLine("[Xt8086Perf]   " + info[i]);

            Assert.That(cycles, Is.GreaterThan(0));
        }
    }
}
