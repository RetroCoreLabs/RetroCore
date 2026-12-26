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
    /// Performance gate for <see cref="Sun2MMU"/>. Companion to
    /// <see cref="Sun3MMUPerfTests"/> — same shape, same gate, separate
    /// perf-history line per translator so processor-local medians stay
    /// distinct.
    /// </summary>
    [TestFixture, Category("Performance")]
    public class Sun2MMUPerfTests
    {
        private const string CpuPackage = "RetroCore.Chips.Sun";
        private const string TranslatorName = "Sun2MMU";
        private const int IterationCount = 1_000_000;
        private const double AbsoluteFloor = 10_000_000.0;   // 10 M translations/sec → < 100 ns/translate
        private const int FcUserData = 1;

        private const uint PteValid = 1u << 31;
        private const uint PteUR = 1u << 27;
        private const uint PteUW = 1u << 26;
        private const uint PteUX = 1u << 25;

        [Test]
        public void Perf_TightTranslateLoop_MeetsFloorAndRecordsHistory()
        {
            // Programme a realistic working set: 256 valid pages spread across
            // 16 PMEGs, mirroring the Sun-3 perf test for fair comparison.
            // Sun-2 has 2 KB pages (vs Sun-3's 8 KB), so the VA stride and
            // working-set memory footprint differ — but the inner-loop shape
            // (segmap fetch + pagemap fetch + bit ops) is identical.
            Sun2MMU mmu = new Sun2MMU();
            const int PageCount = 256;
            uint[] testVas = new uint[PageCount];
            for (int i = 0; i < PageCount; i++)
            {
                byte pmeg = (byte)(i / 16);                                // 16 pages per PMEG → 16 PMEGs
                uint va = (uint)(i * 0x800);                               // one VA per 2 KB page
                // Page frame 0x100..0x1FF, full user perms, OBMEM space.
                uint pte = PteValid | PteUR | PteUW | PteUX | (uint)(0x100 + i);
                mmu.WriteSegmap(va, pmeg);
                mmu.WritePte(va, pte);
                testVas[i] = va;
            }

            int cursor = 0;
            int wrap = PageCount;

            string perfFolder = ResolvePerfFolder();
            PerfRunOutcome outcome = PerfHarness.RunAndRecord(
                cpuPackage: CpuPackage,
                cpuLevel: TranslatorName,
                benchmarkName: "TightTranslate",
                perfFolder: perfFolder,
                executeOne: () =>
                {
                    uint va = testVas[cursor];
                    cursor = cursor + 1 == wrap ? 0 : cursor + 1;
                    mmu.Translate(va, AccessKind.Read, FcUserData,
                        out _, out _, out _);
                },
                instructionCount: IterationCount);

            ReportOutcome("TightTranslate", outcome, perfFolder);

            Assert.That(outcome.Result.InstructionsPerSecond, Is.GreaterThan(AbsoluteFloor),
                "Sun2MMU must sustain > 10,000,000 translations per second on commodity hardware "
                + "(< 100 ns/translate). A regression here usually means an interface dispatch "
                + "snuck back into the hot path — verify Sun2MMU is still `sealed` and that "
                + "Translate carries [MethodImpl(AggressiveInlining)].");
        }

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
                $"[Sun2MMU perf] {benchmark}: {IterationCount:N0} translates in {outcome.Result.ElapsedMilliseconds:F1} ms = "
                + $"{outcome.Result.InstructionsPerSecond:N0} translates/sec ({outcome.Result.NanosecondsPerInstruction:F2} ns/translate)");
            TestContext.Out.WriteLine(
                $"[Sun2MMU perf] {benchmark}: outcome = {outcome.Outcome}  (baseline: {medianText})");
            TestContext.Out.WriteLine(
                $"[Sun2MMU perf] history: {Path.Combine(perfFolder, PerfRecorder.HistoryFileName)}");
        }
    }
}
