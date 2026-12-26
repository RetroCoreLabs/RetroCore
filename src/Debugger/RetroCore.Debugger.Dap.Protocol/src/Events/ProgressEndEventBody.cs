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
    /// <summary>Body of the <c>progressEnd</c> event.</summary>
    [DapWireType("Event")]
    public class ProgressEndEventBody
    {
        /// <summary>Progress id.</summary>
        [JsonPropertyName("progressId")]
        public string ProgressId { get; set; } = "";

        /// <summary>Final message, if any.</summary>
        [JsonPropertyName("message")]
        public string? Message { get; set; }
    }
}
