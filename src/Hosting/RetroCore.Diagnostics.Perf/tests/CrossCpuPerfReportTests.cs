//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using NUnit.Framework;

namespace RetroCore.Diagnostics.Perf.Tests
{
    /// <summary>
    /// Top-level cross-CPU performance REPORTER.
    ///
    /// Walks every <c>RetroCore.CPU.*/perf/perf-history.jsonl</c> in the
    /// repository, reads the LATEST run from each file, computes the machine-local
    /// median of prior runs (same machine name + CPU + level + benchmark) and
    /// classifies the current run vs that median. Produces a consolidated report
    /// covering every CPU in the ecosystem.
    ///
    /// Deliberately REPORT-ONLY. This gate does not call <c>Assert.Fail</c> on a
    /// Regression outcome because:
    ///
    /// 1. Perf is noisy — a single unlucky sample drifting 12% below last run's
    ///    median would false-fail CI through no fault of the commit.
    /// 2. Absolute throughput varies wildly between hardware (a fast developer PC
    ///    runs the same CPU emulator 3-10× faster than a shared CI runner). A
    ///    cross-machine baseline cannot be honest.
    /// 3. Real regressions show up in the report output and in the JSONL history
    ///    where trends are trivially greppable.
    ///
    /// The per-CPU perf test (e.g., PowerPC's OneMillionInstructionsPerfTests)
    /// keeps an absolute <c>over 1M instr/sec</c> floor which IS machine-agnostic
    /// (every commodity PC easily exceeds it for a simple emulated loop). That is
    /// the only failing perf gate in the ecosystem.
    /// </summary>
    [TestFixture]
    public class CrossCpuPerfReportTests
    {
        /// <summary>Accepted throughput drop vs a CPU's machine-local median before we annotate the row as a Regression (for reporting only).</summary>
        private const double RegressionTolerance = 0.10;

        /// <summary>Throughput rise vs machine-local median above which we classify as an Improvement.</summary>
        private const double ImprovementTolerance = 0.10;

        /// <summary>Minimum prior same-machine samples required before we attempt classification.</summary>
        private const int MinimumHistorySamples = 3;

        /// <summary>Maximum prior same-machine samples considered for the median.</summary>
        private const int MaximumHistorySamples = 10;

