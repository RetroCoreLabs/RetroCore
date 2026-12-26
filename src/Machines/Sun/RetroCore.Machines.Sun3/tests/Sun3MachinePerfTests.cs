//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.CPU.Base.Perf;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Per-machine performance gate per
    /// <c>src/docs/architecture/sun3-machine-port-briefing.md</c> commit cadence
    /// step #8. Runs 1,000,000 MC68020 instructions through the Sun-3/60
    /// machine over a tight NOP loop in RAM and appends the result to
    /// <c>perf/perf-history.jsonl</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Hard floor: over 1,000,000 instr/sec on commodity x64. The
    /// MC68K NuGet itself measures multiple millions on the same hardware,
    /// so the floor leaves ample headroom.
    /// </para>
    /// <para>
    /// The <see cref="Sun3BootTranslator"/> is always installed on the CPU
    /// (Option a -- see briefing). The perf loop relies on boot-mode FC=6
    /// redirect: NOPs are written through the PROM-region OBMEM fast-path so
    /// the supervisor-mode instruction stream at VA 0x1000 lands inside the
    /// PROM image (PA = PROM_BASE | 0x1000) where the harness placed them.
    /// </para>
    /// </remarks>
    [TestFixture, Category("Performance")]
    public class Sun3MachinePerfTests
    {
        private const string CpuPackage = "RetroCore.Machines.Sun3";
        private const string MachineLevel = "Sun3_60";
        private const int InstructionCount = 1_000_000;
        private const double AbsoluteFloor = 1_000_000.0;

        // Sun-3 PROM region 0x0FEF0000..0x0FEFFFFF (64 KB). The boot-mode
        // FC=6 redirect inside Sun3BootTranslator maps virtual address
        // VA & 0xFFFF onto PA PROM_BASE | (VA & 0xFFFF) -- so writing NOPs
        // into the PROM image at offset 0x1000 makes them reachable as an
        // instruction stream from VA 0x1000.
        private const uint PromBase = 0x0FEF_0000u;
        private const uint ProgramOffset = 0x0000_1000u;
        private const uint ProgramVa = ProgramOffset;             // boot-mode redirect: VA 0x1000 -> PROM+0x1000
        private const uint ProgramSize = 0x0000_1000u;            // 4 KB window of NOPs

        // MC68020 NOP encoding: 0x4E71 (big-endian word).
        private const ushort Nop = 0x4E71;

        [Test]
        public void Perf_Sun3_60_TightNopLoop_MeetsFloorAndRecordsHistory()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");

            // Fill 4 KB of the PROM image at offset 0x1000 with NOP ($4E71).
            // Writing through the flat-bus path uses the OBMEM PROM RAM range
            // (declared as Ram, not Rom, in BuildBundle so the perf harness
            // can overlay test code without rebuilding the bundle).
            for (uint offset = 0; offset < ProgramSize; offset += 2)
            {
                machine.Bus.WriteMemory16(PromBase + ProgramOffset + offset, Nop);
            }

            // Reset clears NOTBOOT so the boot-mode FC=6 redirect maps the
            // instruction stream at VA = ProgramVa onto PROM+ProgramOffset
            // where the NOPs now live. Point PC at the NOP window so the
            // timing loop sees pure NOP dispatch.
            machine.M68K.Reset();
            machine.M68K.State.PC = ProgramVa;

            string perfFolder = ResolvePerfFolder();
            PerfRunOutcome outcome = PerfHarness.RunAndRecord(
                cpuPackage: CpuPackage,
                cpuLevel: MachineLevel,
                benchmarkName: "TightLoopNOP",
                perfFolder: perfFolder,
                executeOne: () =>
                {
                    machine.M68K.ExecuteOneSafe();
                    uint programEnd = ProgramVa + ProgramSize;
                    if (machine.M68K.State.PC >= programEnd || machine.M68K.State.PC < ProgramVa)
                    {
                        machine.M68K.State.PC = ProgramVa;
                    }
                },
                instructionCount: InstructionCount);

            ReportOutcome("TightLoopNOP", outcome, perfFolder);

            Assert.That(outcome.Result.InstructionsPerSecond, Is.GreaterThan(AbsoluteFloor),
                "Sun-3/60 machine must sustain > 1,000,000 MC68020 instructions per second "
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
                $"[Sun-3 perf] {benchmark}: {InstructionCount:N0} instr in {outcome.Result.ElapsedMilliseconds:F1} ms = "
                + $"{outcome.Result.InstructionsPerSecond:N0} instr/sec ({outcome.Result.NanosecondsPerInstruction:F2} ns/instr)");
            TestContext.Out.WriteLine(
                $"[Sun-3 perf] {benchmark}: outcome = {outcome.Outcome}  (baseline: {medianText})");
            TestContext.Out.WriteLine(
                $"[Sun-3 perf] history: {Path.Combine(perfFolder, PerfRecorder.HistoryFileName)}");
        }
    }
}
