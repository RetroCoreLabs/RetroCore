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
    /// <summary>Body of the <c>terminated</c> event.</summary>
    [DapWireType("Event")]
    public class TerminatedEventBody
    {
        /// <summary>
        /// Client should re-launch the debug session when set — either a boolean
        /// or an adapter-specific config object per the DAP spec.
        /// </summary>
        [JsonPropertyName("restart")]
        public object? Restart { get; set; }
    }
}
