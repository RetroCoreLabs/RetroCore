//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using global::Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Validation
{
    /// <summary>
    /// nd500x's test/nd500-conformance.json must be exactly what a fresh export of this generator
    /// writes (owner decision 2026-12-12: the generator is the one source of that file). The test
    /// makes the export and compares it with the file, case by case and in order, and fails on any
    /// difference, naming the cases.
    /// </summary>
    /// <remarks>
    /// Set ND500X_CONFORMANCE to the path of nd500x's test/nd500-conformance.json. Without it the
    /// test cannot see the file and says so (the same switch style as TestND500_DualWriter).
    /// </remarks>
    [TestFixture]
    [Category("ND500")]
    public class TestConformanceFileMatchesExport
    {
        [Test]
        public void Nd500xConformanceFile_IsAFreshExport()
        {
            string committed = Environment.GetEnvironmentVariable("ND500X_CONFORMANCE");
            if (string.IsNullOrEmpty(committed))
                Assert.Ignore("Set ND500X_CONFORMANCE=<nd500x>/test/nd500-conformance.json to compare it with a fresh export.");
            Assert.That(File.Exists(committed), Is.True, $"not found: {committed}");

            string fresh = Path.Combine(Path.GetTempPath(), $"nd500-conformance-export-{Environment.ProcessId}.json");
            try
            {
                ComprehensiveTestExporter.GenerateAndExportAll(fresh);
                JArray a = JArray.Parse(File.ReadAllText(committed));
                JArray b = JArray.Parse(File.ReadAllText(fresh));

                var report = new StringBuilder();
                int differ = 0;
                int n = Math.Min(a.Count, b.Count);
                for (int i = 0; i < n; i++)
                {
                    if (JToken.DeepEquals(a[i], b[i])) continue;
                    differ++;
                    if (differ <= 50)
                        report.AppendLine($"  [{i}] file {(string)a[i]["name"]} / export {(string)b[i]["name"]}");
                }
                for (int i = n; i < a.Count; i++)
                {
                    differ++;
                    if (differ <= 50) report.AppendLine($"  [{i}] only in the file: {(string)a[i]["name"]}");
                }
                for (int i = n; i < b.Count; i++)
                {
                    differ++;
                    if (differ <= 50) report.AppendLine($"  [{i}] only in the export: {(string)b[i]["name"]}");
                }
                Console.WriteLine($"file {a.Count} cases, export {b.Count} cases, {differ} positions differ");
                Assert.That(differ, Is.EqualTo(0),
                    $"nd500x's conformance file is not a fresh export: file {a.Count} cases, export {b.Count}, {differ} positions differ (first 50):\n{report}");
            }
            finally
            {
                if (File.Exists(fresh)) File.Delete(fresh);
                string failures = Path.ChangeExtension(fresh, ".assembly-failures.txt");
                if (File.Exists(failures)) File.Delete(failures);
            }
        }
    }
}
