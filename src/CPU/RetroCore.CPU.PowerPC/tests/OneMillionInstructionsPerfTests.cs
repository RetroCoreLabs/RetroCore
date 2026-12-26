// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System;
using System.IO;
using RetroCore.CPU.Base.Perf;
using NUnit.Framework;

namespace RetroCore.CPU.PowerPC.Tests;

/// <summary>
/// Performance gate required by PACKAGE-STANDARD.md §7.1.
///
/// Executes exactly 1,000,000 PowerPC instructions of a tight loop and records the
/// result through <see cref="PerfHarness"/>. Throughput history is persisted to
/// <c>perf/perf-history.jsonl</c> (committed — enables cross-commit regression
/// detection). The recorder classifies each run against the median of the last N
/// matching runs FROM THE SAME MACHINE so CI and developer PCs are judged against
/// their own prior numbers, not an absolute baseline that doesn't translate across
/// hardware.
///
/// The only <b>failing</b> assertion here is the machine-agnostic floor:
/// over 1,000,000 instr/sec. Any modern PC clears that by two orders of
/// magnitude — if we ever drop below it, something fundamentally broken happened
/// (e.g., a virtual ExecuteOne snuck in, or we're in a debugger attached to the
/// JIT). Regression / Improvement outcomes vs the machine-local history are reported
/// via <see cref="TestContext.Out"/> but do not fail the test — perf data is noisy
/// and hard-failing a commit because one unlucky sample drifted outside the
/// tolerance band would create a flaky gate.
///
/// The cross-CPU report in
/// <c>RetroCore.Diagnostics.Perf</c> aggregates these outcomes across
/// all CPU packages for a repo-wide view.
///
/// Run just this category:
///   dotnet test --filter Category=Performance
/// </summary>
[TestFixture, Category("Performance")]
public class OneMillionInstructionsPerfTests
{
    private const int InstructionCount = 1_000_000;
    private const uint ProgramBase = 0x0000_1000u;
    private const string CpuPackage = "RetroCore.CPU.PowerPC";
    private const string CpuLevelName = "G3_750";
    private const string BenchmarkName = "TightLoopAddiBranch";
    private const double AbsoluteFloor = 1_000_000.0;

    [Test]
    public void ExecuteOneMillion_TightLoop_MeetsFloorAndRecordsHistory()
    {
        TestBus bus = new TestBus();

        // 2-instruction tight loop at 0x1000:
        //   0x1000: addi r3, r3, 1       ; opcode 14, D-form
        //   0x1004: b    -4              ; opcode 18, I-form, relative -4
        uint addi = PPCEncoder.D(14, rt: 3, ra: 3, d: 1);
        uint bBack = PPCEncoder.I(18, li: -4, aa: 0, lk: 0);
        bus.WriteInstruction(ProgramBase + 0, addi);
        bus.WriteInstruction(ProgramBase + 4, bBack);

        PowerPCCpu cpu = new PowerPCCpu(bus);
        cpu.Reset();
        cpu.State.PC = ProgramBase;
        cpu.State.GPR3 = 0;
        cpu.State.MSR |= 0x00008000; // EE enabled (keeps semantics tight for the loop)

        // Resolve the package's perf/ folder. TestContext.CurrentContext.TestDirectory
        // is the test bin/Debug/net10.0 folder; walk up to the package root.
        string testDir = TestContext.CurrentContext.TestDirectory;
        string packageRoot = Path.GetFullPath(Path.Combine(testDir, "..", "..", "..", ".."));
        string perfFolder = PerfRecorder.ResolvePerfFolder(packageRoot);

        PerfRunOutcome outcome = PerfHarness.RunAndRecord(
            cpuPackage: CpuPackage,
            cpuLevel: CpuLevelName,
            benchmarkName: BenchmarkName,
            perfFolder: perfFolder,
            executeOne: () => cpu.ExecuteOne(),
            instructionCount: InstructionCount);

        // Sanity: the loop must have executed — addi should have incremented r3.
        Assert.That(cpu.State.GPR3, Is.GreaterThan(0u),
            "ExecuteOne didn't mutate state — the tight loop never ran.");

        string medianText = outcome.MachineLocalMedian > 0
            ? $"{outcome.MachineLocalMedian:N0} instr/sec on {Environment.MachineName}"
            : "no machine-local history yet";

        TestContext.Out.WriteLine(
            $"[PowerPC perf gate] {InstructionCount:N0} instr in {outcome.Result.ElapsedMilliseconds:F1} ms " +
            $"= {outcome.Result.InstructionsPerSecond:N0} instr/sec " +
            $"({outcome.Result.NanosecondsPerInstruction:F2} ns/instr)");
        TestContext.Out.WriteLine($"[PowerPC perf gate] machine-local outcome: {outcome.Outcome}  (baseline: {medianText})");
        TestContext.Out.WriteLine($"[PowerPC perf gate] history: {Path.Combine(perfFolder, PerfRecorder.HistoryFileName)}");

        if (outcome.Outcome == PerfOutcome.Regression)
        {
            TestContext.Out.WriteLine(
                $"[PowerPC perf gate] WARN: current run dropped more than {PerfRecorder.DefaultRegressionTolerance:P0} " +
                $"below this machine's median ({outcome.MachineLocalMedian:N0} instr/sec). " +
                $"Consider investigating the last CpuBase / RegistersBase / dispatch-table change.");
        }

        // Only the machine-agnostic floor is a hard gate. Machine-local regression
        // is informational — too noisy to fail CI on a single unlucky sample.
        Assert.That(outcome.Result.InstructionsPerSecond, Is.GreaterThan(AbsoluteFloor),
            "PowerPC CPU must sustain > 1,000,000 instructions per second on commodity hardware. " +
            "A regression here usually means a virtual dispatch snuck into the hot path " +
            "(ExecuteOne, FetchInstruction, or a dispatch handler).");
    }
}
