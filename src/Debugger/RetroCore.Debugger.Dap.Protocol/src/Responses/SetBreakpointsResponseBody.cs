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
    /// <summary>
    /// Body returned by <c>setBreakpoints</c>, <c>setFunctionBreakpoints</c>,
    /// <c>setInstructionBreakpoints</c>, and <c>setDataBreakpoints</c> — the
    /// resolved/verified breakpoint list in the same order the request supplied.
    /// </summary>
    [DapWireType("Response")]
    public class SetBreakpointsResponseBody
    {
        /// <summary>Resolved breakpoints, in request order.</summary>
        [JsonPropertyName("breakpoints")]
        public List<Breakpoint> Breakpoints { get; set; } = new List<Breakpoint>();
    }
}
