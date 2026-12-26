//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Types
{
    /// <summary>
    /// Per-filter options for <c>setExceptionBreakpoints</c> — attaches a
    /// condition expression to a specific exception filter id.
    /// </summary>
    [DapWireType("Type")]
    public class ExceptionFilterOptions
    {
        /// <summary>Filter id (from <c>Capabilities.ExceptionBreakpointFilters[].Filter</c>).</summary>
        [JsonPropertyName("filterId")]
        public string FilterId { get; set; } = "";

        /// <summary>Optional condition expression.</summary>
        [JsonPropertyName("condition")]
        public string? Condition { get; set; }
    }
}
