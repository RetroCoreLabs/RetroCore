//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Abstractions.Cpu;
using RetroCore.CPU.Base.Perf;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// Performance gate for <see cref="MicroSparcMmu"/>: TLB-hit translations, the case every
    /// fetch, load and store of a running guest takes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The 32 TLB entries are written through ASI 6, the way the LX boot PROM loads them, so
    /// every translation is a hit and no table walk runs. The loop walks the 32 pages in order,
    /// which makes every lookup land on a different entry than the one before it, and so
    /// measures the full associative match rather than a repeat of the last hit.
    /// </para>
    /// <para>
    /// Hard floor: more than 10,000,000 translations/sec, the same floor as the other Sun MMU
    /// perf tests. Results go to <c>perf/perf-history.jsonl</c> through <see cref="PerfHarness"/>.
    /// </para>
    /// </remarks>
    [TestFixture, Category("Performance")]
    public class MicroSparcMmuPerfTests
    {
        private const string CpuPackage = "RetroCore.Chips.Sun";
        private const string TranslatorName = "MicroSparcMmu";
        private const int IterationCount = 1_000_000;
        private const double AbsoluteFloor = 10_000_000.0;   // 10 M translations/sec, under 100 ns each

        private const int AsiSupervisorInstruction = 0x09;
        private const int AsiSupervisorData = 0x0B;
        private const int PageCount = 32;

        // Tag (Figure 4.28): context 0, level code 111 (bits 5:3), no S, no IO, no PTP.
        private const uint TagLevelPage = 7u << 3;

        // Data word (Figure 4.8): ACC 3 (read/write/execute for user and supervisor), R and M set.
        private const uint DataAcc3 = 3u << 2;
        private const uint DataReferenced = 1u << 5;
        private const uint DataModified = 1u << 6;

        [Test]
        public void Perf_TlbHitRead_MeetsFloorAndRecordsHistory()
        {
            MicroSparcMmu mmu = BuildMmuWithFullTlb(out uint[] testVas);
            int cursor = 0;

            string perfFolder = ResolvePerfFolder();
            PerfRunOutcome outcome = PerfHarness.RunAndRecord(
                cpuPackage: CpuPackage,
                cpuLevel: TranslatorName,
                benchmarkName: "TlbHitRead",
                perfFolder: perfFolder,
                executeOne: () =>
                {
                    uint va = testVas[cursor] | 0x123u;
                    cursor = (cursor + 1) & (PageCount - 1);
                    mmu.Translate(va, AccessKind.Read, AsiSupervisorData, out _, out _, out _);
                },
                instructionCount: IterationCount);

            ReportOutcome("TlbHitRead", outcome, perfFolder);
            Assert.That(outcome.Result.InstructionsPerSecond, Is.GreaterThan(AbsoluteFloor),
                "MicroSparcMmu must sustain more than 10,000,000 TLB-hit translations per second.");
        }

        [Test]
        public void Perf_TlbHitFetch_MeetsFloorAndRecordsHistory()
        {
            MicroSparcMmu mmu = BuildMmuWithFullTlb(out uint[] testVas);
            int cursor = 0;

            string perfFolder = ResolvePerfFolder();
            PerfRunOutcome outcome = PerfHarness.RunAndRecord(
                cpuPackage: CpuPackage,
                cpuLevel: TranslatorName,
                benchmarkName: "TlbHitFetch",
                perfFolder: perfFolder,
                executeOne: () =>
                {
                    uint va = testVas[cursor] | 0x40u;
                    cursor = (cursor + 1) & (PageCount - 1);
                    mmu.Translate(va, AccessKind.InstructionFetch, AsiSupervisorInstruction, out _, out _, out _);
                },
                instructionCount: IterationCount);

            ReportOutcome("TlbHitFetch", outcome, perfFolder);
            Assert.That(outcome.Result.InstructionsPerSecond, Is.GreaterThan(AbsoluteFloor),
                "MicroSparcMmu must sustain more than 10,000,000 TLB-hit fetch translations per second.");
        }

        /// <summary>
        /// An enabled MMU with all 32 TLB entries holding level-3 PTEs for consecutive pages.
        /// </summary>
        private static MicroSparcMmu BuildMmuWithFullTlb(out uint[] testVas)
        {
            MicroSparcMmu mmu = new MicroSparcMmu();
            testVas = new uint[PageCount];
            for (int i = 0; i < PageCount; i++)
            {
                uint va = 0x0010_0000u + ((uint)i << 12);
                uint ppn = 0x0200u + (uint)i;                       // PA 0x00200000 + i pages
                mmu.WriteDiagnostic((uint)(i * 8 + 4), va | TagLevelPage);
                mmu.WriteDiagnostic((uint)(i * 8), (ppn << 8) | DataModified | DataReferenced | DataAcc3);
                testVas[i] = va;
            }
            mmu.WriteRegister(0x000u, 1u);                          // PCR: EN set, BM clear
            return mmu;
        }

        /// <summary>
        /// The <c>perf/</c> folder at the package root, four folders up from the test bin directory.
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
                ? $"{outcome.MachineLocalMedian:N0} translations/sec on this processor"
                : "no processor-local history yet";
            TestContext.Out.WriteLine(
                $"[MicroSparcMmu perf] {benchmark}: {IterationCount:N0} translates in {outcome.Result.ElapsedMilliseconds:F1} ms = "
                + $"{outcome.Result.InstructionsPerSecond:N0} translates/sec ({outcome.Result.NanosecondsPerInstruction:F2} ns/translate)");
            TestContext.Out.WriteLine(
                $"[MicroSparcMmu perf] {benchmark}: outcome = {outcome.Outcome}  (baseline: {medianText})");
            TestContext.Out.WriteLine(
                $"[MicroSparcMmu perf] history: {Path.Combine(perfFolder, PerfRecorder.HistoryFileName)}");
        }
    }
}
