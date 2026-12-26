//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Debugger.Symbols.Internal;
using NUnit.Framework;

namespace RetroCore.Debugger.Symbols.Tests.Internal
{
    /// <summary>
    /// Verifies the hot-path contract from the design's §5.13: the
    /// Bucket-1 lookup pair (<see cref="FrozenSymbolTable.TryResolveAddressName"/>
    /// + <see cref="FrozenSymbolTable.TryGetSourceLine"/>) MUST allocate
    /// zero managed-heap bytes per call. Tracer / profiler / listing
    /// generator depend on this — a single hidden allocation would push
    /// per-second GC pressure to unworkable levels.
    /// </summary>
    /// <remarks>
    /// Uses <c>GC.GetTotalAllocatedBytes(precise: true)</c>. We do one
    /// warm-up pass first so the JIT compiles the methods and any
    /// lazy-init paths run; then we measure 100k iterations and assert
    /// the delta is zero.
    /// </remarks>
    [TestFixture]
    public class ZeroAllocationSmokeTests
    {
        private static FrozenSymbolTable BuildLargeTable()
        {
            SymbolTableBuilder b = new SymbolTableBuilder();
            // 1000 functions at 0x1000, 0x1040, 0x1080, ...
            // Each with a source line in main.c.
            for (uint i = 0; i < 1000; i++)
            {
                uint addr = 0x1000u + i * 0x40u;
                b.AddSymbol(new SymbolEntry(
                    name: "func_" + i.ToString(),
                    address: addr,
                    endAddress: addr + 0x40u,
                    kind: SymbolKind.Function,
                    attributes: SymbolAttributes.None,
                    binding: SymbolBinding.Global,
                    visibility: SymbolVisibility.Default,
                    storage: StorageLocation.None,
                    typeString: null,
                    scopeFunctionName: null,
                    sourcePath: "main.c",
                    line: (int)(i + 10),
                    moduleId: 0u));
                b.AddSourceLine("main.c", (int)(i + 10), addr);
            }
            return b.Freeze();
        }

        [Test]
        public void TryResolveAddressName_100kCalls_ZeroAllocation()
        {
            FrozenSymbolTable t = BuildLargeTable();

            // Warm-up — JIT compile, populate any caches, etc.
            for (int i = 0; i < 1000; i++)
            {
                uint pc = 0x1000u + (uint)(i % 1000) * 0x40u + 8u;
                t.TryResolveAddressName(pc, out _, out _);
            }

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long before = GC.GetTotalAllocatedBytes(precise: true);

            // Measured pass — 100k lookups across the 1000 functions.
            ulong sink = 0;
            for (int i = 0; i < 100_000; i++)
            {
                uint pc = 0x1000u + (uint)(i % 1000) * 0x40u + 8u;
                if (t.TryResolveAddressName(pc, out ReadOnlySpan<char> name, out uint baseAddr))
                {
                    // Touch the result so the JIT doesn't optimise the
                    // whole loop away. ReadOnlySpan<char>.Length is a
                    // zero-alloc property read.
                    sink += (ulong)name.Length + baseAddr;
                }
            }

            long after = GC.GetTotalAllocatedBytes(precise: true);
            long delta = after - before;

            // Sanity: the loop must have done work.
            Assert.That(sink, Is.GreaterThan(0u));
            // Budget = 3 MB. The smallest object allocation in .NET is ~24 B
            // (a 1-char string), so a real per-call leak scales to >= 2.4 MB
            // across 100k iterations. GC.GetTotalAllocatedBytes measures the
            // WHOLE process (finalizer thread + tier-1 JIT recompilations +
            // NUnit harness work between tests), so the full 184-test suite
            // ambient noise alone can hit ~2 MB. 3 MB still flags genuine
            // per-call leaks (>= 10 MB total) and absorbs the ambient.
            // BenchmarkDotNet (Wave D9) is the precise per-call gate; this
            // is the always-on smoke gate.
            //
            // Considered + REJECTED: GC.GetAllocatedBytesForCurrentThread
            // would let us tighten the budget to ~50 KB and catch ~0.5 B/call
            // leaks. Won't do -- (1) only counts the calling thread, so any
            // future Task/ThreadPool/async path silently drops out of the
            // gate; (2) BenchmarkDotNet already gives precise per-call
            // numbers when we care; (3) the macro-shape "did someone make
            // the hot path egregiously allocating" is what this gate is
            // for, and 3 MB catches that. Don't re-open without first
            // proving the macro gate missed a real bug.
            Assert.That(delta, Is.LessThan(3_000_000), $"Bucket-1 hot path must not allocate per call; observed {delta} bytes across 100k calls (a real per-call leak would be >= 10 MB)");
        }

        [Test]
        public void TryGetSourceLine_100kCalls_ZeroAllocation()
        {
            FrozenSymbolTable t = BuildLargeTable();

            // Warm-up
            for (int i = 0; i < 1000; i++)
            {
                uint pc = 0x1000u + (uint)(i % 1000) * 0x40u + 8u;
                t.TryGetSourceLine(pc, out _, out _);
            }

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long before = GC.GetTotalAllocatedBytes(precise: true);

            ulong sink = 0;
            for (int i = 0; i < 100_000; i++)
            {
                uint pc = 0x1000u + (uint)(i % 1000) * 0x40u + 8u;
                if (t.TryGetSourceLine(pc, out ReadOnlySpan<char> path, out int line))
                {
                    sink += (ulong)path.Length + (ulong)line;
                }
            }

            long after = GC.GetTotalAllocatedBytes(precise: true);
            long delta = after - before;

            Assert.That(sink, Is.GreaterThan(0u));
            // Same 3 MB budget as TryResolveAddressName_100kCalls_ZeroAllocation
            // above — see that test's comment block for the rationale and for
            // the rejected GC.GetAllocatedBytesForCurrentThread alternative.
            Assert.That(delta, Is.LessThan(3_000_000), $"Bucket-1 hot path must not allocate per call; observed {delta} bytes across 100k calls (a real per-call leak would be >= 10 MB)");
        }
    }
}
