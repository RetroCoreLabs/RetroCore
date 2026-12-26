//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.CPU.Base.Perf;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// Performance gate required by PACKAGE-STANDARD.md §7.1. Executes
    /// 1,000,000 MC68K instructions through <see cref="PerfHarness"/> and
    /// appends the result to <c>perf/perf-history.jsonl</c>. Throughput
    /// history is processor-model-filtered so CI and dev machines compare
    /// against their own prior numbers.
    ///
    /// <para>Only the machine-agnostic floor (over 1M instr/sec) is
    /// a hard fail. Machine-local regression / improvement is reported but
    /// not asserted.</para>
    ///
    /// <para>The <c>src/tools/PerfReport</c> tool aggregates these
    /// outcomes across every CPU package.</para>
    /// </summary>
    [TestFixture, Category("Performance")]
    public class MC68KPerfTests
    {
        private const string CpuPackage = "RetroCore.CPU.MC68K";
        private const string CpuLevelName = "M68000";
        private const int InstructionCount = 1_000_000;
        private const double AbsoluteFloor = 1_000_000.0;

        [Test]
        public void Perf_TightNopLoop_MeetsFloorAndRecordsHistory()
        {
            MockSystemBus bus = new MockSystemBus();

            // Reset vectors so Reset() loads a clean PC.
            bus.WriteLong(0x000000, 0x00010000);  // Initial SSP
            bus.WriteLong(0x000004, 0x00001000);  // Initial PC

            MC68KCpu cpu = new MC68KCpu(bus);
            cpu.Reset();

            // Fill the first 4 KB of instruction memory starting at 0x1000 with
            // NOP ($4E71). PC stays inside this window for the tight loop.
            for (uint addr = 0x1000; addr < 0x2000; addr += 2)
            {
                bus.WriteWord(addr, 0x4E71);
            }

            string perfFolder = ResolvePerfFolder();
            PerfRunOutcome outcome = PerfHarness.RunAndRecord(
                cpuPackage: CpuPackage,
                cpuLevel: CpuLevelName,
                benchmarkName: "TightLoopNOP",
                perfFolder: perfFolder,
                executeOne: () =>
                {
                    cpu.ExecuteOneSafe();
                    // Wrap PC inside the NOP window so we keep fetching 0x4E71.
                    if (cpu.State.PC >= 0x2000 || cpu.State.PC < 0x1000)
                    {
                        cpu.State.PC = 0x1000;
                    }
                },
                instructionCount: InstructionCount);

            ReportOutcome("TightLoopNOP", outcome, perfFolder);

            Assert.That(outcome.Result.InstructionsPerSecond, Is.GreaterThan(AbsoluteFloor),
                "MC68K CPU must sustain > 1,000,000 instructions per second on commodity hardware. " +
                "A regression here usually means a virtual dispatch snuck into the hot path " +
                "(ExecuteOne, FetchInstruction, or a dispatch handler).");
        }

        [Test]
        public void Overhead_RealGenericTracer_Ring500()
        {
            // Production trace path on the widest register set traced here (SR + D0-D7 +
            // A0-A7 = 17 registers): the shared GenericDisassemblyTracer formats
            // disassembly + every traced register, feeding a 500-entry ring. Confirms the
            // cached-getter design keeps even the heaviest CPUs quick while tracing is on.
            MockSystemBus bus = new MockSystemBus();
            bus.WriteLong(0x000000, 0x00010000);
            bus.WriteLong(0x000004, 0x00001000);
            MC68KCpu cpu = new MC68KCpu(bus);
            cpu.Reset();
            for (uint addr = 0x1000; addr < 0x2000; addr += 2)
            {
                bus.WriteWord(addr, 0x4E71);  // NOP
            }

            cpu.Tracer = cpu.CreateDisassemblyTracer();
            cpu.TracingEnabled = true;
            cpu.EnableTraceRingBuffer(capacity: 500);

            for (int i = 0; i < 50_000; i++)
            {
                cpu.ExecuteOneSafe();
                if (cpu.State.PC >= 0x2000 || cpu.State.PC < 0x1000) cpu.State.PC = 0x1000;
            }

            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < InstructionCount; i++)
            {
                cpu.ExecuteOneSafe();
                if (cpu.State.PC >= 0x2000 || cpu.State.PC < 0x1000) cpu.State.PC = 0x1000;
            }
            sw.Stop();

            double ips = InstructionCount / sw.Elapsed.TotalSeconds;
            TestContext.Out.WriteLine(
                $"[MC68K perf] Overhead_RealGenericTracer_Ring500: {InstructionCount:N0} instr in {sw.Elapsed.TotalMilliseconds:F1} ms = {ips:N0} instr/sec ({sw.Elapsed.TotalMilliseconds * 1_000_000.0 / InstructionCount:F2} ns/instr)");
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
                $"[MC68K perf] {benchmark}: {InstructionCount:N0} instr in {outcome.Result.ElapsedMilliseconds:F1} ms = " +
                $"{outcome.Result.InstructionsPerSecond:N0} instr/sec ({outcome.Result.NanosecondsPerInstruction:F2} ns/instr)");
            TestContext.Out.WriteLine(
                $"[MC68K perf] {benchmark}: outcome = {outcome.Outcome}  (baseline: {medianText})");
            TestContext.Out.WriteLine(
                $"[MC68K perf] history: {Path.Combine(perfFolder, PerfRecorder.HistoryFileName)}");
        }
    }
}
