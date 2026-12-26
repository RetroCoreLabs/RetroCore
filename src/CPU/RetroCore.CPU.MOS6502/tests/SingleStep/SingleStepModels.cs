//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace RetroCore.CPU.MOS6502.Tests.SingleStep
{
    /// <summary>
    /// Tom Harte SingleStepTests/65x02 v1 JSON test case structure.
    /// Each <c>.json</c> file (00.json..ff.json) holds ~10000 cases for one opcode.
    /// Source: https://github.com/SingleStepTests/65x02
    /// </summary>
    public sealed class SingleStepTest6502
    {
        [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
        [JsonPropertyName("initial")] public CpuState6502 Initial { get; set; } = new();
        [JsonPropertyName("final")] public CpuState6502 Final { get; set; } = new();

        /// <summary>Cycle data: each entry is <c>[address, value, "read"|"write"]</c>.</summary>
        [JsonPropertyName("cycles")]
        public List<List<System.Text.Json.JsonElement>> Cycles { get; set; } = new();
    }

    /// <summary>6502 CPU state (registers + sparse RAM snapshot) for one test case.</summary>
    public sealed class CpuState6502
    {
        [JsonPropertyName("pc")] public int PC { get; set; }
        [JsonPropertyName("s")] public int S { get; set; }
        [JsonPropertyName("a")] public int A { get; set; }
        [JsonPropertyName("x")] public int X { get; set; }
        [JsonPropertyName("y")] public int Y { get; set; }
        [JsonPropertyName("p")] public int P { get; set; }

        /// <summary>RAM state: each entry is <c>[address, value]</c>.</summary>
        [JsonPropertyName("ram")]
        public List<List<int>> Ram { get; set; } = new();
    }

    /// <summary>Aggregated pass/fail counters for one opcode's run.</summary>
    public sealed class TestResults6502
    {
        public int TotalTests { get; set; }
        public int PassedTests { get; set; }
        public int FailedTests { get; set; }
        public List<string> Failures { get; } = new();

        // Cycle / bus-trace validation (only populated when the runner is asked to
        // validate the Tom Harte "cycles" array — the per-cycle bus activity).
        public int CycleCheckedTests { get; set; }
        public int CyclePassedTests { get; set; }
        public int CycleFailedTests { get; set; }
        public List<string> CycleFailures { get; } = new();

        public void RecordPass() => PassedTests++;

        public void AddFailure(string testName, string reason)
        {
            FailedTests++;
            if (Failures.Count < 20) Failures.Add(testName + ": " + reason);
        }

        public void RecordCyclePass() { CycleCheckedTests++; CyclePassedTests++; }

        public void AddCycleFailure(string testName, string reason)
        {
            CycleCheckedTests++;
            CycleFailedTests++;
            if (CycleFailures.Count < 20) CycleFailures.Add(testName + ": " + reason);
        }

        public override string ToString()
            => "Total: " + TotalTests + ", Passed: " + PassedTests + ", Failed: " + FailedTests
               + (CycleCheckedTests > 0
                    ? "  | Cycles: " + CyclePassedTests + "/" + CycleCheckedTests + " passed"
                    : string.Empty);
    }
}
