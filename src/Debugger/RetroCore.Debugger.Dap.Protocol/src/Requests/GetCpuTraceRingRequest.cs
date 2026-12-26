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
    /// Arguments for <c>getCpuTraceRing</c> (RetroCore-custom). Returns a
    /// snapshot of the CPU's trace ring buffer. No effect on CPU state.
    /// </summary>
    [DapWireType("Request")]
    public class GetCpuTraceRingRequest
    {
        /// <summary>
        /// Maximum number of most-recent entries to return. Omit or set to 0
        /// to return every retained entry (bounded by the ring capacity).
        /// </summary>
        [JsonPropertyName("maxEntries")]
        public int? MaxEntries { get; set; }
    }
}
