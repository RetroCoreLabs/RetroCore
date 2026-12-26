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
    /// <summary>Arguments for <c>readMemory</c> — fetch raw memory bytes.</summary>
    [DapWireType("Request")]
    public class ReadMemoryRequest
    {
        /// <summary>
        /// Base address — hex-formatted address, variable name, or instruction reference.
        /// The <c>libdap</c> extension: prefix with <c>phys:</c> to force physical-space lookup.
        /// </summary>
        [JsonPropertyName("memoryReference")]
        public string MemoryReference { get; set; } = "";

        /// <summary>Signed byte offset from <see cref="MemoryReference"/>.</summary>
        [JsonPropertyName("offset")]
        public int? Offset { get; set; }

        /// <summary>Number of bytes to read.</summary>
        [JsonPropertyName("count")]
        public int Count { get; set; }

        /// <summary>
        /// Program Interrupt Level (libdap extension) for ND-100 PIL-scoped
        /// reads. Wire encoding: optional <c>@N</c> suffix on
        /// <see cref="MemoryReference"/>, or this structured field. -1 = current PIL.
        /// </summary>
        [JsonPropertyName("pil")]
        public sbyte Pil { get; set; } = -1;
    }
}
