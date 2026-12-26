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
    /// <summary>Body the client returns after handling <c>runInTerminal</c>.</summary>
    [DapWireType("Response")]
    public class RunInTerminalResponseBody
    {
        /// <summary>OS process id of the spawned command.</summary>
        [JsonPropertyName("processId")]
        public int? ProcessId { get; set; }

        /// <summary>OS process id of the terminal shell itself.</summary>
        [JsonPropertyName("shellProcessId")]
        public int? ShellProcessId { get; set; }
    }
}
