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
    /// <summary>Arguments for <c>writeMemory</c> — write raw memory bytes.</summary>
    [DapWireType("Request")]
    public class WriteMemoryRequest
    {
        /// <summary>Base address (see <see cref="ReadMemoryRequest.MemoryReference"/> for format).</summary>
        [JsonPropertyName("memoryReference")]
        public string MemoryReference { get; set; } = "";

        /// <summary>Signed byte offset.</summary>
        [JsonPropertyName("offset")]
        public int? Offset { get; set; }

        /// <summary>True — allow partial write when <see cref="Data"/> overruns the writable region.</summary>
        [JsonPropertyName("allowPartial")]
        public bool? AllowPartial { get; set; }

        /// <summary>Base64-encoded bytes to write.</summary>
        [JsonPropertyName("data")]
        public string Data { get; set; } = "";

        /// <summary>
        /// Program Interrupt Level (libdap extension) for ND-100 PIL-scoped
        /// writes. Wire encoding: optional <c>@N</c> suffix on
        /// <see cref="MemoryReference"/>, or this structured field. -1 = current PIL.
        /// </summary>
        [JsonPropertyName("pil")]
        public sbyte Pil { get; set; } = -1;
    }
}
