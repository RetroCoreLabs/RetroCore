//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace RetroCore.CPU.Base.Perf
{
    /// <summary>
    /// Appends <see cref="PerfResult"/> records to a per-package JSONL history file
    /// and classifies each new run against the <b>machine-local</b> history — i.e.,
    /// the median of the last N matching runs FROM THE SAME MACHINE in the committed
    /// history. This avoids the classic CI-vs-developer-PC problem where an absolute
    /// baseline (e.g., "50M instr/sec") works on a fast dev machine but false-fails
    /// on a slower build runner.
    ///
    /// Every CPU package's 1-million-instruction perf test (PACKAGE-STANDARD.md §7.1)
    /// emits through this recorder so that:
    /// 1. Historical perf is grep-able / diff-able (JSONL format, one run per line).
    /// 2. Regression detection is adaptive per machine — a change that slows THIS
    ///    machine by more than the tolerance (vs that machine's own prior runs) is
    ///    flagged, irrespective of how fast other machines run.
    /// 3. Cross-CPU dashboards can be produced by <c>cat */perf/perf-history.jsonl</c>.
    ///
    /// The classification is returned to the caller but <b>no Assert.Fail</b> happens
    /// here — test code decides whether to warn, log, or fail. The rationale is that
    /// perf data is inherently noisy and a hard fail on a single unlucky run creates
    /// flaky tests. The per-CPU test keeps an absolute over-1M-instr/sec floor
    /// that IS machine-agnostic (every modern PC emulates at least that fast for a
    /// simple instruction loop) as the only real gating assertion.
    /// </summary>
    public static class PerfRecorder
    {
        /// <summary>Default acceptable drop below machine-local median before the outcome reports <see cref="PerfOutcome.Regression"/> (0.10 = 10%).</summary>
        public const double DefaultRegressionTolerance = 0.10;

        /// <summary>Filename used for the append-only history (JSON-lines).</summary>
        public const string HistoryFileName = "perf-history.jsonl";

        /// <summary>Minimum number of matching historical runs required before <c>Record</c> can compute a meaningful median.</summary>
        public const int MinimumHistorySamples = 3;

        /// <summary>Maximum number of recent matching historical runs considered when computing the median.</summary>
        public const int MaximumHistorySamples = 10;

        /// <summary>
        /// Append <paramref name="result"/> to <paramref name="perfFolder"/>'s history
        /// file, then classify it against the machine-local median of the last
        /// (up to <see cref="MaximumHistorySamples"/>) matching runs.
        ///
        /// "Matching" = same <see cref="PerfResult.MachineName"/>, same
        /// <see cref="PerfResult.CpuPackage"/>, same <see cref="PerfResult.CpuLevel"/>,
        /// and same <see cref="PerfResult.BenchmarkName"/>. This keeps measurements
        /// from different hardware, different CPU variants, or different benchmarks
        /// from contaminating each other's baselines.
        /// </summary>
        /// <param name="result">Measurement to persist.</param>
        /// <param name="perfFolder">Destination folder (typically the package perf/ folder). Created if missing.</param>
        /// <param name="tolerance">Allowed throughput drop below the machine-local median (0.10 = 10%).</param>
        /// <param name="outcome">Out: outcome classification — see <see cref="PerfOutcome"/>.</param>
        /// <param name="comparisonBaseline">Out: the machine-local median used for comparison, or 0 when <see cref="PerfOutcome.InsufficientHistory"/>.</param>
        public static void Record(
            PerfResult result,
            string perfFolder,
            double tolerance,
            out PerfOutcome outcome,
            out double comparisonBaseline)
        {
            Directory.CreateDirectory(perfFolder);
            string historyPath = Path.Combine(perfFolder, HistoryFileName);

            // Compute baseline BEFORE appending so the new record itself doesn't bias the median.
            // Filtering is by ProcessorId (CPU model) rather than MachineName (hostname) —
            // same CPU gives similar throughput across machines, hostnames do not.
            comparisonBaseline = ComputeProcessorLocalMedian(
                historyPath,
                result.ProcessorId,
                result.CpuPackage,
                result.CpuLevel,
                result.BenchmarkName);

            // Append regardless of outcome — history grows on every run.
            File.AppendAllText(historyPath, result.ToJsonLine() + Environment.NewLine);

            if (comparisonBaseline <= 0)
            {
                outcome = PerfOutcome.InsufficientHistory;
                return;
            }

            double ratio = result.InstructionsPerSecond / comparisonBaseline;
            if (ratio < 1.0 - tolerance)
            {
                outcome = PerfOutcome.Regression;
            }
            else if (ratio > 1.0 + tolerance)
            {
                outcome = PerfOutcome.Improvement;
            }
            else
            {
                outcome = PerfOutcome.WithinTolerance;
            }
        }

        /// <summary>
        /// Backwards-compatible overload that discards the machine-local baseline value.
        /// Prefer the full <see cref="Record(PerfResult, string, double, out PerfOutcome, out double)"/>
        /// overload when you want to print the comparison number.
        /// </summary>
        public static void Record(PerfResult result, string perfFolder, double tolerance, out PerfOutcome outcome)
        {
            Record(result, perfFolder, tolerance, out outcome, out _);
        }

        /// <summary>
        /// Read the history file and return the median <see cref="PerfResult.InstructionsPerSecond"/>
        /// across the most recent matching runs (up to <see cref="MaximumHistorySamples"/>).
        /// "Matching" = same processor identifier + cpuPackage + cpuLevel + benchmark.
        /// Returns 0 when fewer than <see cref="MinimumHistorySamples"/> matching runs exist —
        /// callers treat 0 as "not enough history, don't classify".
        /// </summary>
        public static double ComputeProcessorLocalMedian(
            string historyPath,
            string processorId,
            string cpuPackage,
            string cpuLevel,
            string benchmarkName)
        {
            if (!File.Exists(historyPath)) return 0;

            List<double> samples = new List<double>();
            string[] lines = File.ReadAllLines(historyPath);

            // Walk backwards so we collect the most recent matches first.
            for (int i = lines.Length - 1; i >= 0 && samples.Count < MaximumHistorySamples; i--)
            {
                string line = lines[i];
                if (line.Length == 0 || line[0] != '{') continue;

                // Cheap field match — avoids System.Text.Json dependency.
                if (!LineMatches(line, "\"processorId\"", processorId)) continue;
                if (!LineMatches(line, "\"cpuPackage\"", cpuPackage)) continue;
                if (!LineMatches(line, "\"cpuLevel\"", cpuLevel)) continue;
                if (!LineMatches(line, "\"benchmark\"", benchmarkName)) continue;

                double ips = ExtractNumber(line, "\"instrPerSec\"");
                if (ips > 0) samples.Add(ips);
            }

            if (samples.Count < MinimumHistorySamples) return 0;

            samples.Sort();
            return samples[samples.Count / 2];
        }

        /// <summary>
        /// Deprecated alias retained so existing test code that called the old name keeps
        /// compiling during the processorId migration. Filters by machine name (not
        /// processor). New code must call <see cref="ComputeProcessorLocalMedian"/>.
        /// </summary>
        [Obsolete("Use ComputeProcessorLocalMedian — perf history is now filtered by processor model, not hostname. This overload exists only to avoid breaking downstream tests during the transition and will be removed.")]
        public static double ComputeMachineLocalMedian(
            string historyPath, string machineName, string cpuPackage, string cpuLevel, string benchmarkName)
        {
            if (!File.Exists(historyPath)) return 0;
            List<double> samples = new List<double>();
            string[] lines = File.ReadAllLines(historyPath);
            for (int i = lines.Length - 1; i >= 0 && samples.Count < MaximumHistorySamples; i--)
            {
                string line = lines[i];
                if (line.Length == 0 || line[0] != '{') continue;
                if (!LineMatches(line, "\"machineName\"", machineName)) continue;
                if (!LineMatches(line, "\"cpuPackage\"", cpuPackage)) continue;
                if (!LineMatches(line, "\"cpuLevel\"", cpuLevel)) continue;
                if (!LineMatches(line, "\"benchmark\"", benchmarkName)) continue;
                double ips = ExtractNumber(line, "\"instrPerSec\"");
                if (ips > 0) samples.Add(ips);
            }
            if (samples.Count < MinimumHistorySamples) return 0;
            samples.Sort();
            return samples[samples.Count / 2];
        }

        /// <summary>
        /// Build a <see cref="PerfResult"/> from raw measurements and environment info.
        /// Factored out so concrete perf tests don't have to know about
        /// <see cref="Environment"/> / <see cref="Stopwatch"/> plumbing.
        /// </summary>
        public static PerfResult BuildResult(
            string cpuPackage,
            string cpuLevel,
            string benchmarkName,
            int instructionCount,
            TimeSpan elapsed,
            string gitCommit = "")
        {
            double elapsedMs = elapsed.TotalMilliseconds;
            double instrPerSec = instructionCount / elapsed.TotalSeconds;
            double nsPerInstr = elapsedMs * 1_000_000.0 / instructionCount;

            return new PerfResult
            {
                CpuPackage = cpuPackage,
                CpuLevel = cpuLevel,
                BenchmarkName = benchmarkName,
                InstructionCount = instructionCount,
                ElapsedMilliseconds = elapsedMs,
                InstructionsPerSecond = instrPerSec,
                NanosecondsPerInstruction = nsPerInstr,
                TimestampUtc = DateTime.UtcNow,
                GitCommit = gitCommit,
                MachineName = Environment.MachineName,
                ProcessorId = ProcessorInfo.GetIdentifier(),
                RuntimeVersion = Environment.Version.ToString(),
            };
        }

        /// <summary>
        /// Resolve the conventional <c>perf/</c> folder next to a CPU package's source.
        /// Tests typically call this with <c>TestContext.CurrentContext.TestDirectory</c>
        /// or a package-root path resolved from <c>[AssemblyMetadata]</c>.
        /// </summary>
        public static string ResolvePerfFolder(string packageRoot)
        {
            return Path.Combine(packageRoot, "perf");
        }

        // ── Cheap field-matching helpers (no System.Text.Json dependency) ──

        private static bool LineMatches(string line, string keyWithQuotes, string expectedValue)
        {
            int idx = line.IndexOf(keyWithQuotes, StringComparison.Ordinal);
            if (idx < 0) return false;
            int colon = line.IndexOf(':', idx);
            if (colon < 0) return false;
            int openQuote = line.IndexOf('"', colon);
            if (openQuote < 0) return false;
            int closeQuote = line.IndexOf('"', openQuote + 1);
            if (closeQuote < 0) return false;
            int len = closeQuote - openQuote - 1;
            if (len != expectedValue.Length) return false;
            return string.CompareOrdinal(line, openQuote + 1, expectedValue, 0, len) == 0;
        }

        private static double ExtractNumber(string line, string keyWithQuotes)
        {
            int idx = line.IndexOf(keyWithQuotes, StringComparison.Ordinal);
            if (idx < 0) return 0;
            int colon = line.IndexOf(':', idx);
            if (colon < 0) return 0;
            int start = colon + 1;
            while (start < line.Length && (line[start] == ' ' || line[start] == '\t')) start++;
            int end = start;
            while (end < line.Length && (char.IsDigit(line[end]) || line[end] == '.' || line[end] == '-' || line[end] == '+' || line[end] == 'e' || line[end] == 'E')) end++;
            if (end == start) return 0;
            string token = line.Substring(start, end - start);
            return double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : 0;
        }
    }

    /// <summary>Outcome of the machine-local history comparison performed by <c>PerfRecorder.Record</c>.</summary>
    public enum PerfOutcome
    {
        /// <summary>Fewer than <see cref="PerfRecorder.MinimumHistorySamples"/> matching runs exist yet — comparison skipped.</summary>
        InsufficientHistory,

        /// <summary>Throughput within the tolerance band around this machine's recent median.</summary>
        WithinTolerance,

        /// <summary>Throughput dropped below the tolerance band vs this machine's median — investigate before committing.</summary>
        Regression,

        /// <summary>Throughput exceeded the tolerance band above this machine's median — likely a real improvement.</summary>
        Improvement,
    }

    /// <summary>
    /// Backwards-compatibility alias kept so downstream packages that were built against
    /// the earlier absolute-baseline design don't have to recompile in lockstep.
    /// Prefer <see cref="PerfOutcome"/> in new code.
    /// </summary>
    [Obsolete("Use PerfOutcome. BaselineOutcome was the earlier absolute-baseline design and is retained only for source compatibility during the refactor.")]
    public enum BaselineOutcome
    {
        /// <summary>Alias of <see cref="PerfOutcome.InsufficientHistory"/>.</summary>
        NoBaseline = PerfOutcome.InsufficientHistory,
        /// <summary>Alias of <see cref="PerfOutcome.WithinTolerance"/>.</summary>
        WithinTolerance = PerfOutcome.WithinTolerance,
        /// <summary>Alias of <see cref="PerfOutcome.Regression"/>.</summary>
        Regression = PerfOutcome.Regression,
        /// <summary>Alias of <see cref="PerfOutcome.Improvement"/>.</summary>
        Improvement = PerfOutcome.Improvement,
    }
}
