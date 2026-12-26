// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace RetroCore.Tools.PerfReport;

/// <summary>
/// Aggregates the <c>perf-history.jsonl</c> files of every package under
/// <c>src</c> (<c>src/CPU/RetroCore.CPU.*/perf/</c> and the chip and machine
/// packages that keep one) and emits a repo-wide performance dashboard.
/// </summary>
/// <remarks>
/// <para><b>Usage</b>:</para>
/// <code>
/// dotnet run --project src\tools\PerfReport
/// dotnet run --project src\tools\PerfReport -- --format=markdown --output=perf-report.md
/// dotnet run --project src\tools\PerfReport -- --format=csv --processor="Intel(R) Core(TM) i7-12700"
/// dotnet run --project src\tools\PerfReport -- --since=2026-04-01
/// </code>
///
/// <para><b>Output shape</b>: Markdown table by default, CSV on request.
/// Rows are (CPU package + benchmark) pairs. Columns are latest throughput,
/// processor-local median (of last 10 matching runs), ns/instruction, and
/// sample count.</para>
///
/// <para>The tool is deliberately zero-dependency — parses JSONL line by
/// line without <c>System.Text.Json</c> so it can be run from a trimmed
/// publish or a CI container with no extra packages.</para>
/// </remarks>
internal static class Program
{
    /// <summary>Entry point — parses CLI args, gathers history, emits report.</summary>
    private static int Main(string[] args)
    {
        ReportOptions options = ReportOptions.Parse(args);
        if (options.ShowHelp)
        {
            PrintUsage();
            return 0;
        }

        // The src folder to read: the one in the repository named with --repo-root, else the
        // src folder of the repository this program was built in (found by RepoFolders from the
        // program's own folder, so the working folder does not matter).
        string srcRoot;
        if (options.RepoRoot != null)
        {
            srcRoot = Path.Combine(options.RepoRoot, "src");
            if (!Directory.Exists(srcRoot))
            {
                Console.Error.WriteLine($"perfreport: repo root '{options.RepoRoot}' has no src\\ folder.");
                return 1;
            }
        }
        else
        {
            try
            {
                srcRoot = RetroCore.Testing.RepoFolders.Src;
            }
            catch (DirectoryNotFoundException notFound)
            {
                Console.Error.WriteLine("perfreport: " + notFound.Message);
                Console.Error.WriteLine("           Name the repository with --repo-root=PATH.");
                return 1;
            }
        }

        List<PerfRecord> records = LoadAllRecords(srcRoot);
        if (records.Count == 0)
        {
            Console.Error.WriteLine($"perfreport: no perf-history.jsonl files found under {srcRoot}.");
            Console.Error.WriteLine("           Run the perf tests first:  dotnet test --filter Category=Performance");
            return 1;
        }

        records = FilterRecords(records, options);

        List<BenchmarkSummary> summaries = Aggregate(records);

        string report = options.Format == ReportFormat.Csv
            ? RenderCsv(summaries, records, options)
            : RenderMarkdown(summaries, records, options);

        if (!string.IsNullOrEmpty(options.OutputPath))
        {
            File.WriteAllText(options.OutputPath!, report);
            Console.Error.WriteLine($"perfreport: wrote {summaries.Count} rows to {options.OutputPath}");
        }
        else
        {
            Console.Write(report);
        }

        return 0;
    }

    // ── JSONL loading ───────────────────────────────────────────────────

    /// <summary>
    /// Walk every <c>perf-history.jsonl</c> under <paramref name="srcRoot"/>
    /// (each package keeps its own in its <c>perf</c> folder, whichever group
    /// folder the package sits in) and parse each line into a
    /// <see cref="PerfRecord"/>.
    /// </summary>
    private static List<PerfRecord> LoadAllRecords(string srcRoot)
    {
        List<PerfRecord> records = new List<PerfRecord>();
        List<string> historyFiles = FindHistoryFiles(srcRoot);
        for (int i = 0; i < historyFiles.Count; i++)
        {
            string path = historyFiles[i];
            string[] lines = File.ReadAllLines(path);
            for (int j = 0; j < lines.Length; j++)
            {
                PerfRecord? record = PerfRecord.ParseLine(lines[j]);
                if (record != null) records.Add(record.Value);
            }
        }
        return records;
    }

