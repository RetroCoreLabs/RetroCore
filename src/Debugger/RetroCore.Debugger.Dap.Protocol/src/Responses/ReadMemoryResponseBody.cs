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
    /// <summary>Body returned by <c>readMemory</c>.</summary>
    [DapWireType("Response")]
    public class ReadMemoryResponseBody
    {
        /// <summary>Hex-formatted address of the first byte returned.</summary>
        [JsonPropertyName("address")]
        public string Address { get; set; } = "";

        /// <summary>Count of unreadable bytes encountered after the returned data.</summary>
        [JsonPropertyName("unreadableBytes")]
        public int? UnreadableBytes { get; set; }

        /// <summary>Base64-encoded bytes.</summary>
        [JsonPropertyName("data")]
        public string? Data { get; set; }
    }
}
