//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.CPU.Base.Perf;
using NUnit.Framework;

namespace RetroCore.CPU.MC6809.Tests
{
    /// <summary>
    /// Performance gate required by PACKAGE-STANDARD.md §7.1. Executes
    /// 1,000,000 MC6809 instructions and records the result through
    /// <see cref="PerfHarness"/>. Throughput history is appended to
    /// <c>perf/perf-history.jsonl</c> (committed — enables cross-commit
    /// regression detection). The recorder classifies each run against the
    /// median of the last N matching runs from the same <b>processor model</b>
    /// so CI and developer PCs are judged against their own prior numbers
    /// rather than an absolute baseline that doesn't translate across hardware.
    ///
    /// <para>Only the machine-agnostic floor (over 1M instr/sec) is a
    /// hard fail. Machine-local regression / improvement is reported to
    /// <see cref="TestContext.Out"/> but not asserted — perf data is noisy
    /// and one unlucky sample shouldn't break a commit.</para>
    ///
    /// <para>The cross-CPU report under <c>src/tools/PerfReport</c>
    /// aggregates these outcomes across every CPU package for a repo-wide
    /// throughput dashboard.</para>
    /// </summary>
    [TestFixture, Category("Performance")]
    public class CpuMC6809PerfTests : CpuMC6809TestFixture
    {
        private const string CpuPackage = "RetroCore.CPU.MC6809";
        private const string CpuLevelName = "MC6809";
        private const int InstructionCount = 1_000_000;
        private const double AbsoluteFloor = 1_000_000.0;

        [Test]
        public void Perf_TightNopLoop_MeetsFloorAndRecordsHistory()
        {
            // Fill the first 4 KB with NOP ($12) so the CPU always fetches a
            // valid opcode regardless of where PC lands after wrap-around.
            for (int i = 0; i < 0x1000; i++) bus.Memory[i] = 0x12;

            cpu.Registers.PC = 0x0000;

            string perfFolder = ResolvePerfFolder();
            PerfRunOutcome outcome = PerfHarness.RunAndRecord(
                cpuPackage: CpuPackage,
                cpuLevel: CpuLevelName,
                benchmarkName: "TightLoopNOP",
                perfFolder: perfFolder,
                executeOne: () =>
                {
                    cpu.ExecuteOne();
                    if (cpu.Registers.PC >= 0x1000) cpu.Registers.PC = 0x0000;
                },
                instructionCount: InstructionCount);

            ReportOutcome("TightLoopNOP", outcome, perfFolder);

            Assert.That(outcome.Result.InstructionsPerSecond, Is.GreaterThan(AbsoluteFloor),
                "MC6809 CPU must sustain > 1,000,000 instructions per second on commodity hardware. " +
                "A regression here usually means a virtual dispatch snuck into the hot path.");
        }

        [Test]
        public void Perf_MixedInstructions_MeetsFloorAndRecordsHistory()
        {
            // Short loop exercising fetch + several handler categories.
            // Layout at 0x0000:
            //   LDA #$01      — 86 01
            //   INCA          — 4C
            //   ANDA #$0F     — 84 0F
            //   ADDA #$03     — 8B 03
            //   CMPA #$10     — 81 10
            //   BNE -10       — 26 F6   (jumps back to LDA)
            byte[] prog = { 0x86, 0x01, 0x4C, 0x84, 0x0F, 0x8B, 0x03, 0x81, 0x10, 0x26, 0xF6 };
            for (int i = 0; i < prog.Length; i++) bus.Memory[i] = prog[i];

            cpu.Registers.PC = 0x0000;

            string perfFolder = ResolvePerfFolder();
            PerfRunOutcome outcome = PerfHarness.RunAndRecord(
                cpuPackage: CpuPackage,
                cpuLevel: CpuLevelName,
                benchmarkName: "MixedInstructionLoop",
                perfFolder: perfFolder,
                executeOne: () => cpu.ExecuteOne(),
                instructionCount: InstructionCount);

            ReportOutcome("MixedInstructionLoop", outcome, perfFolder);

            Assert.That(outcome.Result.InstructionsPerSecond, Is.GreaterThan(AbsoluteFloor),
                "MC6809 mixed-handler perf regression — expected > 1M instr/sec.");
        }

        /// <summary>
        /// Resolve the <c>perf/</c> folder at the package root from the test
        /// bin directory. Tests run from
        /// package/tests/bin/Config/net10.0 so four
        /// <c>..</c> segments hop back to the package root.
        /// </summary>
        private static string ResolvePerfFolder()
        {
            string testDir = TestContext.CurrentContext.TestDirectory;
            string packageRoot = Path.GetFullPath(Path.Combine(testDir, "..", "..", "..", ".."));
            return PerfRecorder.ResolvePerfFolder(packageRoot);
        }

        /// <summary>
        /// Emit a consistent three-line report to the test log so CI output
        /// and local runs look the same. Machine-local outcome (regression /
        /// improvement / within-tolerance / insufficient history) is
        /// informational — the only failing assertion is the absolute floor.
        /// </summary>
        private static void ReportOutcome(string benchmark, PerfRunOutcome outcome, string perfFolder)
        {
            string medianText = outcome.MachineLocalMedian > 0
                ? $"{outcome.MachineLocalMedian:N0} instr/sec on this processor"
                : "no processor-local history yet";

            TestContext.Out.WriteLine(
                $"[MC6809 perf] {benchmark}: {InstructionCount:N0} instr in {outcome.Result.ElapsedMilliseconds:F1} ms = " +
                $"{outcome.Result.InstructionsPerSecond:N0} instr/sec ({outcome.Result.NanosecondsPerInstruction:F2} ns/instr)");
            TestContext.Out.WriteLine(
                $"[MC6809 perf] {benchmark}: outcome = {outcome.Outcome}  (baseline: {medianText})");
            TestContext.Out.WriteLine(
                $"[MC6809 perf] history: {Path.Combine(perfFolder, PerfRecorder.HistoryFileName)}");
        }
    }
}
