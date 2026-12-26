//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.Base.Perf
{
    /// <summary>
    /// Single performance measurement record. Emitted by every CPU's 1-million-instruction
    /// perf test (PACKAGE-STANDARD.md §7.1) and appended to the package perf/perf-history.jsonl file.
    /// One line per run so git diffs are trivially readable and grep-friendly.
    /// </summary>
    /// <remarks>
    /// Use <c>record struct</c> so that instances don't allocate on the GC heap when
    /// passed between the test and the recorder. Fields are immutable after construction —
    /// perf results are a snapshot of one measurement.
    /// </remarks>
    public readonly record struct PerfResult
    {
        /// <summary>NuGet Package ID of the CPU under test (e.g., <c>RetroCore.CPU.PowerPC</c>).</summary>
        public string CpuPackage { get; init; }

        /// <summary>CPU variant / level identifier (e.g., <c>G3_750</c>, <c>M68020</c>, <c>Intel8080</c>).</summary>
        public string CpuLevel { get; init; }

        /// <summary>Name of the benchmark program (e.g., <c>TightLoopAddiBranch</c>).</summary>
        public string BenchmarkName { get; init; }

        /// <summary>Number of instructions executed during the measured window (typically 1,000,000).</summary>
        public int InstructionCount { get; init; }

        /// <summary>Wall-clock milliseconds for the measured window.</summary>
        public double ElapsedMilliseconds { get; init; }

        /// <summary>Throughput: instructions per second.</summary>
        public double InstructionsPerSecond { get; init; }

        /// <summary>Per-instruction latency in nanoseconds.</summary>
        public double NanosecondsPerInstruction { get; init; }

        /// <summary>Capture time in UTC.</summary>
        public DateTime TimestampUtc { get; init; }

        /// <summary>Git commit hash this result corresponds to, or empty when the run isn't in a clean repo.</summary>
        public string GitCommit { get; init; }

        /// <summary><see cref="Environment.MachineName"/> retained as diagnostic context (hostname). NOT used for history filtering — see <see cref="ProcessorId"/>.</summary>
        public string MachineName { get; init; }

        /// <summary>
        /// Processor-model identifier (e.g., <c>Intel(R) Core(TM) i7-12700 CPU @ 2.10GHz</c>,
        /// <c>AMD Ryzen 9 5900X 12-Core Processor</c>, <c>Apple M2</c>). This — not
        /// <see cref="MachineName"/> — is what <see cref="PerfRecorder"/> uses to filter
        /// perf history, because hostnames change (laptop rename, CI VM reimage) while
        /// the CPU model that determines throughput does not.
        /// </summary>
        public string ProcessorId { get; init; }

        /// <summary><see cref="Environment.Version"/> — the .NET runtime that produced this number.</summary>
        public string RuntimeVersion { get; init; }

        /// <summary>
        /// Serialise as a single JSON line (JSONL format). Uses manual formatting to stay
        /// dependency-free (no System.Text.Json) and to guarantee the output is stable
        /// regardless of locale.
        /// </summary>
        public string ToJsonLine()
        {
            return "{"
                + $"\"timestampUtc\":\"{TimestampUtc:o}\","
                + $"\"cpuPackage\":\"{Escape(CpuPackage)}\","
                + $"\"cpuLevel\":\"{Escape(CpuLevel)}\","
                + $"\"benchmark\":\"{Escape(BenchmarkName)}\","
                + $"\"instructionCount\":{InstructionCount.ToString(System.Globalization.CultureInfo.InvariantCulture)},"
                + $"\"elapsedMs\":{ElapsedMilliseconds.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)},"
                + $"\"instrPerSec\":{InstructionsPerSecond.ToString("F0", System.Globalization.CultureInfo.InvariantCulture)},"
                + $"\"nsPerInstr\":{NanosecondsPerInstruction.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)},"
                + $"\"gitCommit\":\"{Escape(GitCommit)}\","
                + $"\"machineName\":\"{Escape(MachineName)}\","
                + $"\"processorId\":\"{Escape(ProcessorId)}\","
                + $"\"runtimeVersion\":\"{Escape(RuntimeVersion)}\""
                + "}";
        }

        private static string Escape(string? value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            // Minimal JSON string escape — these fields never contain control chars
            // in practice, but quote the common cases.
            return value.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }
}
