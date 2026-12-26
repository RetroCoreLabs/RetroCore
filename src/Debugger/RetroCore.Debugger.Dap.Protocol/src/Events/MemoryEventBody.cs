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
    /// <summary>Body of the <c>memory</c> event — signals memory changed in a region the client is watching.</summary>
    [DapWireType("Event")]
    public class MemoryEventBody
    {
        /// <summary>Reference (variable handle or instruction reference) identifying the memory region.</summary>
        [JsonPropertyName("memoryReference")]
        public string MemoryReference { get; set; } = "";

        /// <summary>Signed byte offset from the reference where the change began.</summary>
        [JsonPropertyName("offset")]
        public int Offset { get; set; }

        /// <summary>Number of bytes that changed.</summary>
        [JsonPropertyName("count")]
        public int Count { get; set; }
    }
}
