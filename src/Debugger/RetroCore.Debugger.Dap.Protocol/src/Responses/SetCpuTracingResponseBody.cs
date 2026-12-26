//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Responses
{
    /// <summary>
    /// Body returned by <c>setCpuTracing</c> (RetroCore-custom). Reports the
    /// state the CPU is in after the request was processed, so clients have
    /// a single place to render "tracing: on, ring 1024 entries" without a
    /// follow-up query.
    /// </summary>
    [DapWireType("Response")]
    public class SetCpuTracingResponseBody
    {
        /// <summary>Current <c>CpuBase.TracingEnabled</c> value.</summary>
        [JsonPropertyName("enabled")]
        public bool Enabled { get; set; }

        /// <summary>True when the CPU has an allocated trace ring buffer.</summary>
        [JsonPropertyName("ringEnabled")]
        public bool RingEnabled { get; set; }

        /// <summary>Current ring-buffer capacity (0 when the ring is disabled).</summary>
        [JsonPropertyName("ringCapacity")]
        public int RingCapacity { get; set; }

        /// <summary>PC filter the adapter actually applied — or null if the adapter doesn't support filtering.</summary>
        [JsonPropertyName("pcFilter")]
        public uint? PcFilter { get; set; }
    }
}
