//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Perf
{
    /// <summary>
    /// Head-to-head benchmark of three indirect-dispatch patterns under .NET 9
    /// Release JIT, on the EXACT shape Cpu8086 uses: a 256-entry table indexed by
    /// an "opcode" byte, each slot dispatching to a static method that takes
    /// <c>ref State</c> and mutates it.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this exists.</b> The Phase 7 perf-research doc and external sources
    /// (Box64, QEMU TCG) claim function-pointer dispatch beats managed-delegate
    /// dispatch by 5-15 %. Those numbers come from C / C++ measurements — they
    /// are NOT necessarily transferable to C#, where the JIT may already
    /// devirtualise <c>Delegate.Invoke</c> on a static-method-backed delegate
    /// to something very close to a function-pointer call.</para>
    ///
    /// <para>Before refactoring <c>DispatchTable</c> + ~40 test sites to function pointers,
    /// this benchmark proves (or disproves) the claim on the actual .NET 9 / RyuJIT
    /// combination this project ships against.</para>
    ///
    /// <para><b>Patterns measured:</b>
    /// <list type="number">
    ///   <item><b>Direct</b> — non-indirect static call, JIT-inlineable. Floor / theoretical best.</item>
    ///   <item><b>Named delegate</b> — <c>OpHandler[] table; table[opcode](ref state);</c></item>
    ///   <item><b>Function pointer</b> — an array of "delegate* managed taking ref State returning void"; table[opcode](ref state);</item>
    /// </list></para>
    ///
    /// <para><b>Workload</b> is intentionally tiny (one <c>state.Counter++</c>) so the
    /// dispatch cost dominates the handler cost — exactly the regime where a 5-15 %
    /// win is measurable. A heavier handler would amortise the dispatch cost away.</para>
    /// </remarks>
    [TestFixture]
    [Category("Performance")]
    public unsafe class DispatchPatternBenchmark
    {
        public struct State
        {
            public long Counter;
        }

        // Named delegate matches the shape DispatchTable.Primary would use.
        private delegate void OpHandler(ref State s);

        // 256 entries — matches the 8086 primary table.
        private const int TableSize = 256;

        // 200 M iterations → ~1 second windows for delegate / fp paths on
        // commodity hardware; well above the ~5 ms scheduler jitter floor.
        private const int Iterations = 200_000_000;

        // 3 measurement passes per pattern — report min (best of) so transient
        // jitter doesn't dominate. (Min is fairer than median for "what is the
        // CPU actually capable of" — the slow runs are noise.)
        private const int Passes = 3;

        // The single static handler used by all three patterns. Identical IL
        // for each — only the dispatch shape differs.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Handler(ref State s)
        {
            s.Counter++;
        }

        [Test]
        public void Compare_Direct_NamedDelegate_FunctionPointer()
        {
            // --- Setup ---
            OpHandler[] dlgTable = new OpHandler[TableSize];
            delegate*<ref State, void>[] fpTable = new delegate*<ref State, void>[TableSize];

            for (int i = 0; i < TableSize; i++)
            {
                dlgTable[i] = Handler;
                fpTable[i] = &Handler;
            }

            // Pre-built opcode stream — values 0..255 cycling. Read once per
            // iteration. We DON'T want the JIT to constant-fold the index away,
            // so the stream is a heap array.
            byte[] stream = new byte[Iterations];
            for (int i = 0; i < Iterations; i++) stream[i] = (byte)(i & 0xFF);

            State state = default;

            // --- Warmup all three paths so tiered JIT promotes them ---
            for (int i = 0; i < 1_000_000; i++)
            {
                Handler(ref state);
                dlgTable[stream[i]](ref state);
                fpTable[stream[i]](ref state);
            }

            // --- Direct call ---
            long directBestMs = long.MaxValue;
            for (int pass = 0; pass < Passes; pass++)
            {
                state.Counter = 0;
                Stopwatch sw = Stopwatch.StartNew();
                for (int i = 0; i < Iterations; i++) Handler(ref state);
                sw.Stop();
                if (sw.ElapsedMilliseconds < directBestMs) directBestMs = sw.ElapsedMilliseconds;
                TestContext.Out.WriteLine($"  direct          run {pass}: {sw.ElapsedMilliseconds} ms (counter={state.Counter})");
            }

            // --- Named delegate via array ---
            long dlgBestMs = long.MaxValue;
            for (int pass = 0; pass < Passes; pass++)
            {
                state.Counter = 0;
                Stopwatch sw = Stopwatch.StartNew();
                for (int i = 0; i < Iterations; i++) dlgTable[stream[i]](ref state);
                sw.Stop();
                if (sw.ElapsedMilliseconds < dlgBestMs) dlgBestMs = sw.ElapsedMilliseconds;
                TestContext.Out.WriteLine($"  delegate[i]()   run {pass}: {sw.ElapsedMilliseconds} ms (counter={state.Counter})");
            }

            // --- Function pointer via array ---
            long fpBestMs = long.MaxValue;
            for (int pass = 0; pass < Passes; pass++)
            {
                state.Counter = 0;
                Stopwatch sw = Stopwatch.StartNew();
                for (int i = 0; i < Iterations; i++) fpTable[stream[i]](ref state);
                sw.Stop();
                if (sw.ElapsedMilliseconds < fpBestMs) fpBestMs = sw.ElapsedMilliseconds;
                TestContext.Out.WriteLine($"  fnptr[i]()      run {pass}: {sw.ElapsedMilliseconds} ms (counter={state.Counter})");
            }

            // --- Report ---
            double directNsPerCall = directBestMs * 1_000_000.0 / Iterations;
            double dlgNsPerCall    = dlgBestMs    * 1_000_000.0 / Iterations;
            double fpNsPerCall     = fpBestMs     * 1_000_000.0 / Iterations;

            double dlgOverDirect = (double)dlgBestMs / directBestMs;
            double fpOverDirect  = (double)fpBestMs  / directBestMs;
            double fpVsDlg       = 100.0 * (dlgBestMs - fpBestMs) / dlgBestMs;

            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("===== DispatchPatternBenchmark — best-of-{0} =====", Passes);
            TestContext.Out.WriteLine($"Iterations / pass           : {Iterations:N0}");
            TestContext.Out.WriteLine($"Direct (inline)        best : {directBestMs} ms  ({directNsPerCall:F3} ns/call)");
            TestContext.Out.WriteLine($"Named delegate[i]()    best : {dlgBestMs} ms  ({dlgNsPerCall:F3} ns/call)");
            TestContext.Out.WriteLine($"Function pointer[i]()  best : {fpBestMs} ms  ({fpNsPerCall:F3} ns/call)");
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine($"Delegate vs direct          : {dlgOverDirect:F2}x slower");
            TestContext.Out.WriteLine($"Function pointer vs direct  : {fpOverDirect:F2}x slower");
            TestContext.Out.WriteLine($"Function pointer vs delegate: {(fpVsDlg >= 0 ? "win" : "loss")} = {fpVsDlg:+0.0;-0.0}%");
            TestContext.Out.WriteLine("");
            if (fpVsDlg >= 5.0)
                TestContext.Out.WriteLine($"VERDICT: Function-pointer refactor is worth doing — measured {fpVsDlg:F1}% win.");
            else if (fpVsDlg >= 0)
                TestContext.Out.WriteLine($"VERDICT: Function-pointer win ({fpVsDlg:F1}%) is below the ~5% threshold — not worth the refactor cost.");
            else
                TestContext.Out.WriteLine($"VERDICT: Function pointers are SLOWER ({-fpVsDlg:F1}%) — RyuJIT already optimises delegate.Invoke better than raw fnptrs here. DO NOT refactor.");

            // Guard against the JIT eliding the work. If counter == 0 at the end
            // of any pass, the benchmark is meaningless.
            Assert.That(state.Counter, Is.GreaterThan(0L),
                "Handler must have been called — JIT may have elided the loop.");
        }
    }
}
