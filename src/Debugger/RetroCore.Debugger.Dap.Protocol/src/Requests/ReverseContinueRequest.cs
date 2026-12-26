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
    /// <summary>Arguments for <c>reverseContinue</c> — run backwards until breakpoint or start.</summary>
    [DapWireType("Request")]
    public class ReverseContinueRequest
    {
        /// <summary>Thread to reverse-run.</summary>
        [JsonPropertyName("threadId")]
        public int ThreadId { get; set; }

        /// <summary>True — only reverse-run the target thread.</summary>
        [JsonPropertyName("singleThread")]
        public bool? SingleThread { get; set; }
    }
}
