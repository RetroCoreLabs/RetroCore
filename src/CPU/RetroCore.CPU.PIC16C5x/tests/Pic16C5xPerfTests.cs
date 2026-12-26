//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.CPU.Base.Perf;
using NUnit.Framework;

namespace RetroCore.CPU.PIC16C5x.Tests
{
    /// <summary>
    /// Performance gate (PACKAGE-STANDARD §7.1): tick a tight NOP loop 1,000,000 times
    /// and assert the machine-agnostic over-1M-instr/sec floor, recording the run to the
    /// committed processor-local history. The PIC core is a very small per-instruction
    /// path, so any modern machine clears the floor by a wide margin.
    /// </summary>
    [TestFixture]
    [Category("Performance")]
    public class Pic16C5xPerfTests : Pic16C5xTestFixture
    {
        private const string CpuPackage = "RetroCore.CPU.PIC16C5x";
        private const string CpuLevelName = "PIC1654S";
        private const int WarmupIterations = 200_000;
        private const int MeasureIterations = 1_000_000;
        private const double AbsoluteFloor = 1_000_000.0;

        [Test]
        public void Perf_OneMillionNOPs_MeetsFloorAndRecordsHistory()
        {
            // The whole program ROM is zero-filled = NOP; PC wraps at the program mask.
            cpu.Registers.PC = 0;

            string perfFolder = ResolvePerfFolder();
            PerfRunOutcome outcome = PerfHarness.RunAndRecord(
                cpuPackage: CpuPackage,
                cpuLevel: CpuLevelName,
                benchmarkName: "TightLoopNOP",
                perfFolder: perfFolder,
                executeOne: () => cpu.ExecuteOne(),
                instructionCount: MeasureIterations,
                warmupIterations: WarmupIterations);

            ReportOutcome("TightLoopNOP", outcome, perfFolder);

            Assert.That(outcome.Result.InstructionsPerSecond, Is.GreaterThan(AbsoluteFloor),
                "PIC16C5x core must sustain at least 1M instr/sec — machine-agnostic floor.");
        }

        /// <summary>
        /// Resolve the package-root <c>perf/</c> folder from the test bin directory (pkg/tests/bin/Config/net10.0 → four segments up).
        /// </summary>
        private static string ResolvePerfFolder()
        {
            string testDir = TestContext.CurrentContext.TestDirectory;
            string packageRoot = Path.GetFullPath(Path.Combine(testDir, "..", "..", "..", ".."));
            return PerfRecorder.ResolvePerfFolder(packageRoot);
        }

        private static void ReportOutcome(string benchmark, PerfRunOutcome outcome, string perfFolder)
        {
            string medianText = outcome.MachineLocalMedian > 0
                ? $"{outcome.MachineLocalMedian:N0} instr/sec on this processor"
                : "no processor-local history yet";
            TestContext.Out.WriteLine(
                $"[PIC perf] {benchmark}: {MeasureIterations:N0} instr in {outcome.Result.ElapsedMilliseconds:F1} ms = " +
                $"{outcome.Result.InstructionsPerSecond:N0} instr/sec ({outcome.Result.NanosecondsPerInstruction:F2} ns/instr)");
            TestContext.Out.WriteLine(
                $"[PIC perf] {benchmark}: outcome = {outcome.Outcome}  (baseline: {medianText})");
            TestContext.Out.WriteLine(
                $"[PIC perf] history: {Path.Combine(perfFolder, PerfRecorder.HistoryFileName)}");
        }
    }
}
