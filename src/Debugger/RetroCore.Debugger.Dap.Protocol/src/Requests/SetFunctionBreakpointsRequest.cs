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

namespace RetroCore.Debugger.Dap.Protocol.Requests
{
    /// <summary>Arguments for <c>setFunctionBreakpoints</c>.</summary>
    [DapWireType("Request")]
    public class SetFunctionBreakpointsRequest
    {
        /// <summary>Function breakpoints to set (replaces any existing set).</summary>
        [JsonPropertyName("breakpoints")]
        public List<FunctionBreakpoint>? Breakpoints { get; set; }
    }
}
