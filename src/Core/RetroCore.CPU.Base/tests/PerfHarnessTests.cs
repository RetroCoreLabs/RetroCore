//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Threading;
using System.IO;
using RetroCore.CPU.Base.Perf;
using NUnit.Framework;

namespace RetroCore.CPU.Base.Tests
{
    [TestFixture]
    public class PerfHarnessTests
    {
        [Test]
        public void PerfResult_ToJsonLine_ContainsAllFields()
        {
            PerfResult r = new PerfResult
            {
                CpuPackage = "RetroCore.CPU.Test",
                CpuLevel = "DemoLevel",
                BenchmarkName = "DemoBenchmark",
                InstructionCount = 1_000_000,
                ElapsedMilliseconds = 12.345,
                InstructionsPerSecond = 80_000_000,
                NanosecondsPerInstruction = 12.35,
                TimestampUtc = new DateTime(2026, 4, 16, 12, 0, 0, DateTimeKind.Utc),
                GitCommit = "abc123",
                MachineName = "RIG",
                RuntimeVersion = "9.0.0",
            };

            string line = r.ToJsonLine();
            Assert.That(line, Does.Contain("\"cpuPackage\":\"RetroCore.CPU.Test\""));
            Assert.That(line, Does.Contain("\"cpuLevel\":\"DemoLevel\""));
            Assert.That(line, Does.Contain("\"benchmark\":\"DemoBenchmark\""));
            Assert.That(line, Does.Contain("\"instructionCount\":1000000"));
            Assert.That(line, Does.Contain("\"instrPerSec\":80000000"));
            Assert.That(line, Does.Contain("\"gitCommit\":\"abc123\""));
            Assert.That(line, Does.Contain("\"machineName\":\"RIG\""));
            Assert.That(line, Does.Contain("\"runtimeVersion\":\"9.0.0\""));
            // Must be a single line — no embedded CR/LF.
            Assert.That(line, Does.Not.Contain("\n"));
            Assert.That(line, Does.Not.Contain("\r"));
        }

