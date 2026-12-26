//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Requests
{
    /// <summary>Arguments for <c>next</c> — step over.</summary>
    [DapWireType("Request")]
    public class NextRequest
    {
        /// <summary>Thread to step.</summary>
        [JsonPropertyName("threadId")]
        public int ThreadId { get; set; }

        /// <summary>True — only step the target thread.</summary>
        [JsonPropertyName("singleThread")]
        public bool? SingleThread { get; set; }

        /// <summary>Step granularity (statement / line / instruction).</summary>
        [JsonPropertyName("granularity")]
        public SteppingGranularity? Granularity { get; set; }
    }
}
