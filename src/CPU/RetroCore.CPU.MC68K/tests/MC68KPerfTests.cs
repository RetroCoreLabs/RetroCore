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

            Assert.That(outcome.MiddlePerSecond, Is.GreaterThan(AbsoluteFloor),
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

            const string Benchmark = "Overhead_RealGenericTracer_Ring500";
            string perfFolder = ResolvePerfFolder();
            PerfRunOutcome outcome = PerfHarness.RunAndRecord(
                cpuPackage: CpuPackage,
                cpuLevel: CpuLevelName,
                benchmarkName: Benchmark,
                perfFolder: perfFolder,
                executeOne: () =>
                {
                    cpu.ExecuteOneSafe();
                    if (cpu.State.PC >= 0x2000 || cpu.State.PC < 0x1000) cpu.State.PC = 0x1000;
                },
                instructionCount: InstructionCount,
                warmupIterations: 50_000);

            ReportOutcome(Benchmark, outcome, perfFolder);

            // How fast a core is changes with the other programs on it and with the kind of core, so the
            // tracer is held against the same sort of work done right beside it: only writing the text of
            // the 17 registers. Turn by turn, and the middle of the turns.
            const int Turns = 7;
            const int Lines = 60_000;
            uint[] values = new uint[17];
            System.Text.StringBuilder line = new System.Text.StringBuilder(512);
            Span<double> costs = stackalloc double[Turns];
            for (int turn = 0; turn < Turns; turn++)
            {
                double traced = PerfHarness.MeasureWork(() =>
                {
                    for (int i = 0; i < Lines; i++)
                    {
                        cpu.ExecuteOneSafe();
                        if (cpu.State.PC >= 0x2000 || cpu.State.PC < 0x1000) cpu.State.PC = 0x1000;
                    }
                }, Lines, out _);
                double written = PerfHarness.MeasureWork(() =>
                {
                    for (int i = 0; i < Lines; i++) WriteRegisterText(line, values);
                }, Lines, out _);
                costs[turn] = written / traced;
            }
            costs.Sort();
            double cost = costs[Turns / 2];
            TestContext.Out.WriteLine("a traced instruction costs " + cost.ToString("F2") + " times writing its registers"
                + " (" + costs[0].ToString("F2") + " to " + costs[Turns - 1].ToString("F2") + ")");
            Assert.That(cost, Is.LessThan(MaxTraceCost),
                "The trace path has become slower for the text it writes. Reading a register through reflection is "
                + "caught by GenericTracer_ReadsNumbersWithoutAnObjectForEach in the CPU.Base tests.");
        }

        // The text of 17 registers as the tracer writes it, digit by digit, from plain numbers.
        private static void WriteRegisterText(System.Text.StringBuilder line, uint[] values)
        {
            line.Clear();
            for (int r = 0; r < values.Length; r++)
            {
                line.Append("D0");
                line.Append('=');
                for (int shift = 28; shift >= 0; shift -= 4)
                {
                    int nibble = (int)((values[r] >> shift) & 0xF);
                    line.Append(nibble < 10 ? (char)('0' + nibble) : (char)('A' + nibble - 10));
                }
                line.Append(' ');
            }
        }

        // Measured 2026-12-31: 2.2 to 2.6, alone and with eight runs at once. With the registers read through
        // reflection it was 2.9 to 3.2. This limit is a slowdown of about 1.7 times.
        private const double MaxTraceCost = 4.0;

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
                $"{outcome.Result.InstructionsPerSecond:N0} instr/sec ({outcome.Result.NanosecondsPerInstruction:F2} ns/instr) by the wall clock; " +
                $"{outcome.MiddlePerSecond:N0} instr/sec by processor time");
            TestContext.Out.WriteLine(
                $"[MC68K perf] {benchmark}: outcome = {outcome.Outcome}  (baseline: {medianText})");
            TestContext.Out.WriteLine(
                $"[MC68K perf] history: {Path.Combine(perfFolder, PerfRecorder.HistoryFileName)}");
        }
    }
}
