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
    /// <summary>Arguments for <c>pause</c> — suspend execution on the target thread.</summary>
    [DapWireType("Request")]
    public class PauseRequest
    {
        /// <summary>Thread to pause.</summary>
        [JsonPropertyName("threadId")]
        public int ThreadId { get; set; }
    }
}
