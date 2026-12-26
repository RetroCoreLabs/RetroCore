//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.CPU.Base.Perf;
using NUnit.Framework;

namespace RetroCore.CPU.MCS51.Tests
{
    /// <summary>
    /// The 1M-instruction perf gate. Only the absolute floor of 1M instructions per second is a
    /// hard assert; the comparison with this processor's history is reported, not asserted.
    /// </summary>
    [TestFixture]
    [Category("Performance")]
    public class Mcs51PerfTests : Mcs51TestFixture
    {
        private const string CpuPackage = "RetroCore.CPU.MCS51";
        private const string CpuLevelName = "I8051";
        private const int WarmupIterations = 200_000;
        private const int MeasureIterations = 1_000_000;
        private const double AbsoluteFloor = 1_000_000.0;

        /// <summary>
        /// A small loop with a timer running: MOV A,R0; ADD A,#1; MOV R0,A; MOV 30h,A; DJNZ R1,loop;
        /// SJMP loop.
        /// </summary>
        [Test]
        public void Perf_OneMillionInstructions_MeetsFloorAndRecordsHistory()
        {
            Load(0xE8, 0x24, 0x01, 0xF8, 0xF5, 0x30, 0xD9, 0xF8, 0x80, 0xF6);
            S.TMOD = 0x01;
            S.TCON = Mcs51Sfr.TconTR0;

            string perfFolder = ResolvePerfFolder();
            PerfRunOutcome outcome = PerfHarness.RunAndRecord(
                cpuPackage: CpuPackage,
                cpuLevel: CpuLevelName,
                benchmarkName: "TightLoopMix",
                perfFolder: perfFolder,
                executeOne: () => Cpu.ExecuteOne(),
                instructionCount: MeasureIterations,
                warmupIterations: WarmupIterations);

            string medianText = outcome.MachineLocalMedian > 0
                ? $"{outcome.MachineLocalMedian:N0} instr/sec on this processor"
                : "no processor-local history yet";
            TestContext.Out.WriteLine(
                $"[MCS-51 perf] TightLoopMix: {MeasureIterations:N0} instr in {outcome.Result.ElapsedMilliseconds:F1} ms = " +
                $"{outcome.Result.InstructionsPerSecond:N0} instr/sec ({outcome.Result.NanosecondsPerInstruction:F2} ns/instr)");
            TestContext.Out.WriteLine($"[MCS-51 perf] outcome = {outcome.Outcome}  (baseline: {medianText})");

            Assert.That(S.PC, Is.LessThan(0x000A), "the loop stayed in the loop");
            Assert.That(outcome.Result.InstructionsPerSecond, Is.GreaterThan(AbsoluteFloor),
                "MCS-51 core must sustain at least 1M instr/sec.");
        }

        private static string ResolvePerfFolder()
        {
            string testDir = TestContext.CurrentContext.TestDirectory;
            string packageRoot = Path.GetFullPath(Path.Combine(testDir, "..", "..", "..", ".."));
            return PerfRecorder.ResolvePerfFolder(packageRoot);
        }
    }
}
