//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.CPU.Base.Perf;
using NUnit.Framework;

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    /// <summary>
    /// Per-machine performance gate. Runs 1,000,000 Z80 instructions through the
    /// 48K machine over a tight <c>JR $-2</c> loop in upper RAM and appends the
    /// result to <c>perf/perf-history.jsonl</c>.
    /// </summary>
    /// <remarks>
    /// Hard floor: over 5,000,000 instr/sec on commodity x64 — the Z80 NuGet
    /// itself measures multiple millions on the same hardware, so the floor leaves
    /// ample headroom. A regression here usually means a virtual dispatch crept
    /// into the hot path (ExecuteOne, fetch, or a dispatch handler).
    /// </remarks>
    [TestFixture, Category("Performance")]
    public class ZXSpectrumPerfTests
    {
        private const string CpuPackage = "RetroCore.Machines.ZXSpectrum";
        private const string MachineLevel = "Spectrum48K";
        private const int InstructionCount = 1_000_000;
        private const double AbsoluteFloor = 5_000_000.0;

        private const uint LoopAddress = 0x8000;   // upper RAM (fast path)

        [Test]
        public void Perf_Spectrum48K_TightLoop_MeetsFloorAndRecordsHistory()
        {
            ZXSpectrumMachine machine = new ZXSpectrumMachine("48k");
            machine.Reset();

            // JR $-2 (0x18 0xFE) — a 2-byte infinite loop that stays at LoopAddress,
            // so the timing loop measures pure dispatch throughput.
            machine.Bus.WriteMemory(LoopAddress, 0x18);
            machine.Bus.WriteMemory(LoopAddress + 1, 0xFE);
            machine.Z80.Registers.PC = LoopAddress;

            // The processor alone. The machine gives the Z80 a clock that steps the ULA and the other chips on
            // every bus cycle; with it on, this loop would measure the whole machine, which
            // ZXSpectrumRunPerfTests does. It is taken off here, so the figure and the stored history stay
            // what they always were: Z80 instructions a second through the Spectrum's memory, no chips stepped.
            machine.Z80.AttachBusClock(null);

            string perfFolder = ResolvePerfFolder();
            PerfRunOutcome outcome = PerfHarness.RunAndRecord(
                cpuPackage: CpuPackage,
                cpuLevel: MachineLevel,
                benchmarkName: "TightLoopJR",
                perfFolder: perfFolder,
                executeOne: () =>
                {
                    machine.Z80.ExecuteOne();
                    if (machine.Z80.Registers.PC != LoopAddress)
                        machine.Z80.Registers.PC = LoopAddress;
                },
                instructionCount: InstructionCount);

            TestContext.Out.WriteLine(
                $"[ZX Spectrum perf] TightLoopJR: {InstructionCount:N0} instr in {outcome.Result.ElapsedMilliseconds:F1} ms = "
                + $"{outcome.Result.InstructionsPerSecond:N0} instr/sec ({outcome.Result.NanosecondsPerInstruction:F2} ns/instr)");
            TestContext.Out.WriteLine(
                $"[ZX Spectrum perf] history: {Path.Combine(perfFolder, PerfRecorder.HistoryFileName)}");

            Assert.That(outcome.MiddlePerSecond, Is.GreaterThan(AbsoluteFloor),
                "ZX Spectrum 48K must sustain > 5,000,000 Z80 instructions per second on commodity hardware.");
        }

        private static string ResolvePerfFolder()
        {
            string testDir = TestContext.CurrentContext.TestDirectory;
            string packageRoot = Path.GetFullPath(Path.Combine(testDir, "..", "..", "..", ".."));
            return PerfRecorder.ResolvePerfFolder(packageRoot);
        }
    }
}
