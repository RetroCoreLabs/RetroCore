//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.IO;
using RetroCore.CPU.Base.Perf;
using NUnit.Framework;

namespace RetroCore.CPU.Z80.Tests
{
    /// <summary>
    /// Performance tests for the Z80: an absolute floor of 1 million instructions per second, measured over 1 million
    /// instructions.
    /// </summary>
    /// <remarks>
    /// Mirrors the 8080 fixture, so the two packages can be compared side by side in the logs.
    /// </remarks>
    [TestFixture]
    [Category("Performance")]
    public class CpuZ80PerfTests : CpuZ80TestFixture
    {
        private const string CpuPackage = "RetroCore.CPU.Z80";
        private const string CpuLevelName = "Z80";
        private const int WarmupIterations = 200_000;
        private const int MeasureIterations = 1_000_000;
        private const double AbsoluteFloor = 1_000_000.0;

        [Test]
        public void Perf_OneMillionNOPs_MeetsFloorAndRecordsHistory()
        {
            // Fill bus with NOP — PC will wrap at 64K for the long loop.
            Array.Clear(Bus.Memory, 0, Bus.Memory.Length);

            string perfFolder = ResolvePerfFolder();
            PerfRunOutcome outcome = PerfHarness.RunAndRecord(
                cpuPackage: CpuPackage,
                cpuLevel: CpuLevelName,
                benchmarkName: "TightLoopNOP",
                perfFolder: perfFolder,
                executeOne: () => Cpu.ExecuteOne(),
                instructionCount: MeasureIterations,
                warmupIterations: WarmupIterations);

            ReportOutcome("TightLoopNOP", outcome, perfFolder);

            Assert.That(outcome.MiddlePerSecond, Is.GreaterThan(AbsoluteFloor),
                "Z80 CPU must sustain at least 1M instr/sec — machine-agnostic floor.");
        }

        [Test]
        public void Perf_MixedInstructions_ExceedsAbsoluteFloor()
        {
            // Fill with a realistic mix of opcodes so the branch predictor
            // is exercised and dispatch-table ILP reflects real workload.
            byte[] pattern =
            {
                0x00,                         // NOP
                0x3E, 0x42,                   // LD A,0x42
                0x47,                         // LD B,A
                0x80,                         // ADD A,B
                0x01, 0x10, 0x00,             // LD BC,0x0010
                0xC9,                         // RET — pops from SP which wraps; accepted in perf harness
            };
            for (int i = 0; i < Bus.Memory.Length; i++)
                Bus.Memory[i] = pattern[i % pattern.Length];

            // Seed SP so RET doesn't dereference garbage — pop takes whatever's at 0xFF00.
            Cpu.Registers.SP = 0xFFFE;
            Bus.Memory[0xFFFE] = 0x00;
            Bus.Memory[0xFFFF] = 0x00;   // after pop PC = 0 → loop continues

            string perfFolder = ResolvePerfFolder();
            PerfRunOutcome outcome = PerfHarness.RunAndRecord(
                cpuPackage: CpuPackage,
                cpuLevel: CpuLevelName,
                benchmarkName: "MixedInstructionLoop",
                perfFolder: perfFolder,
                executeOne: () => Cpu.ExecuteOne(),
                instructionCount: MeasureIterations,
                warmupIterations: WarmupIterations);

            ReportOutcome("MixedInstructionLoop", outcome, perfFolder);

            Assert.That(outcome.MiddlePerSecond, Is.GreaterThan(AbsoluteFloor),
                "Z80 CPU must sustain at least 1M instr/sec even on a realistic instruction mix.");
        }

        /// <summary>
        /// Finds the <c>perf/</c> folder at the package root, four folders above the folder the tests run in.
        /// </summary>
        /// <returns>
        /// The path of the folder.
        /// </returns>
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
                $"[Z80 perf] {benchmark}: {MeasureIterations:N0} instr in {outcome.Result.ElapsedMilliseconds:F1} ms = " +
                $"{outcome.Result.InstructionsPerSecond:N0} instr/sec ({outcome.Result.NanosecondsPerInstruction:F2} ns/instr)");
            TestContext.Out.WriteLine(
                $"[Z80 perf] {benchmark}: outcome = {outcome.Outcome}  (baseline: {medianText})");
            TestContext.Out.WriteLine(
                $"[Z80 perf] history: {Path.Combine(perfFolder, PerfRecorder.HistoryFileName)}");
        }
    }
}
