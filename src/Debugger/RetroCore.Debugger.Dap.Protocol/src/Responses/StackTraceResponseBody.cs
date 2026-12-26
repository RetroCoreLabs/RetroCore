//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;
using RetroCore.Debugger.Dap.Protocol.Types;

namespace RetroCore.Debugger.Dap.Protocol.Responses
{
    /// <summary>Body returned by <c>stackTrace</c>.</summary>
    [DapWireType("Response")]
    public class StackTraceResponseBody
    {
        /// <summary>Frames in the requested range.</summary>
        [JsonPropertyName("stackFrames")]
        public List<StackFrame> StackFrames { get; set; } = new List<StackFrame>();

        /// <summary>Total frame count (for paging UIs). -1 = unknown / delayed loading.</summary>
        [JsonPropertyName("totalFrames")]
        public int? TotalFrames { get; set; }
    }
}
