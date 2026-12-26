//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;
using RetroCore.Debugger.Dap.Protocol.Types;

namespace RetroCore.Debugger.Dap.Protocol.Responses
{
    /// <summary>
    /// Body returned by <c>getCpuTraceRing</c> (RetroCore-custom). Entries are
    /// oldest-first; <see cref="Header"/> is the per-CPU column-layout
    /// description (may be empty).
    /// </summary>
    [DapWireType("Response")]
    public class GetCpuTraceRingResponseBody
    {
        /// <summary>Per-CPU header line describing the <see cref="TraceRingEntry.Text"/> column layout.</summary>
        [JsonPropertyName("header")]
        public string Header { get; set; } = "";

        /// <summary>Current ring-buffer capacity (0 when disabled).</summary>
        [JsonPropertyName("ringCapacity")]
        public int RingCapacity { get; set; }

        /// <summary>Total instructions executed by the CPU — same counter <c>CpuBase.TotalInstructionsExecuted</c> reports.</summary>
        [JsonPropertyName("totalInstructionsExecuted")]
        public ulong TotalInstructionsExecuted { get; set; }

        /// <summary>Snapshot of the most-recent retained entries, oldest-first.</summary>
        [JsonPropertyName("entries")]
        public List<TraceRingEntry> Entries { get; set; } = new List<TraceRingEntry>();
    }
}
