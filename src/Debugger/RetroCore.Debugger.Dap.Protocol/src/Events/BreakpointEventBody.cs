//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Serialization;
using RetroCore.Debugger.Dap.Protocol.Types;

namespace RetroCore.Debugger.Dap.Protocol.Events
{
    /// <summary>Body of the <c>breakpoint</c> event.</summary>
    [DapWireType("Event")]
    public class BreakpointEventBody
    {
        /// <summary>New, changed, or removed.</summary>
        [JsonPropertyName("reason")]
        public DapBreakpointEventReason Reason { get; set; }

        /// <summary>Updated breakpoint state.</summary>
        [JsonPropertyName("breakpoint")]
        public Breakpoint Breakpoint { get; set; } = new Breakpoint();
    }
}