    /// <summary>
    /// Every <c>perf-history.jsonl</c> under a folder, at any depth. Build output
    /// (<c>bin</c>, <c>obj</c>) and folders whose name starts with a dot are not
    /// entered: they hold no history and are large.
    /// </summary>
    /// <param name="root">The folder to search.</param>
    /// <returns>The full paths found, sorted.</returns>
    private static List<string> FindHistoryFiles(string root)
    {
        List<string> found = new List<string>();
        Stack<string> pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            string folder = pending.Pop();
            string history = Path.Combine(folder, "perf-history.jsonl");
            if (File.Exists(history)) found.Add(history);

            string[] children = Directory.GetDirectories(folder);
            for (int i = 0; i < children.Length; i++)
            {
                string name = Path.GetFileName(children[i]);
                if (name.Length == 0 || name[0] == '.') continue;
                if (string.Equals(name, "bin", StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(name, "obj", StringComparison.OrdinalIgnoreCase)) continue;
                pending.Push(children[i]);
            }
        }
        found.Sort(StringComparer.OrdinalIgnoreCase);
        return found;
    }

    // ── Filtering ────────────────────────────────────────────────────────

    /// <summary>Filter by processor, since-date, and CPU-package substring.</summary>
    private static List<PerfRecord> FilterRecords(List<PerfRecord> records, ReportOptions options)
    {
        if (options.ProcessorFilter == null && options.SinceUtc == null && options.CpuFilter == null)
            return records;

        List<PerfRecord> filtered = new List<PerfRecord>(records.Count);
        for (int i = 0; i < records.Count; i++)
        {
            PerfRecord r = records[i];
            if (options.ProcessorFilter != null &&
                r.ProcessorId.IndexOf(options.ProcessorFilter, StringComparison.OrdinalIgnoreCase) < 0)
                continue;
            if (options.SinceUtc != null && r.TimestampUtc < options.SinceUtc.Value)
                continue;
            if (options.CpuFilter != null &&
                r.CpuPackage.IndexOf(options.CpuFilter, StringComparison.OrdinalIgnoreCase) < 0)
                continue;
            filtered.Add(r);
        }
        return filtered;
    }

    // ── Aggregation ──────────────────────────────────────────────────────

    /// <summary>
    /// Group records by (cpuPackage, cpuLevel, benchmark, processorId) and
    /// compute latest throughput, median of last 10 matching runs, and
    /// sample count. Multi-processor histories are kept separate so a
    /// developer laptop doesn't get lumped in with the CI VM.
    /// </summary>
    private static List<BenchmarkSummary> Aggregate(List<PerfRecord> records)
    {
        Dictionary<string, List<PerfRecord>> buckets = new Dictionary<string, List<PerfRecord>>();
        for (int i = 0; i < records.Count; i++)
        {
            PerfRecord r = records[i];
            string key = $"{r.CpuPackage}|{r.CpuLevel}|{r.Benchmark}|{r.ProcessorId}";
            if (!buckets.TryGetValue(key, out List<PerfRecord>? list))
            {
                list = new List<PerfRecord>();
                buckets[key] = list;
            }
            list.Add(r);
        }

        List<BenchmarkSummary> summaries = new List<BenchmarkSummary>(buckets.Count);
        foreach (KeyValuePair<string, List<PerfRecord>> kv in buckets)
        {
            List<PerfRecord> runs = kv.Value;
            // Sort by timestamp so "latest" is always at the end.
            runs.Sort((a, b) => a.TimestampUtc.CompareTo(b.TimestampUtc));

            PerfRecord latest = runs[runs.Count - 1];

            // Median across the last 10 matching samples — matches PerfRecorder's window.
            int windowStart = Math.Max(0, runs.Count - 10);
            int windowCount = runs.Count - windowStart;
            double[] windowIps = new double[windowCount];
            for (int i = 0; i < windowCount; i++)
            {
                windowIps[i] = runs[windowStart + i].InstructionsPerSecond;
            }
            Array.Sort(windowIps);
            double median = windowIps[windowIps.Length / 2];

            summaries.Add(new BenchmarkSummary
            {
                CpuPackage = latest.CpuPackage,
                CpuLevel = latest.CpuLevel,
                Benchmark = latest.Benchmark,
                ProcessorId = latest.ProcessorId,
                MachineName = latest.MachineName,
                LatestIps = latest.InstructionsPerSecond,
                LatestNsPerInstr = latest.NsPerInstr,
                MedianIps = median,
                SampleCount = runs.Count,
                WindowCount = windowCount,
                LatestTimestampUtc = latest.TimestampUtc,
                LatestGitCommit = latest.GitCommit,
            });
        }

        // Stable ordering: CPU package alphabetic, then level, then benchmark, then processor.
        summaries.Sort((a, b) =>
        {
            int c = string.CompareOrdinal(a.CpuPackage, b.CpuPackage);
            if (c != 0) return c;
            c = string.CompareOrdinal(a.CpuLevel, b.CpuLevel);
            if (c != 0) return c;
            c = string.CompareOrdinal(a.Benchmark, b.Benchmark);
            if (c != 0) return c;
            return string.CompareOrdinal(a.ProcessorId, b.ProcessorId);
        });

        return summaries;
    }

