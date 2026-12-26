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
    /// <summary>Arguments for <c>terminate</c> — gracefully kill the debuggee.</summary>
    [DapWireType("Request")]
    public class TerminateRequest
    {
        /// <summary>True — termination is a prelude to a restart.</summary>
        [JsonPropertyName("restart")]
        public bool? Restart { get; set; }
    }
}
