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
    /// <summary>Body of the <c>progressStart</c> event.</summary>
    [DapWireType("Event")]
    public class ProgressStartEventBody
    {
        /// <summary>Progress identifier — used by <c>progressUpdate</c> / <c>progressEnd</c>.</summary>
        [JsonPropertyName("progressId")]
        public string ProgressId { get; set; } = "";

        /// <summary>Title shown in the progress UI.</summary>
        [JsonPropertyName("title")]
        public string Title { get; set; } = "";

        /// <summary>Seq number of the request this progress tracks, if any.</summary>
        [JsonPropertyName("requestId")]
        public int? RequestId { get; set; }

        /// <summary>True — client may offer a cancel button.</summary>
        [JsonPropertyName("cancellable")]
        public bool? Cancellable { get; set; }

        /// <summary>Initial status message.</summary>
        [JsonPropertyName("message")]
        public string? Message { get; set; }

        /// <summary>Initial percent complete (0–100).</summary>
        [JsonPropertyName("percentage")]
        public double? Percentage { get; set; }
    }
}