    // ── Rendering ────────────────────────────────────────────────────────

    /// <summary>Render the summary set as a GitHub-flavoured Markdown table.</summary>
    private static string RenderMarkdown(List<BenchmarkSummary> summaries, List<PerfRecord> records, ReportOptions options)
    {
        StringBuilder sb = new StringBuilder();
        sb.AppendLine("# RetroCore CPU Performance Report");
        sb.AppendLine();
        sb.AppendLine($"Generated {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC from `{records.Count}` run(s) across `{CountDistinctCpus(summaries)}` CPU package(s).");
        sb.AppendLine();
        if (options.ProcessorFilter != null) sb.AppendLine($"- **Processor filter**: `{options.ProcessorFilter}`");
        if (options.CpuFilter != null) sb.AppendLine($"- **CPU filter**: `{options.CpuFilter}`");
        if (options.SinceUtc != null) sb.AppendLine($"- **Since**: `{options.SinceUtc:o}`");
        if (options.ProcessorFilter != null || options.CpuFilter != null || options.SinceUtc != null) sb.AppendLine();

        // One table per processor model — different CPUs run at wildly
        // different speeds, so mixing them into one table makes the
        // throughput columns unreadable.
        Dictionary<string, List<BenchmarkSummary>> byProcessor = new Dictionary<string, List<BenchmarkSummary>>();
        for (int i = 0; i < summaries.Count; i++)
        {
            BenchmarkSummary s = summaries[i];
            if (!byProcessor.TryGetValue(s.ProcessorId, out List<BenchmarkSummary>? list))
            {
                list = new List<BenchmarkSummary>();
                byProcessor[s.ProcessorId] = list;
            }
            list.Add(s);
        }

        foreach (KeyValuePair<string, List<BenchmarkSummary>> kv in byProcessor)
        {
            string processor = string.IsNullOrEmpty(kv.Key) ? "(unknown processor)" : kv.Key;
            sb.AppendLine($"## {processor}");
            sb.AppendLine();
            sb.AppendLine("| CPU package | Variant | Benchmark | Latest instr/sec | Median instr/sec | ns/instr | Samples | Last run |");
            sb.AppendLine("|-------------|---------|-----------|------------------:|------------------:|---------:|--------:|----------|");
            for (int i = 0; i < kv.Value.Count; i++)
            {
                BenchmarkSummary s = kv.Value[i];
                string pkg = ShortenPackage(s.CpuPackage);
                sb.AppendLine(
                    $"| `{pkg}` | `{s.CpuLevel}` | `{s.Benchmark}` | " +
                    $"{FormatIps(s.LatestIps)} | {FormatIps(s.MedianIps)} | " +
                    $"{s.LatestNsPerInstr.ToString("F2", CultureInfo.InvariantCulture)} | " +
                    $"{s.SampleCount} | {s.LatestTimestampUtc:yyyy-MM-dd} |");
            }
            sb.AppendLine();
        }

        sb.AppendLine("## Notes");
        sb.AppendLine();
        sb.AppendLine("- **Median** is taken over the last 10 matching runs on the same processor model (matches `PerfRecorder.MaximumHistorySamples`).");
        sb.AppendLine("- **CPU package** is the NuGet package ID, shortened to the CPU-name suffix. **Variant** is the CPU level (Z80, M68000, NMOS6502, ...).");
        sb.AppendLine("- **Benchmark** is the name of the tight loop. Different loops are reported as separate rows because they exercise different handlers.");
        sb.AppendLine("- Each CPU package writes its own `perf-history.jsonl` to `src\\CPU\\RetroCore.CPU.<name>\\perf\\`.");
        sb.AppendLine("- Regenerate: `dotnet test --filter Category=Performance` across each CPU .sln, then `dotnet run --project src\\tools\\PerfReport`.");
        return sb.ToString();
    }

