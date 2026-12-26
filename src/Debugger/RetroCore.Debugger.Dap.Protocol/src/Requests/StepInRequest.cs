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
    /// <summary>Arguments for <c>stepIn</c> — step into call.</summary>
    [DapWireType("Request")]
    public class StepInRequest
    {
        /// <summary>Thread to step.</summary>
        [JsonPropertyName("threadId")]
        public int ThreadId { get; set; }

        /// <summary>True — only step the target thread.</summary>
        [JsonPropertyName("singleThread")]
        public bool? SingleThread { get; set; }

        /// <summary>Specific target id from <c>stepInTargets</c>.</summary>
        [JsonPropertyName("targetId")]
        public int? TargetId { get; set; }

        /// <summary>Step granularity.</summary>
        [JsonPropertyName("granularity")]
        public SteppingGranularity? Granularity { get; set; }
    }
}
