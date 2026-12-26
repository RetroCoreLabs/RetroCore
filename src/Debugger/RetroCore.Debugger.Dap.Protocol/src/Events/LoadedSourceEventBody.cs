//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;
using RetroCore.Debugger.Dap.Protocol.Types;

namespace RetroCore.Debugger.Dap.Protocol.Events
{
    /// <summary>Body of the <c>loadedSource</c> event.</summary>
    [DapWireType("Event")]
    public class LoadedSourceEventBody
    {
        /// <summary><c>"new"</c>, <c>"changed"</c>, or <c>"removed"</c>.</summary>
        [JsonPropertyName("reason")]
        public string Reason { get; set; } = "";

        /// <summary>The affected source.</summary>
        [JsonPropertyName("source")]
        public Source Source { get; set; } = new Source();
    }
}
