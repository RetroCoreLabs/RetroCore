//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Responses
{
    /// <summary>Body returned by <c>breakpointLocations</c>.</summary>
    [DapWireType("Response")]
    public class BreakpointLocationsResponseBody
    {
        /// <summary>Valid break locations inside the requested source range.</summary>
        [JsonPropertyName("breakpoints")]
        public List<BreakpointLocation> Breakpoints { get; set; } = new List<BreakpointLocation>();
    }

    /// <summary>One valid break location.</summary>
    public class BreakpointLocation
    {
        /// <summary>Line.</summary>
        [JsonPropertyName("line")]
        public int Line { get; set; }

        /// <summary>Column.</summary>
        [JsonPropertyName("column")]
        public int? Column { get; set; }

        /// <summary>Inclusive end line.</summary>
        [JsonPropertyName("endLine")]
        public int? EndLine { get; set; }

        /// <summary>Inclusive end column.</summary>
        [JsonPropertyName("endColumn")]
        public int? EndColumn { get; set; }
    }
}
