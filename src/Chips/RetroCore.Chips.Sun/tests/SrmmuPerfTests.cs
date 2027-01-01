//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Cpu;
using RetroCore.CPU.Base.Perf;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The speed of <see cref="Srmmu"/> for pages it knows already, which nearly all accesses of a program go to.
    /// </summary>
    /// <remarks>
    /// 32 pages in turn. The floor is that of the other Sun MMUs: more than 10,000,000 translations in a second. Results go to
    /// <c>perf/perf-history.jsonl</c> through <see cref="PerfHarness"/>.
    /// </remarks>
    [TestFixture, Category("Performance")]
    public class SrmmuPerfTests
    {
        private const string CpuPackage = "RetroCore.Chips.Sun";
        private const string TranslatorName = "Srmmu";
        private const int IterationCount = 1_000_000;
        private const double AbsoluteFloor = 10_000_000.0;
        private const uint PageCount = 32;

        [TestCase(AccessKind.Read, 0x0B, "KnownPageRead")]
        [TestCase(AccessKind.Write, 0x0B, "KnownPageWrite")]
        [TestCase(AccessKind.InstructionFetch, 0x09, "KnownPageFetch")]
        public void Perf_KnownPage_MeetsFloorAndRecordsHistory(AccessKind kind, int asi, string benchmark)
        {
            Srmmu mmu = MmuThatKnowsItsPages();
            uint page = 0;
            string packageRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", ".."));
            PerfRunOutcome outcome = PerfHarness.RunAndRecord(
                cpuPackage: CpuPackage,
                cpuLevel: TranslatorName,
                benchmarkName: benchmark,
                perfFolder: PerfRecorder.ResolvePerfFolder(packageRoot),
                executeOne: () =>
                {
                    page = (page + 1) & (PageCount - 1);
                    mmu.Translate((page << 12) | 0x124, kind, asi, out _, out _, out _);
                },
                instructionCount: IterationCount);

            TestContext.Out.WriteLine($"[Srmmu perf] {benchmark}: {outcome.Result.NanosecondsPerInstruction:F2} ns for one translation, outcome {outcome.Outcome}");
            Assert.That(outcome.MiddlePerSecond, Is.GreaterThan(AbsoluteFloor));
        }

        /// <summary>
        /// Neither a page that is known nor a walk through the tables takes memory from the host.
        /// </summary>
        /// <param name="held">
        /// Whether pages stay known; without it each access walks.
        /// </param>
        [Test]
        public void ATranslation_AllocatesNothing([Values] bool held)
        {
            Srmmu mmu = MmuThatKnowsItsPages();
            mmu.TlbEnabled = held;
            Translate(mmu, 100);
            long before = GC.GetAllocatedBytesForCurrentThread();
            Translate(mmu, 100_000);
            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
        }

        private static void Translate(Srmmu mmu, int count)
        {
            for (int i = 0; i < count; i++)
            {
                mmu.Translate(((uint)i & (PageCount - 1)) << 12, AccessKind.Read, 0x0B, out _, out _, out _);
            }
        }

        // Context table at 1000, tables of level 1 to 3 at 2000, 3000 and 4000; all accesses allowed.
        private static Srmmu MmuThatKnowsItsPages()
        {
            uint[] memory = new uint[0x5000 / 4];
            memory[0x1000 / 4] = 0x201;
            memory[0x2000 / 4] = 0x301;
            memory[0x3000 / 4] = 0x401;
            for (uint i = 0; i < PageCount; i++) memory[(0x4000 / 4) + i] = ((0x80 + i) << 8) | (3u << 2) | 2u;
            Srmmu mmu = new Srmmu
            {
                PhysicalReadUInt32 = address => memory[address / 4],
                PhysicalWriteUInt32 = (address, value) => memory[address / 4] = value,
                ControlRegister = 1,
                ContextTablePointer = 0x100,
            };
            for (uint page = 0; page < PageCount; page++)
            {
                Assert.That(mmu.Translate(page << 12, AccessKind.Write, 0x0B, out _, out _, out _), Is.True);
            }
            return mmu;
        }
    }
}
