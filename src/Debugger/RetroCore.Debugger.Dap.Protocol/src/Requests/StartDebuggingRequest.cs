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
    /// Arguments for the reverse request <c>startDebugging</c> — adapter asks the
    /// client to start an additional debug session (e.g., for a child process).
    /// </summary>
    [DapWireType("Request")]
    public class StartDebuggingRequest
    {
        /// <summary>Launch / attach configuration for the child session (adapter-specific shape).</summary>
        [JsonPropertyName("configuration")]
        public object? Configuration { get; set; }

        /// <summary><c>"launch"</c> or <c>"attach"</c>.</summary>
        [JsonPropertyName("request")]
        public string Request { get; set; } = "launch";
    }
}
