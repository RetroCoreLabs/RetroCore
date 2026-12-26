//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;

namespace RetroCore.Diagnostics.Perf.Tests
{
    /// <summary>
    /// Exercises the JSON parsing helpers used by <see cref="CrossCpuPerfReportTests"/>
    /// against synthetic inputs via reflection. Proves parsing edge cases are handled
    /// without having to corrupt the repo's real perf-history files.
    /// </summary>
    [TestFixture]
    public class CrossCpuPerfReport_FailureModeTests
    {
        [Test]
        public void ExtractString_FindsQuotedValueAfterKey()
        {
            string json = "{\"cpuPackage\":\"RetroCore.CPU.Test\",\"instrPerSec\":1234}";
            string extracted = InvokeExtractString(json, "\"cpuPackage\"");
            Assert.That(extracted, Is.EqualTo("RetroCore.CPU.Test"));
        }

        [Test]
        public void ExtractDouble_ParsesInvariantCultureNumbers()
        {
            string json = "{\"instrPerSec\":5.0e7,\"nsPerInstr\":20.5}";
            Assert.That(InvokeExtractDouble(json, "\"instrPerSec\""), Is.EqualTo(5.0e7));
            Assert.That(InvokeExtractDouble(json, "\"nsPerInstr\""), Is.EqualTo(20.5));
        }

        [Test]
        public void ExtractDouble_ReturnsZero_WhenKeyMissing()
        {
            string json = "{\"foo\":1}";
            Assert.That(InvokeExtractDouble(json, "\"missing\""), Is.EqualTo(0));
        }

        [Test]
        public void ReadLastNonEmptyLine_SkipsBlanks_ReturnsLastLine()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "x-perf-" + Guid.NewGuid().ToString("N") + ".jsonl");
            try
            {
                File.WriteAllText(tmp, "{\"a\":1}\n{\"a\":2}\n\n{\"a\":3}\n\n");
                string? last = InvokeReadLastNonEmptyLine(tmp);
                Assert.That(last, Is.EqualTo("{\"a\":3}"));
            }
            finally
            {
                if (File.Exists(tmp)) File.Delete(tmp);
            }
        }

        [Test]
        public void ComputeProcessorLocalMedian_FiltersByProcessorId()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "x-perf-" + Guid.NewGuid().ToString("N") + ".jsonl");
            try
            {
                using (StreamWriter w = new StreamWriter(tmp))
                {
                    for (int i = 0; i < 3; i++)
                    {
                        w.WriteLine("{\"timestampUtc\":\"2026-01-01T00:00:00Z\",\"cpuPackage\":\"Pkg\",\"cpuLevel\":\"Lvl\",\"benchmark\":\"Bench\"," +
                                    "\"instructionCount\":1000000,\"elapsedMs\":10,\"instrPerSec\":100000000,\"nsPerInstr\":10," +
                                    "\"gitCommit\":\"\",\"machineName\":\"anyhost\",\"processorId\":\"i7-12700\",\"runtimeVersion\":\"9.0.0\"}");
                    }
                    for (int i = 0; i < 3; i++)
                    {
                        w.WriteLine("{\"timestampUtc\":\"2026-01-01T00:00:00Z\",\"cpuPackage\":\"Pkg\",\"cpuLevel\":\"Lvl\",\"benchmark\":\"Bench\"," +
                                    "\"instructionCount\":1000000,\"elapsedMs\":1000,\"instrPerSec\":1000000,\"nsPerInstr\":1000," +
                                    "\"gitCommit\":\"\",\"machineName\":\"anyhost\",\"processorId\":\"Xeon 8175M\",\"runtimeVersion\":\"9.0.0\"}");
                    }
                }

                double median = InvokeComputeProcessorLocalMedian(tmp, "i7-12700", "Pkg", "Lvl", "Bench");
                Assert.That(median, Is.EqualTo(100_000_000),
                    "Median must come from i7-12700 samples only; Xeon samples must be filtered out.");

                double xeonMedian = InvokeComputeProcessorLocalMedian(tmp, "Xeon 8175M", "Pkg", "Lvl", "Bench");
                Assert.That(xeonMedian, Is.EqualTo(1_000_000),
                    "Filtering by processorId is symmetric.");

                double missingMedian = InvokeComputeProcessorLocalMedian(tmp, "Apple M9", "Pkg", "Lvl", "Bench");
                Assert.That(missingMedian, Is.EqualTo(0),
                    "Processors with no matching history return 0 → caller treats as InsufficientHistory.");
            }
            finally
            {
                if (File.Exists(tmp)) File.Delete(tmp);
            }
        }

        private static string InvokeExtractString(string json, string keyWithQuotes)
        {
            MethodInfo m = typeof(CrossCpuPerfReportTests).GetMethod(
                "ExtractString", BindingFlags.NonPublic | BindingFlags.Static)!;
            return (string)m.Invoke(null, new object[] { json, keyWithQuotes })!;
        }

        private static double InvokeExtractDouble(string json, string keyWithQuotes)
        {
            MethodInfo m = typeof(CrossCpuPerfReportTests).GetMethod(
                "ExtractDouble", BindingFlags.NonPublic | BindingFlags.Static)!;
            return (double)m.Invoke(null, new object[] { json, keyWithQuotes })!;
        }

        private static string? InvokeReadLastNonEmptyLine(string path)
        {
            MethodInfo m = typeof(CrossCpuPerfReportTests).GetMethod(
                "ReadLastNonEmptyLine", BindingFlags.NonPublic | BindingFlags.Static)!;
            return (string?)m.Invoke(null, new object[] { path });
        }

        private static double InvokeComputeProcessorLocalMedian(
            string historyPath, string processorId, string cpuPackage, string cpuLevel, string benchmark)
        {
            MethodInfo m = typeof(CrossCpuPerfReportTests).GetMethod(
                "ComputeProcessorLocalMedian", BindingFlags.NonPublic | BindingFlags.Static)!;
            return (double)m.Invoke(null, new object[] { historyPath, processorId, cpuPackage, cpuLevel, benchmark })!;
        }
    }
}