        [Test]
        public void AllCpus_LatestPerf_CrossCpuReport()
        {
            string currentProcessor = DetectProcessorId();
            TestContext.Out.WriteLine($"[cross-CPU perf] src folder:  {RetroCore.Testing.RepoFolders.Src}");
            TestContext.Out.WriteLine($"[cross-CPU perf] Host:        {Environment.MachineName}  Runtime: {Environment.Version}");
            TestContext.Out.WriteLine($"[cross-CPU perf] Processor:   {currentProcessor}");

            List<PerfSnapshot> snapshots = DiscoverPerfSnapshots(currentProcessor);

            if (snapshots.Count == 0)
            {
                TestContext.Out.WriteLine(
                    "[cross-CPU perf] No perf-history.jsonl files found under any RetroCore.CPU.*\\perf\\ folder.\n" +
                    "[cross-CPU perf] This is expected on a fresh clone before any CPU package has run its perf test.\n" +
                    "[cross-CPU perf] Run, e.g., `dotnet test --filter Category=Performance` inside a CPU package and re-run this gate.");
                Assert.Pass("No CPU perf-history.jsonl files present — nothing to audit.");
                return;
            }

            snapshots.Sort((a, b) => string.Compare(a.CpuPackage, b.CpuPackage, StringComparison.OrdinalIgnoreCase));

            StringBuilder report = new StringBuilder();
            report.AppendLine($"Cross-CPU 1M-instruction perf report  ({DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC)");
            report.AppendLine(new string('=', 120));
            report.AppendLine($"{"Package",-48} {"Level",-10} {"instr/sec",14} {"ns/instr",9}  {"vs median",14}  {"Outcome",-20}");
            report.AppendLine(new string('-', 120));

            int regressions = 0, improvements = 0, insufficient = 0, within = 0;

            for (int i = 0; i < snapshots.Count; i++)
            {
                PerfSnapshot s = snapshots[i];
                string outcome;
                string vsMedianText;

                if (s.MachineLocalMedian <= 0)
                {
                    outcome = "InsufficientHistory";
                    vsMedianText = "—";
                    insufficient++;
                }
                else
                {
                    double ratio = s.InstrPerSec / s.MachineLocalMedian;
                    double deltaPct = (ratio - 1.0) * 100.0;
                    vsMedianText = $"{deltaPct:+0.0;-0.0;0.0}%";
                    if (ratio < 1.0 - RegressionTolerance) { outcome = "Regression"; regressions++; }
                    else if (ratio > 1.0 + ImprovementTolerance) { outcome = "Improvement"; improvements++; }
                    else { outcome = "WithinTolerance"; within++; }
                }

                report.AppendLine(
                    $"{Truncate(s.CpuPackage, 48),-48} " +
                    $"{Truncate(s.CpuLevel, 10),-10} " +
                    $"{s.InstrPerSec,14:N0} " +
                    $"{s.NsPerInstr,9:F2}  " +
                    $"{vsMedianText,14}  " +
                    $"{outcome,-20}");
            }

            report.AppendLine(new string('=', 120));
            report.AppendLine(
                $"Summary: {snapshots.Count} CPU(s) reporting.  " +
                $"WithinTolerance: {within}  Improvements: {improvements}  Regressions: {regressions}  InsufficientHistory: {insufficient}  " +
                $"(processor: {currentProcessor})");

            if (regressions > 0)
            {
                report.AppendLine(
                    $"NOTE: {regressions} CPU(s) report a machine-local regression > {RegressionTolerance:P0}. " +
                    "This report is informational — investigate before ignoring but do not treat as a build failure " +
                    "(perf is noisy; a single unlucky sample is expected). Consult each CPU's perf-history.jsonl for the trend.");
            }

            if (insufficient > 0)
            {
                report.AppendLine(
                    $"NOTE: {insufficient} CPU(s) have fewer than {MinimumHistorySamples} prior runs for this machine — " +
                    "the machine-local comparison will stabilise once more runs accumulate.");
            }

            TestContext.Out.WriteLine(report.ToString());

            // REPORT ONLY — never fail. The per-CPU test keeps the absolute > 1M instr/sec floor.
            Assert.Pass("Cross-CPU perf report emitted. Regression/Improvement annotations are informational only.");
        }

        [Test]
        public void PerfHistoryFiles_AreWellFormedJsonLines()
        {
            List<string> historyFiles = new List<string>(EnumerateHistoryFiles());

            if (historyFiles.Count == 0)
            {
                Assert.Pass("No perf-history.jsonl files found.");
                return;
            }

            List<string> problems = new List<string>();
            for (int i = 0; i < historyFiles.Count; i++)
            {
                string[] lines = File.ReadAllLines(historyFiles[i]);
                for (int j = 0; j < lines.Length; j++)
                {
                    string line = lines[j];
                    if (line.Length == 0) continue;
                    if (!line.StartsWith("{") || !line.EndsWith("}"))
                    {
                        problems.Add($"{historyFiles[i]} line {j + 1}: not a JSON object");
                        continue;
                    }
                    if (!line.Contains("\"cpuPackage\"") ||
                        !line.Contains("\"instrPerSec\"") ||
                        !line.Contains("\"timestampUtc\"") ||
                        !line.Contains("\"machineName\""))
                    {
                        problems.Add($"{historyFiles[i]} line {j + 1}: missing required keys (cpuPackage/instrPerSec/timestampUtc/machineName)");
                    }
                }
            }

            Assert.That(problems, Is.Empty,
                $"Malformed perf-history.jsonl entries found: {string.Join(" ; ", problems)}");
        }

        // ── Discovery + parsing ─────────────────────────────────────────────

