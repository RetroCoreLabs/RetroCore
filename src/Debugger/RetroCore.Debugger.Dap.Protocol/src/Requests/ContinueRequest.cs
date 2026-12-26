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
    /// <summary>Arguments for <c>continue</c> — resume execution.</summary>
    [DapWireType("Request")]
    public class ContinueRequest
    {
        /// <summary>Thread to resume.</summary>
        [JsonPropertyName("threadId")]
        public int ThreadId { get; set; }

        /// <summary>True — resume only <see cref="ThreadId"/>, leave other threads paused.</summary>
        [JsonPropertyName("singleThread")]
        public bool? SingleThread { get; set; }
    }
}
