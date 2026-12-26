//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Requests
{
    /// <summary>
    /// Arguments for <c>setCpuTracing</c> (RetroCore-custom). Controls
    /// <c>CpuBase.TracingEnabled</c> and optionally (re-)allocates the CPU's
    /// trace ring buffer. Omit <see cref="Enabled"/> to leave the master switch
    /// untouched; omit <see cref="RingCapacity"/> to leave the ring buffer
    /// unchanged; set <see cref="RingCapacity"/> to 0 to disable the ring.
    /// </summary>
    [DapWireType("Request")]
    public class SetCpuTracingRequest
    {
        /// <summary>New value for <c>CpuBase.TracingEnabled</c>. Omit to leave unchanged.</summary>
        [JsonPropertyName("enabled")]
        public bool? Enabled { get; set; }

        /// <summary>
        /// New ring-buffer capacity. Omit to leave the current buffer alone.
        /// Set to 0 to disable the ring. Set to a positive number to (re-)allocate.
        /// </summary>
        [JsonPropertyName("ringCapacity")]
        public int? RingCapacity { get; set; }

        /// <summary>
        /// Optional single-PC trace filter. When set, only the instruction fetched at
        /// this exact program counter is traced — across every sink (Opcodes logger,
        /// trace file, and ring buffer). Omit (or send null) to clear the filter and
        /// trace every instruction again; this mirrors the legacy CLI's
        /// <c>trace on &lt;pc&gt;</c> / <c>trace on</c> semantics. The response's
        /// <c>pcFilter</c> echoes the value actually in effect after the call.
        /// </summary>
        [JsonPropertyName("pcFilter")]
        public uint? PcFilter { get; set; }
    }
}
