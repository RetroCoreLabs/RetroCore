// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code

using System;

namespace RetroCore.Tools.PerfReport;

/// <summary>
/// Aggregated view of one <c>(cpuPackage, cpuLevel, benchmark, processor)</c>
/// bucket — the row type emitted into the Markdown / CSV report.
/// </summary>
/// <remarks>
/// One summary per unique bucket. Multi-processor histories for the same
/// benchmark become multiple rows in the report so the reader sees
/// apples-to-apples comparisons per processor model.
/// </remarks>
internal sealed class BenchmarkSummary
{
    /// <summary>NuGet package ID (e.g., <c>RetroCore.CPU.Z80</c>).</summary>
    public string CpuPackage { get; init; } = string.Empty;

    /// <summary>CPU variant / level (e.g., <c>Z80</c>, <c>NMOS6502</c>).</summary>
    public string CpuLevel { get; init; } = string.Empty;

    /// <summary>Benchmark label — disambiguates multiple benchmarks on the same CPU.</summary>
    public string Benchmark { get; init; } = string.Empty;

    /// <summary>Processor model string that groups this bucket.</summary>
    public string ProcessorId { get; init; } = string.Empty;

    /// <summary>Hostname from the latest run — shown as diagnostic context only.</summary>
    public string MachineName { get; init; } = string.Empty;

    /// <summary>Instructions / second from the most recent run.</summary>
    public double LatestIps { get; init; }

    /// <summary>Nanoseconds / instruction from the most recent run — derived from elapsed time.</summary>
    public double LatestNsPerInstr { get; init; }

    /// <summary>Median instructions / second across the last 10 matching runs (matches <c>PerfRecorder.MaximumHistorySamples</c>).</summary>
    public double MedianIps { get; init; }

    /// <summary>Total number of historical matching runs captured in the JSONL — lets the reader judge how stable the median is.</summary>
    public int SampleCount { get; init; }

    /// <summary>Number of samples actually used for the median (= <c>min(SampleCount, 10)</c>).</summary>
    public int WindowCount { get; init; }

    /// <summary>Timestamp of the most recent run.</summary>
    public DateTime LatestTimestampUtc { get; init; }

    /// <summary>Git commit of the most recent run, or empty.</summary>
    public string LatestGitCommit { get; init; } = string.Empty;
}
