//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Cycle-count readout over the MOO corpora.
//
// This is the Step-0 MEASUREMENT TOOL for the cycle-accurate effort: it does
// NOT execute the CPU — it only reads the captured CYCL bus traces back out of
// the corpus and reports, per opcode file, the DISTRIBUTION of the silicon
// total cycle count. It exists to (a) prove the CYCL parser round-trips real
// data, and (b) make visible the core fact driving the BIU design: the retired
// cycle count of an instruction is NOT a constant — it varies with addressing
// mode, operand width, and prefetch-queue state. A single opcode file will show
// a spread of cycle counts, not one number.
//
// Marked [Explicit]: the operator runs it on demand (the corpora are large).
//

using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using RetroCore.CPU.Intelx86.Tests.Functional.Moo;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Functional
{
    /// <summary>
    /// Reads the captured <c>CYCL</c> traces out of a MOO corpus and reports
    /// the per-opcode total-cycle distribution. A read-only measurement tool —
    /// no CPU execution — used to validate the cycle parser and to study the
    /// real silicon timing the cycle-accurate engine must reproduce.
    /// </summary>
    /// <remarks>
    /// Environment knobs:
    ///  - <c>SSTEST_OPCODE_FILTER</c> — regex on the file stem (e.g. "90", "00").
    ///  - <c>SSTEST_MAX_CASES</c> — cap cases scanned per file (0 / unset = all).
    ///  - <c>SSTEST_CYCLE_FOLDER</c> — "80286" (default) or "80386".
    /// </remarks>
    [TestFixture]
    [Category("Functional")]
    [Category("SingleStepTests")]
    [Explicit("Cycle-count readout over the MOO corpus — run on demand.")]
    public class MooCycleReadout
    {
        /// <summary>
        /// Walk the selected MOO corpus and print, per opcode file, the minimum,
        /// maximum, mean, and distinct-value count of the captured total cycle
        /// count. Demonstrates the per-instruction cycle spread directly from the
        /// silicon traces.
        /// </summary>
        [Test]
        public void ReportPerOpcodeCycleDistribution()
        {
            string sub = Environment.GetEnvironmentVariable("SSTEST_CYCLE_FOLDER") ?? "80286";
            string? folder = ResolveDataFolder(sub);
            if (folder == null)
            {
                Assert.Ignore($"MOO corpus '{sub}' not found under tests/SingleStep/data/.");
                return;
            }

            string? filter = Environment.GetEnvironmentVariable("SSTEST_OPCODE_FILTER");
            System.Text.RegularExpressions.Regex? rx = string.IsNullOrEmpty(filter)
                ? null
                : new System.Text.RegularExpressions.Regex(filter, System.Text.RegularExpressions.RegexOptions.IgnoreCase);

            int maxCases = 0;
            string? mc = Environment.GetEnvironmentVariable("SSTEST_MAX_CASES");
            if (!string.IsNullOrEmpty(mc) && int.TryParse(mc, out int v)) maxCases = v;

            string[] files = Directory.GetFiles(folder, "*.MOO*");
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);

            StringBuilder report = new StringBuilder();
            report.AppendLine($"Cycle readout — {files.Length} files in {folder}");

            // Distinct-cycle histogram, allocated ONCE outside the file loop
            // (CA2014: a stackalloc inside a loop risks unbounded stack growth).
            // Real single-step cycle totals are < 256, so a fixed 256-wide
            // histogram suffices and stays allocation-free per the repo standard.
            Span<int> hist = stackalloc int[256];

            long filesWithCycles = 0;
            for (int fi = 0; fi < files.Length; fi++)
            {
                string file = files[fi];
                string stem = StemOf(file);
                if (rx != null && !rx.IsMatch(stem)) continue;

                MooFile parsed;
                try
                {
                    parsed = MooReader.Parse(LoadMooBytes(file));
                }
                catch (Exception ex)
                {
                    report.AppendLine($"  {stem}: LOAD FAILED — {ex.GetType().Name}: {ex.Message}");
                    continue;
                }

                int limit = parsed.TestCount;
                if (maxCases > 0 && maxCases < limit) limit = maxCases;

                int min = int.MaxValue;
                int max = 0;
                long sum = 0;
                int counted = 0;
                hist.Clear();   // reset the shared histogram for this file

                for (int i = 0; i < limit; i++)
                {
                    int cc = parsed.Tests[i].CycleCount;
                    if (cc <= 0) continue;
                    counted++;
                    if (cc < min) min = cc;
                    if (cc > max) max = cc;
                    sum += cc;
                    if (cc < hist.Length) hist[cc]++;
                }

                if (counted == 0)
                {
                    report.AppendLine($"  {stem}: no CYCL data");
                    continue;
                }

                filesWithCycles++;
                int distinct = 0;
                for (int k = 0; k < hist.Length; k++)
                {
                    if (hist[k] > 0) distinct++;
                }
                double mean = (double)sum / counted;
                report.AppendLine(
                    $"  {stem}: n={counted} cycles min={min} max={max} mean={mean:F1} distinct={distinct}");
            }

            report.AppendLine($"files-with-CYCL={filesWithCycles}");
            string text = report.ToString();
            TestContext.Out.WriteLine(text);

            string? reportFile = Environment.GetEnvironmentVariable("SSTEST_REPORT_FILE");
            if (!string.IsNullOrEmpty(reportFile))
            {
                try { File.WriteAllText(reportFile, text); } catch { /* best-effort side report */ }
            }

            // Assert the parser actually round-tripped cycle data so a silent
            // regression (CYCL stopped parsing) fails the readout instead of
            // printing an empty report.
            Assert.That(filesWithCycles, Is.GreaterThan(0),
                "No CYCL data parsed from any file — the cycle parser or corpus is broken.");
        }

        // ── File helpers (mirrors MooHarnessBase) ───────────────────────

        private static byte[] LoadMooBytes(string path)
        {
            if (path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase))
            {
                using FileStream fs = File.OpenRead(path);
                using GZipStream gz = new GZipStream(fs, CompressionMode.Decompress);
                using MemoryStream ms = new MemoryStream();
                gz.CopyTo(ms);
                return ms.ToArray();
            }
            return File.ReadAllBytes(path);
        }

        private static string StemOf(string path)
        {
            string name = Path.GetFileName(path);
            if (name.EndsWith(".MOO.gz", StringComparison.OrdinalIgnoreCase))
            {
                return name.Substring(0, name.Length - 7);
            }
            if (name.EndsWith(".MOO", StringComparison.OrdinalIgnoreCase))
            {
                return name.Substring(0, name.Length - 4);
            }
            return name;
        }

        private static string? ResolveDataFolder(string cpuFolder)
        {
            DirectoryInfo? dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                string candidate = Path.Combine(dir.FullName, "tests", "SingleStep", "data", cpuFolder);
                if (Directory.Exists(candidate)) return candidate;
                dir = dir.Parent;
            }
            return null;
        }
    }
}
