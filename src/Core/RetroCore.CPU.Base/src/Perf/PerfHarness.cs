//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;

namespace RetroCore.CPU.Base.Perf
{
    /// <summary>
    /// Convenience wrapper used by every CPU package's 1-million-instruction perf test
    /// (PACKAGE-STANDARD.md §7.1). Provides warm-up, measurement, result construction,
    /// history append, and baseline comparison in a single call so individual CPU tests
    /// don't each reinvent the plumbing.
    /// </summary>
    public static class PerfHarness
    {
        /// <summary>Default number of instructions measured by <see cref="RunAndRecord"/> unless a caller overrides it.</summary>
        public const int DefaultInstructionCount = 1_000_000;

        /// <summary>Default warm-up iterations run before the measured window starts.</summary>
        public const int DefaultWarmupIterations = 10_000;

        /// <summary>
        /// Run <paramref name="instructionCount"/> iterations of <paramref name="executeOne"/>
        /// after a warm-up pass, record the result via <see cref="PerfRecorder"/>, and
        /// return the outcome. The caller supplies <paramref name="executeOne"/> as a
        /// simple <see cref="Action"/> — typically a lambda calling cpu.ExecuteOne(). Because
        /// the action closes over a <c>ref</c>-free CPU reference, JIT can inline through
        /// it in Release builds; measurement overhead is negligible at instruction rates
        /// where this test runs.
        /// </summary>
        public static PerfRunOutcome RunAndRecord(
            string cpuPackage,
            string cpuLevel,
            string benchmarkName,
            string perfFolder,
            Action executeOne,
            int instructionCount = DefaultInstructionCount,
            int warmupIterations = DefaultWarmupIterations,
            double tolerance = PerfRecorder.DefaultRegressionTolerance,
            string gitCommit = "")
        {
            if (executeOne == null) throw new ArgumentNullException(nameof(executeOne));
            if (instructionCount <= 0) throw new ArgumentOutOfRangeException(nameof(instructionCount));

            // Warm-up — prime the JIT and any first-call paths so the measured window
            // measures steady-state throughput, not JIT compilation.
            for (int i = 0; i < warmupIterations; i++) executeOne();

            // Measured window.
            Stopwatch sw = Stopwatch.StartNew();
            for (int i = 0; i < instructionCount; i++) executeOne();
            sw.Stop();

            PerfResult result = PerfRecorder.BuildResult(
                cpuPackage,
                cpuLevel,
                benchmarkName,
                instructionCount,
                sw.Elapsed,
                gitCommit);

            PerfRecorder.Record(result, perfFolder, tolerance, out PerfOutcome outcome, out double machineLocalMedian);

            return new PerfRunOutcome(result, outcome, machineLocalMedian);
        }

        /// <summary>
        /// Zero-allocation, delegate-free variant of <see cref="RunAndRecord(string, string, string, string, Action, int, int, double, string)"/>.
        /// The caller supplies a <see langword="struct"/> implementing <see cref="IPerfRunner"/>; because the
        /// generic parameter is constrained to <see langword="struct"/>, the JIT specialises this method per
        /// runner type and the <see cref="IPerfRunner.Step"/> call site becomes a direct (non-virtual) call —
        /// eliminating the indirect-through-delegate cost that <see cref="Action"/> imposes on every iteration.
        /// Use this overload whenever inner CPU-dispatch microbenchmarks need a noise floor below ±5%.
        /// </summary>
        public static PerfRunOutcome RunAndRecord<TRunner>(
            string cpuPackage,
            string cpuLevel,
            string benchmarkName,
            string perfFolder,
            TRunner runner,
            int instructionCount = DefaultInstructionCount,
            int warmupIterations = DefaultWarmupIterations,
            double tolerance = PerfRecorder.DefaultRegressionTolerance,
            string gitCommit = "")
            where TRunner : struct, IPerfRunner
        {
            if (instructionCount <= 0) throw new ArgumentOutOfRangeException(nameof(instructionCount));

            // Warm-up — prime the JIT and any first-call paths so the measured window
            // measures steady-state throughput, not JIT compilation.
            for (int i = 0; i < warmupIterations; i++) runner.Step();

            // Measured window. Direct call through the struct generic — no delegate.
            Stopwatch sw = Stopwatch.StartNew();
            for (int i = 0; i < instructionCount; i++) runner.Step();
            sw.Stop();

            PerfResult result = PerfRecorder.BuildResult(
                cpuPackage,
                cpuLevel,
                benchmarkName,
                instructionCount,
                sw.Elapsed,
                gitCommit);

            PerfRecorder.Record(result, perfFolder, tolerance, out PerfOutcome outcome, out double machineLocalMedian);

            return new PerfRunOutcome(result, outcome, machineLocalMedian);
        }
    }

    /// <summary>
    /// Per-iteration step contract for the generic <see cref="PerfHarness.RunAndRecord{TRunner}"/> overload.
    /// Implement on a <see langword="struct"/> so the JIT specialises the harness loop and the
    /// <see cref="Step"/> call site is a direct (non-virtual) call rather than a delegate invocation.
    /// </summary>
    public interface IPerfRunner
    {
        /// <summary>Execute exactly one unit of work — for CPU benchmarks, exactly one instruction.</summary>
        void Step();
    }

    /// <summary>
    /// Bundled return value from <see cref="PerfHarness.RunAndRecord"/>: the measurement,
    /// the machine-local history comparison outcome, and the median that was used for the
    /// comparison (0 when <see cref="PerfOutcome.InsufficientHistory"/>).
    /// </summary>
    public readonly record struct PerfRunOutcome(PerfResult Result, PerfOutcome Outcome, double MachineLocalMedian);
}
