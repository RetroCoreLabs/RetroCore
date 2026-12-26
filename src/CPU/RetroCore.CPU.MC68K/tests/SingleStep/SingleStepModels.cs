// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace RetroCore.CPU.MC68K.Tests.SingleStep
{
    /// <summary>
    /// MC68000 CPU and memory state for TomHarte ProcessorTests format.
    /// </summary>
    public class SingleStepState
    {
        [JsonPropertyName("d0")]
        public uint d0 { get; set; }

        [JsonPropertyName("d1")]
        public uint d1 { get; set; }

        [JsonPropertyName("d2")]
        public uint d2 { get; set; }

        [JsonPropertyName("d3")]
        public uint d3 { get; set; }

        [JsonPropertyName("d4")]
        public uint d4 { get; set; }

        [JsonPropertyName("d5")]
        public uint d5 { get; set; }

        [JsonPropertyName("d6")]
        public uint d6 { get; set; }

        [JsonPropertyName("d7")]
        public uint d7 { get; set; }

        [JsonPropertyName("a0")]
        public uint a0 { get; set; }

        [JsonPropertyName("a1")]
        public uint a1 { get; set; }

        [JsonPropertyName("a2")]
        public uint a2 { get; set; }

        [JsonPropertyName("a3")]
        public uint a3 { get; set; }

        [JsonPropertyName("a4")]
        public uint a4 { get; set; }

        [JsonPropertyName("a5")]
        public uint a5 { get; set; }

        [JsonPropertyName("a6")]
        public uint a6 { get; set; }

        [JsonPropertyName("usp")]
        public uint usp { get; set; }

        [JsonPropertyName("ssp")]
        public uint ssp { get; set; }

        [JsonPropertyName("sr")]
        public ushort sr { get; set; }

        [JsonPropertyName("pc")]
        public uint pc { get; set; }

        [JsonPropertyName("prefetch")]
        public List<ushort>? prefetch { get; set; }

        [JsonPropertyName("ram")]
        public List<List<uint>>? ram { get; set; }
    }

    /// <summary>
    /// Single test case from TomHarte ProcessorTests.
    /// </summary>
    public class SingleStepTest
    {
        [JsonPropertyName("name")]
        public string name { get; set; } = "";

        [JsonPropertyName("initial")]
        public SingleStepState initial { get; set; } = new SingleStepState();

        [JsonPropertyName("final")]
        public SingleStepState final { get; set; } = new SingleStepState();

        [JsonPropertyName("length")]
        public int length { get; set; }

        [JsonPropertyName("transactions")]
        public List<List<object>>? transactions { get; set; }
    }
}