    /// <summary>Render the summary set as a spreadsheet-friendly CSV.</summary>
    private static string RenderCsv(List<BenchmarkSummary> summaries, List<PerfRecord> records, ReportOptions options)
    {
        StringBuilder sb = new StringBuilder();
        sb.AppendLine("cpuPackage,cpuLevel,benchmark,processorId,machineName,latestIps,medianIps,nsPerInstr,sampleCount,windowCount,latestTimestampUtc,latestGitCommit");
        for (int i = 0; i < summaries.Count; i++)
        {
            BenchmarkSummary s = summaries[i];
            sb.AppendLine(
                CsvEscape(s.CpuPackage) + "," +
                CsvEscape(s.CpuLevel) + "," +
                CsvEscape(s.Benchmark) + "," +
                CsvEscape(s.ProcessorId) + "," +
                CsvEscape(s.MachineName) + "," +
                s.LatestIps.ToString("F0", CultureInfo.InvariantCulture) + "," +
                s.MedianIps.ToString("F0", CultureInfo.InvariantCulture) + "," +
                s.LatestNsPerInstr.ToString("F2", CultureInfo.InvariantCulture) + "," +
                s.SampleCount.ToString(CultureInfo.InvariantCulture) + "," +
                s.WindowCount.ToString(CultureInfo.InvariantCulture) + "," +
                s.LatestTimestampUtc.ToString("o", CultureInfo.InvariantCulture) + "," +
                CsvEscape(s.LatestGitCommit));
        }
        return sb.ToString();
    }

    // ── Formatting helpers ───────────────────────────────────────────────

    private static int CountDistinctCpus(List<BenchmarkSummary> summaries)
    {
        HashSet<string> distinct = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < summaries.Count; i++) distinct.Add(summaries[i].CpuPackage);
        return distinct.Count;
    }

    private static string ShortenPackage(string package)
    {
        // RetroCore.CPU.Z80 → CPU.Z80
        const string prefix = "RetroCore.";
        if (package.StartsWith(prefix, StringComparison.Ordinal)) return package.Substring(prefix.Length);
        return package;
    }

    private static string FormatIps(double ips)
    {
        if (ips >= 1_000_000) return (ips / 1_000_000.0).ToString("F1", CultureInfo.InvariantCulture) + " M";
        if (ips >= 1_000) return (ips / 1_000.0).ToString("F1", CultureInfo.InvariantCulture) + " k";
        return ips.ToString("F0", CultureInfo.InvariantCulture);
    }

    private static string CsvEscape(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        if (value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0) return value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private static void PrintUsage()
    {
        Console.WriteLine("perfreport — aggregate RetroCore CPU perf-history.jsonl files into a Markdown or CSV table.");
        Console.WriteLine();
        Console.WriteLine("Usage:");
        Console.WriteLine("  dotnet run --project src\\tools\\PerfReport");
        Console.WriteLine("  dotnet run --project src\\tools\\PerfReport -- [options]");
        Console.WriteLine();
        Console.WriteLine("Options:");
        Console.WriteLine("  --format=markdown|csv        Output format (default: markdown).");
        Console.WriteLine("  --output=PATH                Write to file instead of stdout.");
        Console.WriteLine("  --processor=SUBSTR           Keep only records whose processorId matches SUBSTR (case-insensitive).");
        Console.WriteLine("  --cpu=SUBSTR                 Keep only records whose cpuPackage matches SUBSTR.");
        Console.WriteLine("  --since=YYYY-MM-DD           Keep only records newer than this date.");
        Console.WriteLine("  --repo-root=PATH             Read PATH\\src instead of this repository's own src folder.");
        Console.WriteLine("  --help                       Show this help and exit.");
    }
}