        [Test]
        public void PerfRecorder_AppendsOneLinePerCall()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "retrocorelabs-perf-tests-" + Guid.NewGuid().ToString("N"));
            try
            {
                PerfResult r = PerfRecorder.BuildResult(
                    "Pkg", "Lvl", "Bench", 1_000_000, TimeSpan.FromMilliseconds(20));

                PerfRecorder.Record(r, tmp, PerfRecorder.DefaultRegressionTolerance, out PerfOutcome o1);
                PerfRecorder.Record(r, tmp, PerfRecorder.DefaultRegressionTolerance, out PerfOutcome o2);

                string historyPath = Path.Combine(tmp, PerfRecorder.HistoryFileName);
                Assert.That(File.Exists(historyPath), "history file must exist after Record");
                string[] lines = File.ReadAllLines(historyPath);
                Assert.That(lines.Length, Is.EqualTo(2), "each Record call appends one line");

                // With only 2 history lines (less than MinimumHistorySamples=3) comparison is skipped.
                Assert.That(o1, Is.EqualTo(PerfOutcome.InsufficientHistory));
                Assert.That(o2, Is.EqualTo(PerfOutcome.InsufficientHistory));
            }
            finally
            {
                if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
            }
        }

        [Test]
        public void PerfRecorder_RegressionOutcome_WhenBelowMachineLocalMedian()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "retrocorelabs-perf-tests-" + Guid.NewGuid().ToString("N"));
            try
            {
                // Seed 3 historical runs at 100M instr/sec for this machine/CPU/benchmark.
                SeedHistory(tmp, instrPerSec: 100_000_000, count: 3);

                // Current run at 80M — 20% below median → regression.
                PerfResult r = PerfRecorder.BuildResult("Pkg", "Lvl", "Bench", 1_000_000, TimeSpan.FromMilliseconds(12.5));
                Assert.That(r.InstructionsPerSecond, Is.EqualTo(80_000_000).Within(1));

                PerfRecorder.Record(r, tmp, PerfRecorder.DefaultRegressionTolerance, out PerfOutcome outcome, out double median);
                Assert.That(outcome, Is.EqualTo(PerfOutcome.Regression));
                Assert.That(median, Is.EqualTo(100_000_000).Within(1));
            }
            finally
            {
                if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
            }
        }

        [Test]
        public void PerfRecorder_ImprovementOutcome_WhenAboveMachineLocalMedian()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "retrocorelabs-perf-tests-" + Guid.NewGuid().ToString("N"));
            try
            {
                SeedHistory(tmp, instrPerSec: 50_000_000, count: 3);

                // Current run at 75M — 50% above median → improvement.
                PerfResult r = PerfRecorder.BuildResult("Pkg", "Lvl", "Bench", 1_000_000, TimeSpan.FromMilliseconds(13.333));

                PerfRecorder.Record(r, tmp, PerfRecorder.DefaultRegressionTolerance, out PerfOutcome outcome);
                Assert.That(outcome, Is.EqualTo(PerfOutcome.Improvement));
            }
            finally
            {
                if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
            }
        }

        [Test]
        public void PerfRecorder_WithinTolerance_WhenCloseToMedian()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "retrocorelabs-perf-tests-" + Guid.NewGuid().ToString("N"));
            try
            {
                SeedHistory(tmp, instrPerSec: 50_000_000, count: 3);

                // Current run ~52M — within ±10% band.
                double targetIps = 52_000_000;
                double ms = 1_000_000.0 / targetIps * 1000.0; // ms so that 1M instr / elapsedSec == targetIps
                PerfResult r = PerfRecorder.BuildResult("Pkg", "Lvl", "Bench", 1_000_000, TimeSpan.FromMilliseconds(ms));

                PerfRecorder.Record(r, tmp, PerfRecorder.DefaultRegressionTolerance, out PerfOutcome outcome);
                Assert.That(outcome, Is.EqualTo(PerfOutcome.WithinTolerance));
            }
            finally
            {
                if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
            }
        }

        [Test]
        public void PerfRecorder_IgnoresOtherProcessors_WhenComputingMedian()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "retrocorelabs-perf-tests-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(tmp);
                string historyPath = Path.Combine(tmp, PerfRecorder.HistoryFileName);
                string currentProcessor = ProcessorInfo.GetIdentifier();

                // Seed history with lines from a DIFFERENT processor model — these must be ignored.
                for (int i = 0; i < 5; i++)
                {
                    PerfResult other = new PerfResult
                    {
                        CpuPackage = "Pkg",
                        CpuLevel = "Lvl",
                        BenchmarkName = "Bench",
                        InstructionCount = 1_000_000,
                        ElapsedMilliseconds = 10,
                        InstructionsPerSecond = 100_000_000,
                        NanosecondsPerInstruction = 10,
                        TimestampUtc = DateTime.UtcNow.AddMinutes(-i),
                        GitCommit = "",
                        MachineName = "some-hostname",
                        ProcessorId = "Intel(R) Xeon(R) Platinum 8175M CPU @ 2.50GHz",
                        RuntimeVersion = "9.0.0",
                    };
                    File.AppendAllText(historyPath, other.ToJsonLine() + Environment.NewLine);
                }

                double median = PerfRecorder.ComputeProcessorLocalMedian(historyPath, currentProcessor, "Pkg", "Lvl", "Bench");
                Assert.That(median, Is.EqualTo(0),
                    "Runs from a different processor model must not contribute to this processor's median. " +
                    "Hostname similarity is irrelevant — CPU identity is what determines throughput.");
            }
            finally
            {
                if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
            }
        }

        [Test]
        public void ProcessorInfo_GetIdentifier_ReturnsNonEmptyStableString()
        {
            string id1 = ProcessorInfo.GetIdentifier();
            string id2 = ProcessorInfo.GetIdentifier();

            Assert.That(id1, Is.Not.Null.And.Not.Empty, "Processor identifier must never be null or empty — use \"Unknown\" as a last resort.");
            Assert.That(id2, Is.SameAs(id1), "ProcessorInfo.GetIdentifier must cache the result — subsequent calls should return the same string instance.");
            TestContext.Out.WriteLine($"[ProcessorInfo] identifier on this host: {id1}");
        }

        /// <summary>
        /// Time in which the thread did not have the processor does not count in the figure for the floor,
        /// and does count in the history's wall clock figure.
        /// </summary>
        [Test]
        public void PerfHarness_MiddlePerSecond_LeavesOutTimeWithoutTheProcessor()
        {
            if (!OperatingSystem.IsLinux() && !OperatingSystem.IsWindows())
            {
                Assert.Pass("The processor time of a thread is not read on this system; the wall clock is used.");
            }
            PerfRunOutcome outcome = RunSteps(100, () => Thread.Sleep(2));
            Assert.That(outcome.Result.InstructionsPerSecond, Is.LessThanOrEqualTo(500), "the wall clock has the sleep");
            Assert.That(outcome.MiddlePerSecond, Is.GreaterThan(outcome.Result.InstructionsPerSecond * 3));
            Assert.That(PerfHarness.MeasurePerSecond(() => Thread.Sleep(2), 100, 0), Is.GreaterThan(1500));
            Assert.That(PerfHarness.MeasureWork(() => Thread.Sleep(200), 100, out TimeSpan wall), Is.GreaterThan(1500));
            Assert.That(wall.TotalMilliseconds, Is.GreaterThanOrEqualTo(199));
        }

        /// <summary>
        /// Two slow windows of five do not change the figure for the floor, and neither do two fast ones:
        /// it is the middle, not the best and not the mean.
        /// </summary>
        [Test]
        public void PerfHarness_MiddlePerSecond_IsTheMiddleOfFiveWindows()
        {
            int[] spinMs = { 400, 20, 200, 20, 400 };
            int step = 0;
            PerfRunOutcome outcome = RunSteps(5, () =>
            {
                long start = Stopwatch.GetTimestamp();
                int ms = spinMs[step++ % spinMs.Length];
                while (Stopwatch.GetElapsedTime(start).TotalMilliseconds < ms)
                {
                }
            });
            // The middle window is the one of 200 ms, 5 steps a second. The processor may have been away for
            // some of a window, never the other way round, so the figure can only be higher.
            Assert.That(outcome.MiddlePerSecond, Is.GreaterThanOrEqualTo(4.5).And.LessThan(25));
        }

        private static PerfRunOutcome RunSteps(int count, Action step)
        {
            string tmp = Path.Combine(Path.GetTempPath(), "retrocorelabs-perf-tests-" + Guid.NewGuid().ToString("N"));
            try
            {
                return PerfHarness.RunAndRecord("Pkg", "Lvl", "Bench", tmp, step, instructionCount: count, warmupIterations: 0);
            }
            finally
            {
                if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
            }
        }

        [Test]
        public void PerfHarness_RunAndRecord_CountsInstructionsAndRecordsResult()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "retrocorelabs-perf-tests-" + Guid.NewGuid().ToString("N"));
            try
            {
                int executeCalls = 0;
                void ExecuteOne() { executeCalls++; }

                PerfRunOutcome outcome = PerfHarness.RunAndRecord(
                    cpuPackage: "Pkg",
                    cpuLevel: "Lvl",
                    benchmarkName: "Bench",
                    perfFolder: tmp,
                    executeOne: ExecuteOne,
                    instructionCount: 10_000,
                    warmupIterations: 100);

                // Windows counts a thread's time in coarse steps, so the harness does more of the same work there.
                Assert.That(executeCalls, OperatingSystem.IsWindows() ? Is.AtLeast(10_100) : Is.EqualTo(10_100),
                    "warm-up + measured iterations both invoke executeOne");
                Assert.That(outcome.Result.InstructionCount, Is.EqualTo(10_000));
                Assert.That(outcome.Result.InstructionsPerSecond, Is.GreaterThan(0));
                // First run — insufficient history by design.
                Assert.That(outcome.Outcome, Is.EqualTo(PerfOutcome.InsufficientHistory));
                Assert.That(outcome.MachineLocalMedian, Is.EqualTo(0));
                Assert.That(File.Exists(Path.Combine(tmp, PerfRecorder.HistoryFileName)), "history written");
            }
            finally
            {
                if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
            }
        }

        /// <summary>
        /// Append <paramref name="count"/> synthetic history lines at <paramref name="instrPerSec"/>
        /// tagged with the current machine name so subsequent <see cref="PerfRecorder.Record(PerfResult, string, double, out PerfOutcome)"/>
        /// calls have a machine-local median to compare against.
        /// </summary>
        private static void SeedHistory(string perfFolder, double instrPerSec, int count)
        {
            Directory.CreateDirectory(perfFolder);
            string historyPath = Path.Combine(perfFolder, PerfRecorder.HistoryFileName);
            for (int i = 0; i < count; i++)
            {
                PerfResult seed = new PerfResult
                {
                    CpuPackage = "Pkg",
                    CpuLevel = "Lvl",
                    BenchmarkName = "Bench",
                    InstructionCount = 1_000_000,
                    ElapsedMilliseconds = 1_000_000.0 / instrPerSec * 1000.0,
                    InstructionsPerSecond = instrPerSec,
                    NanosecondsPerInstruction = 1_000_000_000.0 / instrPerSec,
                    TimestampUtc = DateTime.UtcNow.AddMinutes(-(count - i)),
                    GitCommit = "",
                    MachineName = Environment.MachineName,
                    ProcessorId = ProcessorInfo.GetIdentifier(),
                    RuntimeVersion = Environment.Version.ToString(),
                };
                File.AppendAllText(historyPath, seed.ToJsonLine() + Environment.NewLine);
            }
        }
    }
}
