//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;

using RetroCore.Abstractions.Chips;
using RetroCore.SystemBus;

using NUnit.Framework;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// Profiles the cost of a memory read on the CPU hot path for the C128's paged
    /// MMU dispatch, against a plain fast-path RAM bus (the C64-style baseline). The
    /// point is to decide — with numbers, not assumptions — whether the per-access
    /// region scan in <c>PagedMemoryMapper</c> is worth replacing with an O(1)
    /// page-dispatch table. Explicit (not part of the normal run).
    /// </summary>
    [TestFixture]
    [Category("Performance")]
    [Explicit("Microbenchmark — run on demand to compare paged vs fast-path memory dispatch.")]
    public class C128MemoryDispatchPerfTests
    {
        private const int Warmup = 2_000_000;
        private const int Iterations = 50_000_000;

        [Test]
        public void Profile_PagedVsFastPath_ReadCost()
        {
            // The C128 bus — RAM goes through the paged MMU mapper.
            C128Machine c128 = new C128Machine();
            // A plain fast-path RAM bus — the dispatch the C64 enjoys.
            SystemBus.SystemBus baseline = new MachineBuilder()
                .WithCpuType(CpuArchitecture.MOS6502)
                .Memory().Ram(0x0000, 0xFFFF, "RAM")
                .Build();

            // Dominant real-world case: RAM reads in $0200-$3FFF (zero page / stack /
            // low RAM + program). Both buses serve RAM here.
            double pagedRamNs = TimeReads(addr => c128.Peek(addr), 0x0200, 0x3FFF);
            double fastRamNs = TimeReads(addr => baseline.ReadMemory(addr), 0x0200, 0x3FFF);

            // ROM read ($C000-$CFFF KERNAL on the C128, plain RAM on the baseline) —
            // a second common case (instruction fetch from ROM).
            double pagedRomNs = TimeReads(addr => c128.Peek(addr), 0xC000, 0xCFFF);

            TestContext.Out.WriteLine($"[C128 mem perf] paged RAM read  : {pagedRamNs:F3} ns/access");
            TestContext.Out.WriteLine($"[C128 mem perf] fast-path RAM   : {fastRamNs:F3} ns/access");
            TestContext.Out.WriteLine($"[C128 mem perf] paged ROM read  : {pagedRomNs:F3} ns/access");
            double ratio = fastRamNs > 0.0 ? pagedRamNs / fastRamNs : 0.0;
            TestContext.Out.WriteLine($"[C128 mem perf] paged/fast ratio: {ratio:F2}x");
            TestContext.Out.WriteLine(
                $"[C128 mem perf] verdict: a CpuMOS6502 NOP runs ~45-50 ns/instr; " +
                $"if paged RAM read >> that, the bus dominates and a page table is worth it.");

            Assert.Pass();
        }

        // Time `Iterations` reads sweeping [lo,hi], returning ns per access. The
        // accumulator defeats dead-code elimination.
        private static double TimeReads(System.Func<uint, byte> read, uint lo, uint hi)
        {
            uint span = hi - lo + 1;
            int acc = 0;
            for (int i = 0; i < Warmup; i++)
            {
                acc += read(lo + (uint)(i % span));
            }

            Stopwatch sw = Stopwatch.StartNew();
            for (int i = 0; i < Iterations; i++)
            {
                acc += read(lo + (uint)(i % span));
            }
            sw.Stop();

            if (acc == int.MinValue)
            {
                TestContext.Out.WriteLine("acc sentinel");
            }
            return sw.Elapsed.TotalMilliseconds * 1_000_000.0 / Iterations;
        }
    }
}
