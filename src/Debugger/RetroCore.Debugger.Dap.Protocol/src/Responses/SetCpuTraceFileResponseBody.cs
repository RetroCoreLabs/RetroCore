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
    /// Body of the answer to <c>setCpuTraceFile</c> (RetroCore-custom): how things stand after
    /// the request.
    /// </summary>
    [DapWireType("Response")]
    public class SetCpuTraceFileResponseBody
    {
        /// <summary>True when the CPU has a trace file open.</summary>
        [JsonPropertyName("enabled")]
        public bool Enabled { get; set; }

        /// <summary>The open file, as it was given. Null when none is open.</summary>
        [JsonPropertyName("path")]
        public string? Path { get; set; }
    }
}
