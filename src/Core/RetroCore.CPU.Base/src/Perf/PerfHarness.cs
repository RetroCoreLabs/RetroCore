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

        // The windows a measurement is made of; odd, so that there is a middle one.
        private const int WindowCount = 5;

        // Longest wall clock time a window is made longer for, in milliseconds.
        private const double LongestWindowMs = 1000.0;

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
            return RunAndRecord(cpuPackage, cpuLevel, benchmarkName, perfFolder, new ActionRunner(executeOne),
                instructionCount, warmupIterations, tolerance, gitCommit);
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
            double middle = MiddleOfWindows(ref runner, instructionCount, warmupIterations, out long wallTicks);

            PerfResult result = PerfRecorder.BuildResult(
                cpuPackage,
                cpuLevel,
                benchmarkName,
                instructionCount,
                Stopwatch.GetElapsedTime(0, wallTicks),
                gitCommit);

            PerfRecorder.Record(result, perfFolder, tolerance, out PerfOutcome outcome, out double machineLocalMedian);

            return new PerfRunOutcome(result, outcome, machineLocalMedian, middle);
        }

        /// <summary>
        /// Measures as <see cref="RunAndRecord(string, string, string, string, Action, int, int, double, string)"/>
        /// does, and writes nothing in the history: for a test that only compares the speed with a floor.
        /// </summary>
        /// <param name="executeOne">Runs one instruction.</param>
        /// <param name="instructionCount">How many to measure.</param>
        /// <param name="warmupIterations">How many to run before that.</param>
        /// <returns>What <see cref="PerfRunOutcome.MiddlePerSecond"/> gives.</returns>
        public static double MeasurePerSecond(
            Action executeOne,
            int instructionCount = DefaultInstructionCount,
            int warmupIterations = DefaultWarmupIterations)
        {
            if (executeOne == null) throw new ArgumentNullException(nameof(executeOne));
            ActionRunner runner = new ActionRunner(executeOne);
            return MiddleOfWindows(ref runner, instructionCount, warmupIterations, out _);
        }

        /// <summary>
        /// Measures one piece of work that runs many instructions by itself, such as a machine's run.
        /// </summary>
        /// <param name="work">The work. It is done more than once where the thread's time moves in coarse steps.</param>
        /// <param name="instructionCount">The instructions it runs each time.</param>
        /// <param name="wall">The wall clock time of the first time, for the history.</param>
        /// <returns>Instructions per second by the processor time of the thread, or by the wall clock where that
        /// time cannot be read.</returns>
        public static double MeasureWork(Action work, int instructionCount, out TimeSpan wall)
        {
            if (work == null) throw new ArgumentNullException(nameof(work));
            ActionRunner runner = new ActionRunner(work);
            long wallTicks = 0;
            double perSecond = MeasureWindow(ref runner, 1, ref wallTicks) * instructionCount;
            wall = Stopwatch.GetElapsedTime(0, wallTicks);
            return perSecond;
        }

        // Warms up, and gives the speed of the middle window.
        private static double MiddleOfWindows<TRunner>(ref TRunner runner, int instructionCount, int warmupIterations, out long wallTicks)
            where TRunner : struct, IPerfRunner
        {
            if (instructionCount <= 0) throw new ArgumentOutOfRangeException(nameof(instructionCount));

            // Warm-up — prime the JIT and any first-call paths so the measured window
            // measures steady-state throughput, not JIT compilation.
            for (int i = 0; i < warmupIterations; i++) runner.Step();

            // The count is shared out over the windows, so the history's wall clock figure is over the
            // same number of instructions as before.
            Span<double> speeds = stackalloc double[WindowCount];
            wallTicks = 0;
            for (int w = 0; w < WindowCount; w++)
            {
                int steps = (int)(((long)instructionCount * (w + 1) / WindowCount) - ((long)instructionCount * w / WindowCount));
                speeds[w] = MeasureWindow(ref runner, steps, ref wallTicks);
            }
            speeds.Sort();
            return speeds[WindowCount / 2];
        }

        /// <summary>
        /// Runs one window and gives its speed by the processor time of the thread, or by the wall clock
        /// where that time cannot be read.
        /// </summary>
        /// <param name="runner">What to run.</param>
        /// <param name="steps">How many steps the window has.</param>
        /// <param name="wallTicks">The window's <see cref="Stopwatch"/> ticks are added here.</param>
        /// <returns>Steps per second.</returns>
        private static double MeasureWindow<TRunner>(ref TRunner runner, int steps, ref long wallTicks)
            where TRunner : struct, IPerfRunner
        {
            if (steps == 0) return 0.0;

            bool hasThreadTime = ThreadTime.TryRead(out long threadStart);
            long wallStart = Stopwatch.GetTimestamp();
            for (int i = 0; i < steps; i++) runner.Step();
            long wall = Stopwatch.GetTimestamp() - wallStart;
            wallTicks += wall;
            double wallSpeed = steps * (double)Stopwatch.Frequency / Math.Max(wall, 1);

            if (!hasThreadTime || !ThreadTime.TryRead(out long threadEnd)) return wallSpeed;

            // Where the thread's time moves in coarse steps the same work is done again until the window is
            // long enough. A step that mostly sleeps never gets there, hence the limit on the wall clock.
            long done = steps;
            while (threadEnd - threadStart < ThreadTime.ShortestWindow
                && Stopwatch.GetElapsedTime(wallStart).TotalMilliseconds < LongestWindowMs)
            {
                for (int i = 0; i < steps; i++) runner.Step();
                done += steps;
                ThreadTime.TryRead(out threadEnd);
            }
            long used = threadEnd - threadStart;
            // Nothing counted means less than one step of the thread's clock was used, so the speed is at least
            // what one whole step gives. The wall clock is no answer here: it has the time spent asleep.
            return done * 1e9 / (used > 0 ? used : ThreadTime.SmallestStep);
        }

        // Runs a delegate as a step.
        private readonly struct ActionRunner : IPerfRunner
        {
            private readonly Action _step;

            public ActionRunner(Action step)
            {
                _step = step;
            }

            public void Step() => _step();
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
    /// <param name="Result">The whole run by the wall clock, as it stands in the history.</param>
    /// <param name="Outcome">How <paramref name="Result"/> compares with the history.</param>
    /// <param name="MachineLocalMedian">The history's median, by the wall clock.</param>
    /// <param name="MiddlePerSecond">Steps per second of the middle one of five windows, by the processor time of
    /// the thread. This is the figure to compare with a floor: other programs on the computer hardly change it.
    /// Where that time cannot be read it is by the wall clock.</param>
    public readonly record struct PerfRunOutcome(PerfResult Result, PerfOutcome Outcome, double MachineLocalMedian, double MiddlePerSecond);
}