        private static List<PerfSnapshot> DiscoverPerfSnapshots(string currentProcessor)
        {
            List<PerfSnapshot> snapshots = new List<PerfSnapshot>();
            foreach (string historyPath in EnumerateHistoryFiles())
            {
                string? lastLine = ReadLastNonEmptyLine(historyPath);
                if (lastLine == null) continue;

                PerfSnapshot s = ParseSnapshot(lastLine);
                // Processor-local median — filter prior runs by CPU model, not hostname,
                // so dev-laptop numbers and CI-runner numbers don't mix.
                s.MachineLocalMedian = ComputeProcessorLocalMedian(
                    historyPath, currentProcessor, s.CpuPackage, s.CpuLevel, s.BenchmarkName);
                snapshots.Add(s);
            }
            return snapshots;
        }

        // The history file of every CPU package: a package whose name starts with
        // "RetroCore.CPU.", whichever group folder it sits in. The package table comes from
        // RepoFolders, so nothing here depends on where the packages are.
        private static IEnumerable<string> EnumerateHistoryFiles()
        {
            string[] cpuPackageDirs = RetroCore.Testing.RepoFolders.PackageFolders();
            for (int i = 0; i < cpuPackageDirs.Length; i++)
            {
                if (!Path.GetFileName(cpuPackageDirs[i]).StartsWith("RetroCore.CPU.", StringComparison.OrdinalIgnoreCase)) continue;
                string perfFolder = Path.Combine(cpuPackageDirs[i], "perf");
                if (!Directory.Exists(perfFolder)) continue;
                string historyPath = Path.Combine(perfFolder, "perf-history.jsonl");
                if (!File.Exists(historyPath)) continue;
                yield return historyPath;
            }
        }

        private static string? ReadLastNonEmptyLine(string path)
        {
            string[] lines = File.ReadAllLines(path);
            for (int i = lines.Length - 1; i >= 0; i--)
            {
                if (!string.IsNullOrWhiteSpace(lines[i])) return lines[i];
            }
            return null;
        }

        private static PerfSnapshot ParseSnapshot(string jsonLine)
        {
            return new PerfSnapshot
            {
                CpuPackage = ExtractString(jsonLine, "\"cpuPackage\""),
                CpuLevel = ExtractString(jsonLine, "\"cpuLevel\""),
                BenchmarkName = ExtractString(jsonLine, "\"benchmark\""),
                InstrPerSec = ExtractDouble(jsonLine, "\"instrPerSec\""),
                NsPerInstr = ExtractDouble(jsonLine, "\"nsPerInstr\""),
                TimestampUtc = ExtractDateTime(jsonLine, "\"timestampUtc\""),
                MachineName = ExtractString(jsonLine, "\"machineName\""),
                RuntimeVersion = ExtractString(jsonLine, "\"runtimeVersion\""),
            };
        }

        /// <summary>
        /// Read the last (up to <see cref="MaximumHistorySamples"/>) matching entries from
        /// <paramref name="historyPath"/> and return the median instr/sec. Returns 0 when
        /// fewer than <see cref="MinimumHistorySamples"/> matching entries exist.
        /// Duplicates the logic in <c>PerfRecorder.ComputeProcessorLocalMedian</c> so the
        /// cross-CPU report stays independent of the infrastructure it audits.
        /// </summary>
        private static double ComputeProcessorLocalMedian(
            string historyPath, string processorId, string cpuPackage, string cpuLevel, string benchmark)
        {
            List<double> samples = new List<double>();
            string[] lines = File.ReadAllLines(historyPath);
            for (int i = lines.Length - 1; i >= 0 && samples.Count < MaximumHistorySamples; i--)
            {
                string line = lines[i];
                if (line.Length == 0 || line[0] != '{') continue;
                if (ExtractString(line, "\"processorId\"") != processorId) continue;
                if (ExtractString(line, "\"cpuPackage\"") != cpuPackage) continue;
                if (ExtractString(line, "\"cpuLevel\"") != cpuLevel) continue;
                if (ExtractString(line, "\"benchmark\"") != benchmark) continue;

                double ips = ExtractDouble(line, "\"instrPerSec\"");
                if (ips > 0) samples.Add(ips);
            }
            if (samples.Count < MinimumHistorySamples) return 0;
            samples.Sort();
            return samples[samples.Count / 2];
        }

