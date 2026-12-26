//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.CPU.Base.Perf;
using RetroCore.CPU.MC68K;
using RetroCore.Machines.Sun2.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun2.Tests
{
    /// <summary>
    /// Per-machine performance gate for the Sun-2/120 (cf. the Sun-4c
    /// machine's <c>Sun4cMachinePerfTests</c> — same pattern, MC68010
    /// instead of SPARC). Runs 1,000,000 MC68010 instructions through a
    /// tight NOP loop placed in RAM and appends the result to
    /// <c>perf/perf-history.jsonl</c> via <see cref="PerfHarness"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Hard floor: over 1,000,000 instr/sec on commodity x64.
    /// MC68K's measured dispatch sits comfortably above this on developer
    /// hardware; the floor exists to catch the "virtual dispatch snuck into
    /// the hot path" class of regression rather than to track per-build
    /// jitter (the machine-local median in the JSONL history serves that).
    /// </para>
    /// <para>
    /// The MMU is not yet plugged into the MC68010's translation path
    /// (Sun2Machine sets <c>Translator = null</c> at construction — the
    /// briefing's Phase-7 work item leaves MMU activation behind PROM POST
    /// programming the system-enable register). The perf loop therefore
    /// executes from flat-bus RAM with translation bypassed; once the
    /// Translator hook lands, this same fixture exercises the MMU-mediated
    /// path and the absolute floor stays the same — only the machine-local
    /// median moves.
    /// </para>
    /// </remarks>
    [TestFixture, Category("Performance")]
    public class Sun2MachinePerfTests
    {
        private const string CpuPackage = "RetroCore.Machines.Sun2";
        private const string MachineLevel = "Sun2_120";
        private const int InstructionCount = 1_000_000;
        private const double AbsoluteFloor = 1_000_000.0;

        private const uint ProgramBase = 0x0000_1000u;
        // MC68K NOP encoding: 0x4E71 (16-bit). We seat four NOPs in a tight
        // loop and wrap PC when it walks off the end.
        private const ushort Nop = 0x4E71;

        [Test]
        public void Perf_Sun2_120_TightNopLoop_MeetsFloorAndRecordsHistory()
        {
            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            machine.Reset();

            // Plant four NOPs in RAM at 0x1000. PC starts at the window's
            // first slot; the inner loop wraps PC when it walks off the end
            // so dispatch always has a valid opcode word ahead of it.
            machine.Bus.WriteMemory16(ProgramBase + 0, Nop);
            machine.Bus.WriteMemory16(ProgramBase + 2, Nop);
            machine.Bus.WriteMemory16(ProgramBase + 4, Nop);
            machine.Bus.WriteMemory16(ProgramBase + 6, Nop);

            MC68KCpu cpu = machine.Cpu68010;
            cpu.State.PC = ProgramBase;

            string perfFolder = ResolvePerfFolder();
            PerfRunOutcome outcome = PerfHarness.RunAndRecord(
                cpuPackage: CpuPackage,
                cpuLevel: MachineLevel,
                benchmarkName: "TightLoopNOP",
                perfFolder: perfFolder,
                executeOne: () =>
                {
                    cpu.ExecuteOne();
                    if (cpu.State.PC >= ProgramBase + 8 || cpu.State.PC < ProgramBase)
                    {
                        cpu.State.PC = ProgramBase;
                    }
                },
                instructionCount: InstructionCount);

            ReportOutcome("TightLoopNOP", outcome, perfFolder);

            Assert.That(outcome.Result.InstructionsPerSecond, Is.GreaterThan(AbsoluteFloor),
                "Sun-2/120 machine must sustain > 1,000,000 MC68010 instructions per second "
                + "on commodity hardware. A regression here usually means a virtual dispatch "
                + "snuck into the hot path (ExecuteOne, FetchInstruction, or a dispatch handler).");
        }

        /// <summary>
        /// Resolve the <c>perf/</c> folder at the package root from the test
        /// bin directory — PKG/tests/bin/CONFIG/net10.0 → four segments up.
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
                $"[Sun-2 perf] {benchmark}: {InstructionCount:N0} instr in {outcome.Result.ElapsedMilliseconds:F1} ms = "
                + $"{outcome.Result.InstructionsPerSecond:N0} instr/sec ({outcome.Result.NanosecondsPerInstruction:F2} ns/instr)");
            TestContext.Out.WriteLine(
                $"[Sun-2 perf] {benchmark}: outcome = {outcome.Outcome}  (baseline: {medianText})");
            TestContext.Out.WriteLine(
                $"[Sun-2 perf] history: {Path.Combine(perfFolder, PerfRecorder.HistoryFileName)}");
        }
    }
}
