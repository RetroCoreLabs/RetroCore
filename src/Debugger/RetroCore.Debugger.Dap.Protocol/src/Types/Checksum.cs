//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Types
{
    /// <summary>
    /// Checksum of a source file's content. Used by clients to detect when a
    /// breakpoint-bearing file has changed since compile time.
    /// </summary>
    [DapWireType("Type")]
    public class Checksum
    {
        /// <summary>Algorithm name (<c>"MD5"</c>, <c>"SHA1"</c>, <c>"SHA256"</c>, <c>"timestamp"</c>).</summary>
        [JsonPropertyName("algorithm")]
        public string Algorithm { get; set; } = "";

        /// <summary>Hex-encoded digest.</summary>
        [JsonPropertyName("checksum")]
        public string ChecksumValue { get; set; } = "";
    }
}
