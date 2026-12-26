//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Types
{
    /// <summary>
    /// One CPU trace ring entry as returned by <c>getCpuTraceRing</c>
    /// (RetroCore-custom). Mirrors <c>CpuBase.ExecutionTrace</c> on the wire
    /// — the pre-formatted <see cref="Text"/> column is the main render
    /// target; <see cref="Pc"/> / <see cref="OpCode"/> / <see cref="OpCodeName"/>
    /// are cheap extras for clients that want to filter.
    /// </summary>
    [DapWireType("Type")]
    public class TraceRingEntry
    {
        /// <summary>Program counter at which the instruction was fetched.</summary>
        [JsonPropertyName("pc")]
        public uint Pc { get; set; }

        /// <summary>Opcode word fetched at <see cref="Pc"/> (low byte only for 8-bit CPUs).</summary>
        [JsonPropertyName("opCode")]
        public uint OpCode { get; set; }

        /// <summary>Raw mnemonic token (may be empty).</summary>
        [JsonPropertyName("opCodeName")]
        public string OpCodeName { get; set; } = "";

        /// <summary>Pre-formatted trace line as produced by the bound tracer.</summary>
        [JsonPropertyName("text")]
        public string Text { get; set; } = "";
    }
}
