// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code

using System;
using System.Globalization;

namespace RetroCore.Tools.PerfReport;

/// <summary>
/// One line read from a <c>perf-history.jsonl</c> file. Fields mirror the
/// <c>PerfResult</c> serializer in <c>RetroCore.CPU.Base.Perf</c>.
/// </summary>
/// <remarks>
/// Parsing is deliberately dependency-free — hand-written string extraction
/// over the well-known schema. This keeps the PerfReport tool a trim-friendly
/// single-file publish with no NuGet dependencies.
/// </remarks>
internal readonly record struct PerfRecord
{
    /// <summary>Capture time in UTC — used to pick "latest" and to enforce <c>--since=</c>.</summary>
    public DateTime TimestampUtc { get; init; }

    /// <summary>NuGet Package ID of the CPU under test (e.g., <c>RetroCore.CPU.Z80</c>).</summary>
    public string CpuPackage { get; init; }

    /// <summary>CPU variant / level identifier (e.g., <c>Z80</c>, <c>M68000</c>, <c>NMOS6502</c>).</summary>
    public string CpuLevel { get; init; }

    /// <summary>Benchmark name (e.g., <c>TightLoopNOP</c>, <c>MixedInstructionLoop</c>).</summary>
    public string Benchmark { get; init; }

    /// <summary>Throughput — instructions per second. The primary column in the report.</summary>
    public double InstructionsPerSecond { get; init; }

    /// <summary>Per-instruction latency — nanoseconds.</summary>
    public double NsPerInstr { get; init; }

    /// <summary>Wall-clock milliseconds for the 1M-instruction measurement window.</summary>
    public double ElapsedMs { get; init; }

    /// <summary>Git commit hash captured at run time, or empty when the run wasn't in a clean repo.</summary>
    public string GitCommit { get; init; }

    /// <summary>Hostname (diagnostic context — not used for history grouping; see <see cref="ProcessorId"/>).</summary>
    public string MachineName { get; init; }

    /// <summary>Processor model string — what PerfRecorder uses to filter history. Rows with different processors are reported in separate tables.</summary>
    public string ProcessorId { get; init; }

    /// <summary>.NET runtime version that produced the measurement.</summary>
    public string RuntimeVersion { get; init; }

    /// <summary>
    /// Parse a single JSONL line. Returns <c>null</c> when the line is not
    /// a JSON object or lacks the required throughput field.
    /// </summary>
    /// <param name="line">One line from <c>perf-history.jsonl</c>.</param>
    public static PerfRecord? ParseLine(string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        if (line[0] != '{') return null;

        string timestamp = ExtractString(line, "timestampUtc");
        string cpuPackage = ExtractString(line, "cpuPackage");
        string cpuLevel = ExtractString(line, "cpuLevel");
        string benchmark = ExtractString(line, "benchmark");
        double ips = ExtractNumber(line, "instrPerSec");
        double nsPer = ExtractNumber(line, "nsPerInstr");
        double elapsed = ExtractNumber(line, "elapsedMs");
        string gitCommit = ExtractString(line, "gitCommit");
        string machineName = ExtractString(line, "machineName");
        string processorId = ExtractString(line, "processorId");
        string runtimeVersion = ExtractString(line, "runtimeVersion");

        if (ips <= 0) return null; // Corrupt / empty row — skip.

        DateTime ts = DateTime.TryParse(timestamp, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime parsed)
            ? parsed
            : DateTime.MinValue;

        return new PerfRecord
        {
            TimestampUtc = ts,
            CpuPackage = cpuPackage,
            CpuLevel = cpuLevel,
            Benchmark = benchmark,
            InstructionsPerSecond = ips,
            NsPerInstr = nsPer,
            ElapsedMs = elapsed,
            GitCommit = gitCommit,
            MachineName = machineName,
            ProcessorId = processorId,
            RuntimeVersion = runtimeVersion,
        };
    }

    /// <summary>Pull a string value out of a single JSONL line by key. Empty string on miss — the PerfResult schema is stable so a miss is unusual.</summary>
    private static string ExtractString(string line, string key)
    {
        string quotedKey = "\"" + key + "\"";
        int idx = line.IndexOf(quotedKey, StringComparison.Ordinal);
        if (idx < 0) return string.Empty;

        int colon = line.IndexOf(':', idx);
        if (colon < 0) return string.Empty;

        int openQuote = line.IndexOf('"', colon);
        if (openQuote < 0) return string.Empty;

        int cursor = openQuote + 1;
        StringBuilder sb = new StringBuilder(64);
        while (cursor < line.Length)
        {
            char c = line[cursor];
            if (c == '\\' && cursor + 1 < line.Length)
            {
                // Inverse of PerfResult.Escape: handle \\ and \".
                char next = line[cursor + 1];
                if (next == '\\' || next == '"') sb.Append(next);
                else sb.Append(c).Append(next);
                cursor += 2;
                continue;
            }
            if (c == '"') break;
            sb.Append(c);
            cursor++;
        }
        return sb.ToString();
    }

    /// <summary>Pull a numeric value out of a single JSONL line by key. 0 on miss.</summary>
    private static double ExtractNumber(string line, string key)
    {
        string quotedKey = "\"" + key + "\"";
        int idx = line.IndexOf(quotedKey, StringComparison.Ordinal);
        if (idx < 0) return 0;

        int colon = line.IndexOf(':', idx);
        if (colon < 0) return 0;

        int start = colon + 1;
        while (start < line.Length && (line[start] == ' ' || line[start] == '\t')) start++;
        int end = start;
        while (end < line.Length)
        {
            char c = line[end];
            bool isNumChar = (c >= '0' && c <= '9') || c == '.' || c == '-' || c == '+' || c == 'e' || c == 'E';
            if (!isNumChar) break;
            end++;
        }
        if (end == start) return 0;

        string token = line.Substring(start, end - start);
        return double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : 0;
    }

    /// <summary>Local import to avoid a <c>using System.Text;</c> that would force one more allocation-watch surface.</summary>
    private sealed class StringBuilder
    {
        private readonly System.Text.StringBuilder _inner;
        public StringBuilder(int capacity) => _inner = new System.Text.StringBuilder(capacity);
        public StringBuilder Append(char c) { _inner.Append(c); return this; }
        public StringBuilder Append(string s) { _inner.Append(s); return this; }
        public StringBuilder Append(char c, char c2) { _inner.Append(c); _inner.Append(c2); return this; }
        public override string ToString() => _inner.ToString();
    }
}