        /// <summary>
        /// Detect the current processor identifier. The gate duplicates the detection
        /// logic rather than referencing CPU.Base so that Diagnostics.Perf stays free
        /// of project references (the whole point is to audit the infrastructure from
        /// the outside). Result is best-effort — Windows reads the registry, Linux
        /// reads /proc/cpuinfo, macOS calls sysctl, everything else returns "Unknown".
        /// </summary>
        private static string DetectProcessorId()
        {
            try
            {
                if (System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows))
                {
                    return NormalizeSpaces(ReadWindowsProcessorName() ?? "Unknown");
                }
                if (System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Linux))
                {
                    return NormalizeSpaces(ReadLinuxModelName() ?? "Unknown");
                }
            }
            catch { }
            return "Unknown";
        }

        [System.Runtime.Versioning.SupportedOSPlatform("windows")]
        private static string? ReadWindowsProcessorName()
        {
            using Microsoft.Win32.RegistryKey? key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            return key?.GetValue("ProcessorNameString")?.ToString();
        }

        private static string? ReadLinuxModelName()
        {
            const string path = "/proc/cpuinfo";
            if (!File.Exists(path)) return null;
            foreach (string line in File.ReadLines(path))
            {
                int colon = line.IndexOf(':');
                if (colon < 0) continue;
                string k = line.Substring(0, colon).Trim();
                if (string.Equals(k, "model name", StringComparison.OrdinalIgnoreCase))
                {
                    return line.Substring(colon + 1).Trim();
                }
            }
            return null;
        }

        private static string NormalizeSpaces(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "Unknown";
            StringBuilder sb = new StringBuilder(raw.Length);
            bool inWs = false;
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (char.IsWhiteSpace(c))
                {
                    if (!inWs && sb.Length > 0) { sb.Append(' '); inWs = true; }
                }
                else
                {
                    sb.Append(c);
                    inWs = false;
                }
            }
            if (sb.Length > 0 && sb[sb.Length - 1] == ' ') sb.Length--;
            return sb.Length == 0 ? "Unknown" : sb.ToString();
        }

        private static string ExtractString(string json, string keyWithQuotes)
        {
            int idx = json.IndexOf(keyWithQuotes, StringComparison.Ordinal);
            if (idx < 0) return "";
            int colon = json.IndexOf(':', idx);
            if (colon < 0) return "";
            int openQuote = json.IndexOf('"', colon);
            if (openQuote < 0) return "";
            int closeQuote = json.IndexOf('"', openQuote + 1);
            if (closeQuote < 0) return "";
            return json.Substring(openQuote + 1, closeQuote - openQuote - 1);
        }

        private static double ExtractDouble(string json, string keyWithQuotes)
        {
            int idx = json.IndexOf(keyWithQuotes, StringComparison.Ordinal);
            if (idx < 0) return 0;
            int colon = json.IndexOf(':', idx);
            if (colon < 0) return 0;
            int start = colon + 1;
            while (start < json.Length && (json[start] == ' ' || json[start] == '\t')) start++;
            int end = start;
            while (end < json.Length && (char.IsDigit(json[end]) || json[end] == '.' || json[end] == '-' || json[end] == '+' || json[end] == 'e' || json[end] == 'E')) end++;
            if (end == start) return 0;
            string token = json.Substring(start, end - start);
            if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
            {
                return value;
            }
            return 0;
        }

        private static DateTime ExtractDateTime(string json, string keyWithQuotes)
        {
            string raw = ExtractString(json, keyWithQuotes);
            if (string.IsNullOrEmpty(raw)) return default;
            if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime dt))
            {
                return dt;
            }
            return default;
        }

        private static string Truncate(string s, int maxLen)
        {
            if (string.IsNullOrEmpty(s)) return s;
            return s.Length <= maxLen ? s : s.Substring(0, maxLen - 1) + "…";
        }

        private struct PerfSnapshot
        {
            public string CpuPackage;
            public string CpuLevel;
            public string BenchmarkName;
            public double InstrPerSec;
            public double NsPerInstr;
            public DateTime TimestampUtc;
            public string MachineName;
            public string RuntimeVersion;
            public double MachineLocalMedian;
        }
    }
}
