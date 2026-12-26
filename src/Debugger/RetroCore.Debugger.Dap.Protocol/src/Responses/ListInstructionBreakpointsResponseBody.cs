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
    /// Body returned by <c>listInstructionBreakpoints</c> (RetroCore-custom).
    /// Reuses the standard <see cref="Breakpoint"/> type so clients already
    /// handling <c>setInstructionBreakpoints</c> results can render these too.
    /// </summary>
    [DapWireType("Response")]
    public class ListInstructionBreakpointsResponseBody
    {
        /// <summary>Authoritative list of installed instruction breakpoints.</summary>
        [JsonPropertyName("breakpoints")]
        public List<Breakpoint> Breakpoints { get; set; } = new List<Breakpoint>();
    }
}
