//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Requests
{
    /// <summary>
    /// Arguments for <c>cancel</c> — attempt to cancel an in-flight request or
    /// progress operation. Either <see cref="RequestId"/> or <see cref="ProgressId"/>
    /// must be set.
    /// </summary>
    [DapWireType("Request")]
    public class CancelRequest
    {
        /// <summary>Sequence number of a request to cancel.</summary>
        [JsonPropertyName("requestId")]
        public int? RequestId { get; set; }

        /// <summary>Id of a progress operation to cancel.</summary>
        [JsonPropertyName("progressId")]
        public string? ProgressId { get; set; }
    }
}
