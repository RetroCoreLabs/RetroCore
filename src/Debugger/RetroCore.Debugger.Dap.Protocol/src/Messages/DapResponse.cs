//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Messages
{
    /// <summary>
    /// Server-to-client response to a <see cref="DapRequest"/>. The
    /// <see cref="RequestSeq"/> field correlates back to the originating request's
    /// <see cref="DapMessage.Seq"/>.
    /// </summary>
    public class DapResponse : DapMessage
    {
        /// <summary>Default constructor — sets <see cref="DapMessage.Type"/> to <c>"response"</c>.</summary>
        public DapResponse()
        {
            Type = "response";
        }

        /// <summary>Sequence number of the originating request.</summary>
        [JsonPropertyName("request_seq")]
        public int RequestSeq { get; set; }

        /// <summary>Indicates whether the request succeeded.</summary>
        [JsonPropertyName("success")]
        public bool Success { get; set; }

        /// <summary>The command name the response refers to (mirrors the request).</summary>
        [JsonPropertyName("command")]
        public string Command { get; set; } = "";

        /// <summary>
        /// Short, human-readable error message when <see cref="Success"/> is false.
        /// May contain structured <c>{reason}</c> placeholders per the DAP spec.
        /// </summary>
        [JsonPropertyName("message")]
        public string? Message { get; set; }

        /// <summary>
        /// Command-specific response body. Concrete body types live under
        /// <c>Responses/</c>; consumers cast as needed.
        /// </summary>
        [JsonPropertyName("body")]
        public object? Body { get; set; }
    }
}
