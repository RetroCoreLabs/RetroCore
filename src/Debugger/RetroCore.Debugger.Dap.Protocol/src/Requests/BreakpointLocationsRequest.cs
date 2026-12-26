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
    /// <summary>Arguments for <c>breakpointLocations</c> — enumerate valid break lines in a source range.</summary>
    [DapWireType("Request")]
    public class BreakpointLocationsRequest
    {
        /// <summary>Source to inspect.</summary>
        [JsonPropertyName("source")]
        public Source Source { get; set; } = new Source();

        /// <summary>Start line.</summary>
        [JsonPropertyName("line")]
        public int Line { get; set; }

        /// <summary>Start column.</summary>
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
