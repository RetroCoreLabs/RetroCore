//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;
using RetroCore.Debugger.Dap.Protocol.Types;

namespace RetroCore.Debugger.Dap.Protocol.Requests
{
    /// <summary>Arguments for <c>stackTrace</c> — fetch frames for a thread.</summary>
    [DapWireType("Request")]
    public class StackTraceRequest
    {
        /// <summary>Thread to query.</summary>
        [JsonPropertyName("threadId")]
        public int ThreadId { get; set; }

        /// <summary>Index of the first frame to return (paging).</summary>
        [JsonPropertyName("startFrame")]
        public int? StartFrame { get; set; }

        /// <summary>Maximum number of frames to return.</summary>
        [JsonPropertyName("levels")]
        public int? Levels { get; set; }

        /// <summary>Formatting options.</summary>
        [JsonPropertyName("format")]
        public StackFrameFormat? Format { get; set; }
    }
}
