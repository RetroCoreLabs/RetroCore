//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Events
{
    /// <summary>Body of the <c>thread</c> event.</summary>
    [DapWireType("Event")]
    public class ThreadEventBody
    {
        /// <summary>Started or exited.</summary>
        [JsonPropertyName("reason")]
        public DapThreadEventReason Reason { get; set; }

        /// <summary>Thread id affected by the event.</summary>
        [JsonPropertyName("threadId")]
        public int ThreadId { get; set; }
    }
}
