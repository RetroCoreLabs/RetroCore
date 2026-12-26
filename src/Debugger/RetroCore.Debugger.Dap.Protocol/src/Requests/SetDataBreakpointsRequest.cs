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
    /// <summary>Arguments for <c>setDataBreakpoints</c> (watchpoints).</summary>
    [DapWireType("Request")]
    public class SetDataBreakpointsRequest
    {
        /// <summary>Watchpoints to set (replaces any existing set).</summary>
        [JsonPropertyName("breakpoints")]
        public List<DataBreakpoint>? Breakpoints { get; set; }
    }
}
