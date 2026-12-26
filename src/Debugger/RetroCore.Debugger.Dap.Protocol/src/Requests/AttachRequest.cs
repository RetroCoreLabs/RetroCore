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
    /// <summary>Arguments for <c>attach</c> — hook into an already-running debuggee.</summary>
    [DapWireType("Request")]
    public class AttachRequest
    {
        /// <summary>OS process id to attach to.</summary>
        [JsonPropertyName("processId")]
        public int? ProcessId { get; set; }

        /// <summary>Hostname or IP of a remote debuggee.</summary>
        [JsonPropertyName("address")]
        public string? Address { get; set; }

        /// <summary>Port of a remote debuggee.</summary>
        [JsonPropertyName("port")]
        public int? Port { get; set; }
    }
}
