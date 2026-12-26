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
    /// Performance gate for <see cref="Sun4cMMU"/> per <c>retrocore-cpu-mmu</c>
    /// §"Perf gate per translator package" and the sun-4c machine port briefing
    /// step #2. Executes 1,000,000 <see cref="Sun4cMMU.Translate"/> calls through
    /// <see cref="PerfHarness"/> and appends the result to
    /// <c>perf/perf-history.jsonl</c>. Throughput history is processor-model-
    /// filtered so CI and dev machines compare against their own prior numbers.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Hard floor: more than 10,000,000 translations/sec, equivalent to
    /// less than 100 ns/translate. Machine-local regression / improvement is
    /// reported but not asserted — perf is hardware-dependent.
    /// </para>
    ///
    /// <para>
    /// A regression here usually means an interface dispatch snuck back into
    /// the hot path (an unsealed translator, a missing
    /// <see cref="System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining"/>
    /// attribute on <c>Translate</c>, or a virtual call inside the walk). The
    /// briefing notes that SPARC v8 dispatch can hit 37 M instr/sec on
    /// commodity x64; the MMU shouldn't be the bottleneck.
    /// </para>
    /// </remarks>
    [TestFixture, Category("Performance")]
    public class Sun4cMMUPerfTests
    {
        private const string CpuPackage = "RetroCore.Chips.Sun";
        private const string TranslatorName = "Sun4cMMU";
        private const int IterationCount = 1_000_000;
        private const double AbsoluteFloor = 10_000_000.0;   // 10 M translations/sec → < 100 ns/translate

        // SPARC supervisor-data ASI — the most common non-control-space side channel.
        private const int AsiSupervisorData = 0x0B;

        // PTE bits — kept local to avoid a public-API dependency on the
        // Sun4cPteBits enum ordinals from the perf test.
        private const uint PteValid = 1u << 31;
        private const uint PteWrite = 1u << 30;

        [Test]
        public void Perf_TightTranslateLoop_MeetsFloorAndRecordsHistory()
        {
            // Programme a realistic working set: 256 valid pages spread across
            // 4 PMEGs. With 64 pages per PMEG and 4 KB pages, this covers
            // 256 × 4 KB = 1 MB of VA. Tight-loop translation cycles through
            // the 256 pages so segmap + pagemap arrays both stay hot in L1.
            Sun4cMMU mmu = new Sun4cMMU();           // 16 contexts × 128 PMEGs (SS2 profile)
            const int PageCount = 256;
            uint[] testVas = new uint[PageCount];
            for (int i = 0; i < PageCount; i++)
            {
                byte pmeg = (byte)(i / 64);                                     // 64 pages per PMEG → 4 PMEGs
                uint va = (uint)(i * 0x1000);                                   // one VA per 4 KB page
                uint pte = PteValid | PteWrite | (uint)(0x0100 + i);            // page frame 0x0100..0x01FF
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
                    mmu.Translate(va, AccessKind.Read, AsiSupervisorData,
                        out _, out _, out _);
                },
                instructionCount: IterationCount);

            ReportOutcome("TightTranslate", outcome, perfFolder);

            Assert.That(outcome.Result.InstructionsPerSecond, Is.GreaterThan(AbsoluteFloor),
                "Sun4cMMU must sustain > 10,000,000 translations per second on commodity hardware "
                + "(< 100 ns/translate). A regression here usually means an interface dispatch "
                + "snuck back into the hot path — verify Sun4cMMU is still `sealed` and that "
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
                $"[Sun4cMMU perf] {benchmark}: {IterationCount:N0} translates in {outcome.Result.ElapsedMilliseconds:F1} ms = "
                + $"{outcome.Result.InstructionsPerSecond:N0} translates/sec ({outcome.Result.NanosecondsPerInstruction:F2} ns/translate)");
            TestContext.Out.WriteLine(
                $"[Sun4cMMU perf] {benchmark}: outcome = {outcome.Outcome}  (baseline: {medianText})");
            TestContext.Out.WriteLine(
                $"[Sun4cMMU perf] history: {Path.Combine(perfFolder, PerfRecorder.HistoryFileName)}");
        }
    }
}
