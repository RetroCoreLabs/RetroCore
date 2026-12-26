//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Types
{
    /// <summary>A single execution thread in the debuggee.</summary>
    [DapWireType("Type")]
    public class Thread
    {
        /// <summary>Adapter-assigned stable id.</summary>
        [JsonPropertyName("id")]
        public int Id { get; set; }

        /// <summary>Human-readable name (<c>"main"</c>, <c>"worker #3"</c>, ...).</summary>
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";
    }
}
