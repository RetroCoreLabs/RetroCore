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
    /// <summary>Arguments for <c>scopes</c> — list the variable scopes visible in a frame.</summary>
    [DapWireType("Request")]
    public class ScopesRequest
    {
        /// <summary>Frame id returned by <c>stackTrace</c>.</summary>
        [JsonPropertyName("frameId")]
        public int FrameId { get; set; }
    }
}
