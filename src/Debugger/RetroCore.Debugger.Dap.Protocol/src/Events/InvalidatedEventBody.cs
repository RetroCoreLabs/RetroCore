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
    /// <summary>Body of the <c>invalidated</c> event.</summary>
    [DapWireType("Event")]
    public class InvalidatedEventBody
    {
        /// <summary>Areas the client should refresh.</summary>
        [JsonPropertyName("areas")]
        public List<DapInvalidatedArea>? Areas { get; set; }

        /// <summary>Restrict invalidation to a specific thread.</summary>
        [JsonPropertyName("threadId")]
        public int? ThreadId { get; set; }

        /// <summary>Restrict invalidation to a specific stack frame.</summary>
        [JsonPropertyName("stackFrameId")]
        public int? StackFrameId { get; set; }
    }
}
