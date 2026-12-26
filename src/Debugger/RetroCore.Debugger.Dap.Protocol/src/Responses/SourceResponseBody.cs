//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Responses
{
    /// <summary>Body returned by <c>source</c>.</summary>
    [DapWireType("Response")]
    public class SourceResponseBody
    {
        /// <summary>Source text.</summary>
        [JsonPropertyName("content")]
        public string Content { get; set; } = "";

        /// <summary>MIME type (e.g., <c>"text/plain"</c>, <c>"text/x-c"</c>).</summary>
        [JsonPropertyName("mimeType")]
        public string? MimeType { get; set; }
    }
}
