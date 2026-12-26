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
    /// <summary>Arguments for <c>disconnect</c> — tear down the debug session.</summary>
    [DapWireType("Request")]
    public class DisconnectRequest
    {
        /// <summary>True — kill the debuggee on disconnect.</summary>
        [JsonPropertyName("terminateDebuggee")]
        public bool? TerminateDebuggee { get; set; }

        /// <summary>True — disconnect is a prelude to a restart.</summary>
        [JsonPropertyName("restart")]
        public bool? Restart { get; set; }

        /// <summary>True — leave the debuggee paused (not terminated, not resumed).</summary>
        [JsonPropertyName("suspendDebuggee")]
        public bool? SuspendDebuggee { get; set; }
    }
}
