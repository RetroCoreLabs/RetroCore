//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Debugger.Symbols.Readers.Vice;

namespace RetroCore.Tools.DapSmokeRunner
{
    /// <summary>
    /// Operational counterpart to the unit-test
    /// <c>ZeroAllocationSmokeTests</c>: a runnable scenario that exercises
    /// the symbol-provider hot path (Bucket-1 in the design's §5.13)
    /// against a real <see cref="ViceLabelProvider"/> built from an
    /// in-memory fixture. Reports per-call ns + total bytes allocated +
    /// PASS/FAIL on the same budget the unit test enforces.
    /// </summary>
    /// <remarks>
    /// <para>Invoked via <c>dapsmoke --symbols-perf</c>. Independent of
    /// the DAP-transport scenarios — runs without any session / socket.
    /// Useful as a quick before/after gate when changing
    /// <c>FrozenSymbolTable</c> internals.</para>
    /// <para>The BenchmarkDotNet job at
    /// <c>src/Debugger/RetroCore.Debugger.Symbols/benchmarks/</c>
    /// gives precise numbers (ns / op + memory); this scenario is the
    /// always-on coarse gate.</para>
    /// </remarks>
    public static class SymbolsPerf
    {
        /// <summary>Number of lookups per pass. Big enough that any per-call leak shows up easily.</summary>
        public const int Iterations = 1_000_000;

        /// <summary>Allocation budget across <see cref="Iterations"/> lookups (per resolver). Matches the unit-test threshold.</summary>
        public const long ByteBudget = 1_000_000;

        /// <summary>Run the scenario. Returns 0 on PASS, 1 on FAIL (budget exceeded).</summary>
        public static int Run()
        {
            Console.WriteLine("DapSmokeRunner — --symbols-perf");
            Console.WriteLine(new string('-', 60));

            ISymbolProvider sp = BuildProvider();
            Console.WriteLine($"Provider: {sp.Name}  ({sp.EnumerateSymbols().Count} symbols)");

            // Each pass returns ms + allocated bytes.
            (double msAddr, long bytesAddr) = MeasureTryResolveAddressName(sp);
            (double msSrc, long bytesSrc) = MeasureTryGetSourceLine(sp);
            (double msTracer, long bytesTracer) = MeasureTracerCombined(sp);

            Console.WriteLine();
            Console.WriteLine($"  {"Lookup",-28}  {"ms",10}  {"ns/call",10}  {"bytes",12}  {"budget",10}  result");
            Console.WriteLine(new string('-', 90));
            bool pass = true;
            pass &= Report("TryResolveAddressName", msAddr, bytesAddr);
            pass &= Report("TryGetSourceLine",      msSrc,  bytesSrc);
            pass &= Report("Tracer (combined)",     msTracer, bytesTracer);

            Console.WriteLine();
            Console.WriteLine(pass ? "PASS — hot-path allocation budget satisfied." : "FAIL — hot-path leaked.");
            return pass ? 0 : 1;
        }

        private static bool Report(string label, double ms, long bytes)
        {
            double nsPerCall = ms * 1_000_000.0 / Iterations;
            bool ok = bytes < ByteBudget;
            string verdict = ok ? "PASS" : "FAIL";
            Console.WriteLine($"  {label,-28}  {ms,10:F2}  {nsPerCall,10:F1}  {bytes,12:N0}  {ByteBudget,10:N0}  {verdict}");
            return ok;
        }

        private static ISymbolProvider BuildProvider()
        {
            // Real VICE label content — 1000 entries to exercise the
            // binary-search depth meaningfully.
            System.Text.StringBuilder content = new System.Text.StringBuilder();
            for (int i = 0; i < 1000; i++)
            {
                content.Append("func_");
                content.Append(i);
                content.Append(" = $");
                content.AppendFormat("{0:X4}", 0x1000 + i * 0x10);
                content.Append('\n');
            }
            return ViceLabelProvider.LoadFromString(content.ToString(), "perf-fixture.lbl");
        }

        private static (double ms, long bytes) MeasureTryResolveAddressName(ISymbolProvider sp)
        {
            // Warm-up
            for (int i = 0; i < 1000; i++)
            {
                uint pc = 0x1000u + (uint)(i % 1000) * 0x10u + 4u;
                sp.TryResolveAddressName(pc, out _, out _);
            }
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            long before = GC.GetTotalAllocatedBytes(precise: true);
            Stopwatch sw = Stopwatch.StartNew();
            ulong sink = 0;
            for (int i = 0; i < Iterations; i++)
            {
                uint pc = 0x1000u + (uint)(i % 1000) * 0x10u + 4u;
                if (sp.TryResolveAddressName(pc, out ReadOnlySpan<char> name, out uint baseAddr))
                {
                    sink += (ulong)name.Length + baseAddr;
                }
            }
            sw.Stop();
            long bytes = GC.GetTotalAllocatedBytes(precise: true) - before;
            if (sink == 0) throw new InvalidOperationException("loop optimised away");
            return (sw.Elapsed.TotalMilliseconds, bytes);
        }

        private static (double ms, long bytes) MeasureTryGetSourceLine(ISymbolProvider sp)
        {
            for (int i = 0; i < 1000; i++)
            {
                uint pc = 0x1000u + (uint)(i % 1000) * 0x10u + 4u;
                sp.TryGetSourceLine(pc, out _, out _);
            }
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            long before = GC.GetTotalAllocatedBytes(precise: true);
            Stopwatch sw = Stopwatch.StartNew();
            ulong sink = 0;
            for (int i = 0; i < Iterations; i++)
            {
                uint pc = 0x1000u + (uint)(i % 1000) * 0x10u + 4u;
                if (sp.TryGetSourceLine(pc, out ReadOnlySpan<char> path, out int line))
                {
                    sink += (ulong)path.Length + (ulong)line;
                }
            }
            sw.Stop();
            long bytes = GC.GetTotalAllocatedBytes(precise: true) - before;
            // VICE has no source info — sink will be 0. That's expected;
            // the cost being measured is the resolver returning false
            // quickly, which is its own important benchmark.
            _ = sink;
            return (sw.Elapsed.TotalMilliseconds, bytes);
        }

        private static (double ms, long bytes) MeasureTracerCombined(ISymbolProvider sp)
        {
            // Tracer pattern — both lookups + an arithmetic sink to
            // represent the actual per-instruction tracer-line work.
            for (int i = 0; i < 1000; i++)
            {
                uint pc = 0x1000u + (uint)(i % 1000) * 0x10u + 4u;
                sp.TryResolveAddressName(pc, out _, out _);
                sp.TryGetSourceLine(pc, out _, out _);
            }
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            long before = GC.GetTotalAllocatedBytes(precise: true);
            Stopwatch sw = Stopwatch.StartNew();
            int sink = 0;
            for (int i = 0; i < Iterations; i++)
            {
                uint pc = 0x1000u + (uint)(i % 1000) * 0x10u + 4u;
                if (sp.TryResolveAddressName(pc, out ReadOnlySpan<char> name, out uint baseAddr))
                    sink += name.Length + (int)(pc - baseAddr);
                if (sp.TryGetSourceLine(pc, out ReadOnlySpan<char> path, out int line))
                    sink += path.Length + line;
            }
            sw.Stop();
            long bytes = GC.GetTotalAllocatedBytes(precise: true) - before;
            _ = sink;
            return (sw.Elapsed.TotalMilliseconds, bytes);
        }
    }
}
