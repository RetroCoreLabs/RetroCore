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
    /// <summary>Arguments for <c>goto</c> — move the PC to a new location.</summary>
    [DapWireType("Request")]
    public class GotoRequest
    {
        /// <summary>Thread whose PC is being moved.</summary>
        [JsonPropertyName("threadId")]
        public int ThreadId { get; set; }

        /// <summary>Target id from <c>gotoTargets</c>.</summary>
        [JsonPropertyName("targetId")]
        public int TargetId { get; set; }
    }
}
