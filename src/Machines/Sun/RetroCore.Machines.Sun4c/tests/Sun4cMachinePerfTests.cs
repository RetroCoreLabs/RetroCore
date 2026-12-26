//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Chips.Sun;
using RetroCore.CPU.Base.Perf;
using RetroCore.CPU.SPARC;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4c.Tests
{
    /// <summary>
    /// Per-machine performance gate per
    /// <c>src/docs/architecture/sun4c-machine-port-briefing.md</c> commit cadence
    /// step #7. Runs 1,000,000 SPARC instructions through the SS2 machine
    /// over a tight NOP loop in RAM and appends the result to
    /// <c>perf/perf-history.jsonl</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Hard floor: over 1,000,000 instr/sec on commodity x64. The
    /// briefing notes SPARC v8 dispatch hits ~37 M instr/sec on the 8080
    /// reference, so the floor leaves ~37× headroom.
    /// </para>
    /// <para>
    /// The loop runs through the MMU, as every CPU access does: the MMU is taken out
    /// of boot state (ENA_NOTBOOT, S4 Chip Set PDF p11, so supervisor fetches are no
    /// longer sent to the EPROM) and VA 0x1000 is mapped to RAM page PA 0x1000 in
    /// context 0. Before 2026-10-28 the NOPs were written to the flat bus, which the
    /// CPU no longer reads, so the loop was fetching erased EPROM words and timing
    /// trap entry instead.
    /// </para>
    /// </remarks>
    [TestFixture, Category("Performance")]
    public class Sun4cMachinePerfTests
    {
        private const string CpuPackage = "RetroCore.Machines.Sun4c";
        private const string MachineLevel = "SS2";
        private const int InstructionCount = 1_000_000;
        private const double AbsoluteFloor = 1_000_000.0;

        private const uint ProgramBase = 0x0000_1000u;
        // Canonical SPARC NOP encoding: sethi 0, %g0 → 0x01000000.
        private const uint Nop = 0x0100_0000u;

        [Test]
        public void Perf_SS2_TightNopLoop_MeetsFloorAndRecordsHistory()
        {
            Sun4cMachine machine = new Sun4cMachine("ss2");

            // Load a four-NOP window into RAM at 0x1000. PC and nPC start
            // at the window's first slot; the inner loop wraps PC when it
            // walks off the end so the dispatcher always has a valid
            // instruction word ahead of it.
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            bus.WritePhysical32(ProgramBase + 0,  (int)Sun4cMemorySpace.OBMEM, Nop);
            bus.WritePhysical32(ProgramBase + 4,  (int)Sun4cMemorySpace.OBMEM, Nop);
            bus.WritePhysical32(ProgramBase + 8,  (int)Sun4cMemorySpace.OBMEM, Nop);
            bus.WritePhysical32(ProgramBase + 12, (int)Sun4cMemorySpace.OBMEM, Nop);
            machine.SystemEnable.Write(Sun4cSystemEnable.ENA_NOTBOOT);
            machine.MmuChip.Context = 0;
            machine.MmuChip.WriteSegmap(ProgramBase, 0);
            // V | W | S, type 0 (RAM), page PA 0x1000.
            machine.MmuChip.WritePte(ProgramBase, (1u << 31) | (1u << 30) | (1u << 29) | (ProgramBase >> 12));

            SPARCCpu cpu = machine.Sparc;
            cpu.State.PC = ProgramBase;
            cpu.State.NPC = ProgramBase + 4;
            // Enable traps so the CPU doesn't take an unexpected halt during
            // the warm-up; matches the perf gate already shipped on
            // src/CPU/RetroCore.CPU.SPARC.
            cpu.State.PSR |= CpuState.PSR_ET;

            string perfFolder = ResolvePerfFolder();
            PerfRunOutcome outcome = PerfHarness.RunAndRecord(
                cpuPackage: CpuPackage,
                cpuLevel: MachineLevel,
                benchmarkName: "TightLoopNOP",
                perfFolder: perfFolder,
                executeOne: () =>
                {
                    cpu.ExecuteOne();
                    if (cpu.State.PC >= ProgramBase + 16 || cpu.State.PC < ProgramBase)
                    {
                        cpu.State.PC = ProgramBase;
                        cpu.State.NPC = ProgramBase + 4;
                    }
                },
                instructionCount: InstructionCount);

            ReportOutcome("TightLoopNOP", outcome, perfFolder);

            Assert.That(outcome.Result.InstructionsPerSecond, Is.GreaterThan(AbsoluteFloor),
                "Sun-4c SS2 machine must sustain > 1,000,000 SPARC instructions per second "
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
                $"[Sun-4c perf] {benchmark}: {InstructionCount:N0} instr in {outcome.Result.ElapsedMilliseconds:F1} ms = "
                + $"{outcome.Result.InstructionsPerSecond:N0} instr/sec ({outcome.Result.NanosecondsPerInstruction:F2} ns/instr)");
            TestContext.Out.WriteLine(
                $"[Sun-4c perf] {benchmark}: outcome = {outcome.Outcome}  (baseline: {medianText})");
            TestContext.Out.WriteLine(
                $"[Sun-4c perf] history: {Path.Combine(perfFolder, PerfRecorder.HistoryFileName)}");
        }
    }
}
