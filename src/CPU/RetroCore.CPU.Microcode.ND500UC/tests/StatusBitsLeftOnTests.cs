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
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using NUnit.Framework;
using RetroCore.CPU.ND500;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// Starts instructions with the data status bits and the ignorable trap bits on, and compares which of them the two ND-500 processors leave on.
    /// </summary>
    /// <remarks>
    /// The recorded cases start with an empty status, so they cannot show a bit that should have been cleared.
    /// ND-05.009.4, 6.5.3.1: IOV "is set/reset in all instructions where a limit is given for the operand values", DR "at the end of all string instructions".
    /// </remarks>
    [TestFixture]
    public sealed class StatusBitsLeftOnTests
    {
        // Z, C, S, K, O, IVO, DZ, FU, FO, BO, IOV, AZ, DR, IX, STO, STU
        private const uint Bits = 0x1F01FBE0;
        private const int CasesOfAFile = 12;

        private static string CompareFile(string path, BothProcessorsTests.Bench bench)
        {
            string file = Path.GetFileName(path);
            bool privileged = GoldenVectorSweepTests.IsPrivilegedFamily(file);
            JsonArray all = JsonNode.Parse(File.ReadAllText(path))!.AsArray();
            SortedDictionary<string, (int Count, string First)> kinds = new SortedDictionary<string, (int, string)>(StringComparer.Ordinal);
            int step = Math.Max(1, all.Count / CasesOfAFile);
            for (int n = 0; n < all.Count; n += step)
            {
                JsonObject one = all[n]!.AsObject();
                JsonObject regs = one["initial"]!["regs"]!.AsObject();
                regs["st"] = (long)Bits;
                regs["ote1"] = 0;                       // no trap is taken: only the bits are looked at
                using JsonDocument document = JsonDocument.Parse(one.ToJsonString());
                JsonElement v = document.RootElement;
                if (GoldenVectorSweepTests.RunCase(v, bench.Micro, bench.Memory, in bench.Idle, privileged, out _) != null)
                {
                    continue;                           // counted by BothProcessorsTests
                }

                uint here = bench.Micro.Regs.S1 & Bits;
                GoldenVectorSweepTests.LoadMemory(v, bench.Other);
                bench.Ordinary = null;
                CpuND500 other = BothProcessorsTests.RunOrdinary(v, bench, privileged, out _);
                uint differs = here ^ other.regs.ST1 & Bits;
                for (int bit = 0; bit < 32; bit++)
                {
                    if ((differs >> bit & 1) == 0)
                    {
                        continue;
                    }

                    string kind = $"{GoldenVectorSweepTests.StatusBitNames[bit]} {here >> bit & 1}";
                    kinds.TryGetValue(kind, out (int Count, string First) k);
                    k.First ??= $"{n} {v.GetProperty("name").GetString()}";
                    kinds[kind] = (k.Count + 1, k.First);
                }
            }

            StringBuilder text = new StringBuilder();
            foreach (KeyValuePair<string, (int Count, string First)> k in kinds)
            {
                text.Append($"{k.Key} x{k.Value.Count} ({k.Value.First}); ");
            }

            return text.ToString();
        }

        /// <summary>
        /// Both processors clear the same bits.
        /// </summary>
        [Test]
        public void BothClearTheSameBits()
        {
            string[] files = RetroCore.Testing.TestDataFiles.RequireFiles("Nd500Comprehensive", "*.json");
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            string[] reports = new string[files.Length];
            ParallelOptions options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) };
            Parallel.For(0, files.Length, options, () => new BothProcessorsTests.Bench(), (f, _, bench) =>
            {
                reports[f] = GoldenVectorSweepTests.IsReservedOpcode(Path.GetFileName(files[f])) ? "" : CompareFile(files[f], bench);
                return bench;
            }, _ => { });

            StringBuilder report = new StringBuilder();
            for (int f = 0; f < files.Length; f++)
            {
                if (reports[f].Length != 0)
                {
                    report.AppendLine($"{Path.GetFileNameWithoutExtension(files[f])}: {reports[f]}");
                }
            }

            Assert.That(report.ToString(), Is.Empty);
        }
    }
}
