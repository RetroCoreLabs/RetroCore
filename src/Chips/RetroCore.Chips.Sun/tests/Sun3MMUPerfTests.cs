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
    /// Performance gate required by <c>retrocore-cpu-mmu</c> §"Perf gate per
    /// translator package". Executes 1,000,000 <see cref="Sun3MMU.Translate"/>
    /// calls through <see cref="PerfHarness"/> and appends the result to
    /// <c>perf/perf-history.jsonl</c>. Throughput history is processor-model-
    /// filtered so CI and dev machines compare against their own prior numbers.
    ///
    /// <para>
    /// Only the machine-agnostic floor (more than 10,000,000 translations/sec,
    /// equivalent to less than 100 ns/translate) is a hard fail. Machine-local
    /// regression / improvement is reported but not asserted — perf is hardware-
    /// dependent and CI runners vary by 3-10× from developer laptops.
    /// </para>
    ///
    /// <para>
    /// A regression here usually means an interface dispatch snuck back into the
    /// hot path (an unsealed translator, a missing AggressiveInlining attribute
    /// on Translate, or a virtual call inside the walk).
    /// </para>
    ///
    /// <para>Sun3MMU is the first translator to ship a perf gate. Every future
    /// translator (Mc68030Pmmu as a standalone fixture, Sun-2 MMU, Sun-4c MMU,
    /// SRMMU, ND-100 paging) MUST add the same shape under its own package's
    /// tests/ folder, with its own <c>perf-history.jsonl</c>.</para>
    /// </summary>
    [TestFixture, Category("Performance")]
    public class Sun3MMUPerfTests
    {
        private const string CpuPackage = "RetroCore.Chips.Sun";
        private const string TranslatorName = "Sun3MMU";
        private const int IterationCount = 1_000_000;
        private const double AbsoluteFloor = 10_000_000.0;   // 10 M translations/sec → < 100 ns/translate
        private const int FcUserData = 1;

        // PTE bits (kept local to avoid a public-API dependency on internal
        // enum ordinals from the perf test).
        private const uint PteValid = 1u << 31;
        private const uint PteWrite = 1u << 30;

        [Test]
        public void Perf_TightTranslateLoop_MeetsFloorAndRecordsHistory()
        {
            // Programme a realistic working set: 256 valid pages spread across
            // 16 PMEGs. Tight-loop translation cycles through the 256 pages so
            // segmap + pagemap arrays both stay hot in L1 / L2 — representative
            // of a real Sun-3 inner loop touching one large array.
            Sun3MMU mmu = new Sun3MMU();
            const int PageCount = 256;
            uint[] testVas = new uint[PageCount];
            for (int i = 0; i < PageCount; i++)
            {
                byte pmeg = (byte)(i / 16);                                    // 16 pages per PMEG → 16 PMEGs
                uint va = (uint)(i * 0x2000);                                  // one VA per 8 KB page
                uint pte = PteValid | PteWrite | (uint)(0x0100 + i);           // page frame 0x0100..0x01FF
                mmu.WriteSegmap(va, pmeg);
                mmu.WritePte(va, pte);
                testVas[i] = va;
            }

            // Cycle index — mutable so the closure threads state through
            // RunAndRecord's Action without allocating per call.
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
                "Sun3MMU must sustain > 10,000,000 translations per second on commodity hardware "
                + "(< 100 ns/translate). A regression here usually means an interface dispatch "
                + "snuck back into the hot path — verify Sun3MMU is still `sealed` and that "
                + "Translate carries [MethodImpl(AggressiveInlining)].");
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
                ? $"{outcome.MachineLocalMedian:N0} translations/sec on this processor"
                : "no processor-local history yet";
            TestContext.Out.WriteLine(
                $"[Sun3MMU perf] {benchmark}: {IterationCount:N0} translates in {outcome.Result.ElapsedMilliseconds:F1} ms = "
                + $"{outcome.Result.InstructionsPerSecond:N0} translates/sec ({outcome.Result.NanosecondsPerInstruction:F2} ns/translate)");
            TestContext.Out.WriteLine(
                $"[Sun3MMU perf] {benchmark}: outcome = {outcome.Outcome}  (baseline: {medianText})");
            TestContext.Out.WriteLine(
                $"[Sun3MMU perf] history: {Path.Combine(perfFolder, PerfRecorder.HistoryFileName)}");
        }
    }
}
