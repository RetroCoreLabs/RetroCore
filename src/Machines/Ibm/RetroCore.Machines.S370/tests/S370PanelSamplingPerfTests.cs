//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Machines.OperatorPanel;
using RetroCore.CPU.Base.Perf;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.S370.Tests
{
    /// <summary>
    /// What the operator panel's lamp sampling costs: the same branch-to-itself loop run through
    /// <c>S370MachineBase.Run</c> with no panel visible, and with one at different
    /// <c>panel-sample</c> settings.
    /// </summary>
    /// <remarks>
    /// Results go to the package's <c>perf/perf-history.jsonl</c>, one line per case and run. Only
    /// the 1,000,000 instructions/second floor fails the test (s370-cpu-plan.md, item 11).
    /// </remarks>
    [TestFixture]
    [Category("Performance")]
    public sealed class S370PanelSamplingPerfTests
    {
        /// <summary>Instructions measured per round.</summary>
        private const int Instructions = 2_000_000;

        /// <summary>Rounds; the fastest of each case is recorded, the cases take turns.</summary>
        private const int Rounds = 7;

        /// <summary>The floor every case must reach.</summary>
        private const double Floor = 1_000_000.0;

        /// <summary>Measure and record every case.</summary>
        [Test]
        public void Lamp_sampling_cost_is_recorded_and_the_floor_holds()
        {
            string[] names = { "PanelNotVisible", "PanelVisibleSampleOff", "PanelVisibleSample1000", "PanelVisibleSample100" };
            int[] samples = { 1000, 0, 1000, 100 };
            TimeSpan[] best = new TimeSpan[names.Length];
            double[] fastest = new double[names.Length];
            System370Machine[] machines = new System370Machine[names.Length];
            try
            {
                for (int c = 0; c < names.Length; c++)
                {
                    System370Machine m = new System370Machine();
                    m.ConfigureFromArgs(new[] { "--instructions-per-second=1000000" });
                    machines[c] = m;
                    best[c] = TimeSpan.MaxValue;
                    m.ConfigureFromArgs(new[] { "--panel-sample=" + samples[c].ToString(System.Globalization.CultureInfo.InvariantCulture) });
                    if (c > 0) m.PanelValues.AddWatcher();

                    // BC 15,X'200': a branch to itself.
                    m.MainStorage[0x200] = 0x47;
                    m.MainStorage[0x201] = 0xF0;
                    m.MainStorage[0x202] = 0x02;
                    m.MainStorage[0x203] = 0x00;
                    m.S370.Registers.PC = 0x200;
                    m.PressStartKey();
                    Assert.That(m.Run(Instructions), Is.EqualTo((long)Instructions), names[c] + ": the loop runs (and warms up)");
                }

                for (int r = 0; r < Rounds; r++)
                {
                    for (int c = 0; c < names.Length; c++)
                    {
                        System370Machine m = machines[c];
                        long done = 0;
                        double speed = PerfHarness.MeasureWork(() => done = m.Run(Instructions), Instructions, out TimeSpan wall);
                        Assert.That(done, Is.EqualTo((long)Instructions), names[c] + ": every instruction ran");
                        if (wall < best[c]) best[c] = wall;
                        if (speed > fastest[c]) fastest[c] = speed;

                        // The case measures what its name says: samples are taken, or none are.
                        bool published = machines[c].PanelValues.TryTake(out OperatorPanelSnapshot snap);
                        Assert.That(published, Is.EqualTo(c > 0), names[c] + ": a snapshot only for a visible panel");
                        if (c >= 2) Assert.That(snap.Samples, Is.GreaterThanOrEqualTo(Instructions / samples[c]), names[c] + ": samples taken");
                    }
                }
            }
            finally
            {
                for (int c = 0; c < machines.Length; c++) machines[c]?.Dispose();
            }

            string folder = PerfRecorder.ResolvePerfFolder(Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..")));
            for (int c = 0; c < names.Length; c++)
            {
                PerfResult result = PerfRecorder.BuildResult("RetroCore.Machines.S370", "System370", names[c], Instructions, best[c]);
                PerfRecorder.Record(result, folder, PerfRecorder.DefaultRegressionTolerance, out PerfOutcome outcome);
                TestContext.Out.WriteLine($"[S370 perf] {names[c]}: {result.InstructionsPerSecond:N0} instr/s ({result.NanosecondsPerInstruction:F2} ns), {outcome}");
                // The history has the wall clock; the floor is for the processor time, whatever else the computer does.
                Assert.That(fastest[c], Is.GreaterThan(Floor), names[c] + " keeps above 1M instructions/second");
            }
        }
    }
}
