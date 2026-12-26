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
    /// <summary>Arguments for <c>restartFrame</c> — re-execute from a specific stack frame.</summary>
    [DapWireType("Request")]
    public class RestartFrameRequest
    {
        /// <summary>Frame id to restart from.</summary>
        [JsonPropertyName("frameId")]
        public int FrameId { get; set; }
    }
}
