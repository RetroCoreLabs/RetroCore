//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// Runs the recorded cases with something left in the registers that start at 0, and compares the two ND-500 processors.
    /// </summary>
    /// <remarks>
    /// Most recorded cases start with empty registers. They cannot show an instruction that keeps the upper part of a register it should clear, or that takes the upper part of
    /// a byte or a halfword along. A case whose address goes outside the memory with the other contents is left out, and so is a file that
    /// already differs as it was recorded: <see cref="BothProcessorsTests"/> reports that one.
    /// </remarks>
    [TestFixture]
    public sealed class FilledRegistersTests
    {
        // The lower half stays 0, so that a byte or a halfword in an integer register has the value it had.
        private const uint Integer = 0x5AA50000;
        private const uint UpperHalf = 0x40D12345;
        private const uint LowerHalf = 0x89ABCDEF;

        private static readonly string[] s_names = ["i1", "i2", "i3", "i4", "a1", "a2", "a3", "a4", "e1", "e2", "e3", "e4"];

        private static string Fill(string json, bool integers)
        {
            JsonArray cases = JsonNode.Parse(json)!.AsArray();
            for (int n = 0; n < cases.Count; n++)
            {
                JsonObject registers = cases[n]!["initial"]!["regs"]!.AsObject();
                for (int i = integers ? 0 : 4; i < s_names.Length; i++)
                {
                    if (registers[s_names[i]] is not JsonNode node || node.ToJsonString() == "0")
                    {
                        registers[s_names[i]] = (long)((i < 4 ? Integer : i < 8 ? UpperHalf : LowerHalf) + (uint)(i % 4 << 16));
                    }
                }
            }

            return cases.ToJsonString();
        }

        /// <summary>
        /// Both processors end with the same registers, status and memory.
        /// </summary>
        /// <param name="integers">
        /// Whether the integer registers are filled as well as the floating ones. They can be an index, and the case may then go outside the memory.
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        public void BothDoTheSame(bool integers)
        {
            string[] files = RetroCore.Testing.TestDataFiles.RequireFiles("Nd500Comprehensive", "*.json");
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            string[] reports = new string[files.Length];
            ParallelOptions options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) };
            Parallel.For(0, files.Length, options, () => new BothProcessorsTests.Bench(), (f, loop, bench) =>
            {
                reports[f] = "";
                string json = File.ReadAllText(files[f]);
                if (!GoldenVectorSweepTests.IsReservedOpcode(Path.GetFileName(files[f])) && BothProcessorsTests.CompareFile(files[f], json, bench, out int _, out int _).Length == 0)
                {
                    reports[f] = BothProcessorsTests.CompareFile(files[f], Fill(json, integers), bench, out int _, out int _);
                }

                return bench;
            }, _ => { });

            StringBuilder report = new StringBuilder();
            for (int f = 0; f < reports.Length; f++)
            {
                report.Append(reports[f]);
            }

            Assert.That(report.ToString(), Is.Empty);
        }

        /// <summary>
        /// A case that ends inside a trap handler leaves nothing behind for the case after it: the same file gives the same answer the second time on the same processors.
        /// </summary>
        [Test]
        public void ACaseThatEndsInAHandler_LeavesNothingForTheNext()
        {
            string file = RetroCore.Testing.TestDataFiles.RequireFiles("Nd500Comprehensive", "CONTROL_bp.json")[0];
            string json = File.ReadAllText(file);
            BothProcessorsTests.Bench bench = new BothProcessorsTests.Bench();
            string first = BothProcessorsTests.CompareFile(file, json, bench, out int _, out int _);
            string second = BothProcessorsTests.CompareFile(file, json, bench, out int _, out int _);
            Assert.That(second, Is.EqualTo(first));
        }
    }
}
