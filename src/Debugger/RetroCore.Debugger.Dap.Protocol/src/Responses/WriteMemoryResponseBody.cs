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
    /// <summary>Body returned by <c>writeMemory</c>.</summary>
    [DapWireType("Response")]
    public class WriteMemoryResponseBody
    {
        /// <summary>Byte offset where the adapter actually began writing.</summary>
        [JsonPropertyName("offset")]
        public int? Offset { get; set; }

        /// <summary>Number of bytes actually written.</summary>
        [JsonPropertyName("bytesWritten")]
        public int? BytesWritten { get; set; }
    }
}
