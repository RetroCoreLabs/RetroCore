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
    /// <summary>Arguments for <c>restart</c> — restart the debuggee in place.</summary>
    [DapWireType("Request")]
    public class RestartRequest
    {
        /// <summary>The latest launch or attach settings of the client.</summary>
        [JsonPropertyName("arguments")]
        public LaunchRequest? Arguments { get; set; }
    }
}
