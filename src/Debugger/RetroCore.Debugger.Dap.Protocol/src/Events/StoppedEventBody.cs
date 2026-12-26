//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Events
{
    /// <summary>Body of the <c>stopped</c> event.</summary>
    [DapWireType("Event")]
    public class StoppedEventBody
    {
        /// <summary>Stop reason (breakpoint / step / pause / exception / ...).</summary>
        [JsonPropertyName("reason")]
        public DapStopReason Reason { get; set; }

        /// <summary>Human-readable description of the reason (e.g., exception message).</summary>
        [JsonPropertyName("description")]
        public string? Description { get; set; }

        /// <summary>Thread that stopped.</summary>
        [JsonPropertyName("threadId")]
        public int? ThreadId { get; set; }

        /// <summary>True — client should not shift UI focus to this stop event.</summary>
        [JsonPropertyName("preserveFocusHint")]
        public bool? PreserveFocusHint { get; set; }

        /// <summary>Extra adapter-specific text (shown in tooltip / status).</summary>
        [JsonPropertyName("text")]
        public string? Text { get; set; }

        /// <summary>True — all threads are also stopped (typical for emulators).</summary>
        [JsonPropertyName("allThreadsStopped")]
        public bool? AllThreadsStopped { get; set; }

        /// <summary>IDs of breakpoints that were hit, if <see cref="Reason"/> is <c>Breakpoint</c>.</summary>
        [JsonPropertyName("hitBreakpointIds")]
        public List<int>? HitBreakpointIds { get; set; }
    }
}
