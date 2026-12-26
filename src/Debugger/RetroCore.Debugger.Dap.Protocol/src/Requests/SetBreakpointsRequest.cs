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
    /// <summary>Arguments for <c>setBreakpoints</c> — set (replace) the source-line breakpoints in <see cref="Source"/>.</summary>
    [DapWireType("Request")]
    public class SetBreakpointsRequest
    {
        /// <summary>Source file the breakpoints apply to.</summary>
        [JsonPropertyName("source")]
        public Source Source { get; set; } = new Source();

        /// <summary>Desired breakpoints; replaces any existing set.</summary>
        [JsonPropertyName("breakpoints")]
        public List<SourceBreakpoint>? Breakpoints { get; set; }

        /// <summary>True if the source's content has changed since the previous set.</summary>
        [JsonPropertyName("sourceModified")]
        public bool? SourceModified { get; set; }
    }
}
