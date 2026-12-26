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
    /// <summary>Body of the <c>progressUpdate</c> event.</summary>
    [DapWireType("Event")]
    public class ProgressUpdateEventBody
    {
        /// <summary>Progress id (matching the earlier <c>progressStart</c>).</summary>
        [JsonPropertyName("progressId")]
        public string ProgressId { get; set; } = "";

        /// <summary>Updated status message.</summary>
        [JsonPropertyName("message")]
        public string? Message { get; set; }

        /// <summary>Updated percent complete.</summary>
        [JsonPropertyName("percentage")]
        public double? Percentage { get; set; }
    }
}
