// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.IO;
using RetroCore.CPU.Base.Perf;
using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// Performance gate required by PACKAGE-STANDARD.md §7.1. Executes 1,000,000
/// SPARC instructions through <see cref="PerfHarness"/> and appends the
/// result to <c>perf/perf-history.jsonl</c>. Throughput history is
/// processor-model-filtered so CI and dev machines compare against their
/// own prior numbers.
///
/// Only the machine-agnostic floor (over 1M instr/sec) is a hard fail.
/// Machine-local regression / improvement is reported but not asserted.
///
/// The <c>src/tools/PerfReport</c> tool aggregates these outcomes across
/// every CPU package.
/// </summary>
[TestFixture, Category("Performance")]
public class SPARCPerfTests
{
    private const string CpuPackage = "RetroCore.CPU.SPARC";
    private const string CpuLevelName = "MB86900";
    private const uint ProgramBase = 0x0000_1000u;
    private const int InstructionCount = 1_000_000;
    private const double AbsoluteFloor = 1_000_000.0;

    [Test]
    public void Perf_TightNopLoop_MeetsFloorAndRecordsHistory()
    {
        TestBus bus = new TestBus(0x100000);

        // Tight 2-instruction loop:
        //   0x1000: add %g0, %g0, %g0       — SPARC NOP encoding
        //   0x1004: ba,a 0x1000             — branch always, annul bit
        //
        // Encoding:
        //   NOP = sethi 0, %g0 → 0x01000000 (the canonical SPARC NOP).
        //   Use that and let the delay slot land on PC+4 which is also NOP.
        const uint NOP = 0x01000000u;
        bus.WriteInstruction(ProgramBase + 0, NOP);
        bus.WriteInstruction(ProgramBase + 4, NOP);
        bus.WriteInstruction(ProgramBase + 8, NOP);
        bus.WriteInstruction(ProgramBase + 12, NOP);

        SPARCCpu cpu = new SPARCCpu(bus, CpuLevel.MB86900);
        cpu.State.PC = ProgramBase;
        cpu.State.NPC = ProgramBase + 4;
        cpu.State.PSR |= CpuState.PSR_ET;

        string perfFolder = ResolvePerfFolder();
        PerfRunOutcome outcome = PerfHarness.RunAndRecord(
            cpuPackage: CpuPackage,
            cpuLevel: CpuLevelName,
            benchmarkName: "TightLoopNOP",
            perfFolder: perfFolder,
            executeOne: () =>
            {
                cpu.ExecuteOne();
                // Keep PC wrapping inside the NOP window.
                if (cpu.State.PC >= ProgramBase + 16 || cpu.State.PC < ProgramBase)
                {
                    cpu.State.PC = ProgramBase;
                    cpu.State.NPC = ProgramBase + 4;
                }
            },
            instructionCount: InstructionCount);

        ReportOutcome("TightLoopNOP", outcome, perfFolder);

        Assert.That(outcome.Result.InstructionsPerSecond, Is.GreaterThan(AbsoluteFloor),
            "SPARC CPU must sustain > 1,000,000 instructions per second on commodity hardware.");
    }

    [Test]
    public void Overhead_RealGenericTracer_Ring500()
    {
        // Production trace path on the widest register set traced here (PSR + g1-g7 +
        // o0-o7 = 15 windowed registers): the shared GenericDisassemblyTracer formats
        // disassembly + every traced register, feeding a 500-entry ring. Confirms the
        // cached-getter design keeps even the heaviest CPUs quick while tracing is on.
        TestBus bus = new TestBus(0x100000);
        const uint NOP = 0x01000000u;
        for (uint o = 0; o < 16; o += 4) bus.WriteInstruction(ProgramBase + o, NOP);

        SPARCCpu cpu = new SPARCCpu(bus, CpuLevel.MB86900);
        cpu.State.PC = ProgramBase;
        cpu.State.NPC = ProgramBase + 4;
        cpu.State.PSR |= CpuState.PSR_ET;

        cpu.Tracer = cpu.CreateDisassemblyTracer();
        cpu.TracingEnabled = true;
        cpu.EnableTraceRingBuffer(capacity: 500);

        for (int i = 0; i < 50_000; i++)
        {
            cpu.ExecuteOne();
            if (cpu.State.PC >= ProgramBase + 16 || cpu.State.PC < ProgramBase)
            {
                cpu.State.PC = ProgramBase;
                cpu.State.NPC = ProgramBase + 4;
            }
        }

        System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < InstructionCount; i++)
        {
            cpu.ExecuteOne();
            if (cpu.State.PC >= ProgramBase + 16 || cpu.State.PC < ProgramBase)
            {
                cpu.State.PC = ProgramBase;
                cpu.State.NPC = ProgramBase + 4;
            }
        }
        sw.Stop();

        double ips = InstructionCount / sw.Elapsed.TotalSeconds;
        TestContext.Out.WriteLine(
            $"[SPARC perf] Overhead_RealGenericTracer_Ring500: {InstructionCount:N0} instr in {sw.Elapsed.TotalMilliseconds:F1} ms = {ips:N0} instr/sec ({sw.Elapsed.TotalMilliseconds * 1_000_000.0 / InstructionCount:F2} ns/instr)");
        Assert.That(ips, Is.GreaterThan(300_000),
            "Generic tracer + 500-ring debug path must clear 300K instr/sec; falling below signals per-line reflection crept back in.");
    }

    /// <summary>
    /// Resolve the <c>perf/</c> folder at the package root from the test
    /// bin directory — pkg/tests/bin/Config/net10.0 — four segments up.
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
            $"[SPARC perf] {benchmark}: {InstructionCount:N0} instr in {outcome.Result.ElapsedMilliseconds:F1} ms = " +
            $"{outcome.Result.InstructionsPerSecond:N0} instr/sec ({outcome.Result.NanosecondsPerInstruction:F2} ns/instr)");
        TestContext.Out.WriteLine(
            $"[SPARC perf] {benchmark}: outcome = {outcome.Outcome}  (baseline: {medianText})");
        TestContext.Out.WriteLine(
            $"[SPARC perf] history: {Path.Combine(perfFolder, PerfRecorder.HistoryFileName)}");
    }
}
