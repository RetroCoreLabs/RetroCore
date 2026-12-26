//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Events
{
    /// <summary>Body of the <c>process</c> event — debuggee process details.</summary>
    [DapWireType("Event")]
    public class ProcessEventBody
    {
        /// <summary>Process name / command line.</summary>
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        /// <summary>OS process id, when applicable.</summary>
        [JsonPropertyName("systemProcessId")]
        public int? SystemProcessId { get; set; }

        /// <summary>True — the process runs in the same OS as the adapter.</summary>
        [JsonPropertyName("isLocalProcess")]
        public bool? IsLocalProcess { get; set; }

        /// <summary>How the process was started (<c>"launch"</c>, <c>"attach"</c>, <c>"attachForSuspendedLaunch"</c>).</summary>
        [JsonPropertyName("startMethod")]
        public string? StartMethod { get; set; }

        /// <summary>Native pointer size in bytes — informs variable display.</summary>
        [JsonPropertyName("pointerSize")]
        public int? PointerSize { get; set; }
    }
}
