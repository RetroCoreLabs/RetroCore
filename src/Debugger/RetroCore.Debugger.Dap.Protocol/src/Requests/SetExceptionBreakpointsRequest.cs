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
    /// <summary>Arguments for <c>setExceptionBreakpoints</c>.</summary>
    [DapWireType("Request")]
    public class SetExceptionBreakpointsRequest
    {
        /// <summary>IDs of filters the client wants active (from <c>Capabilities.ExceptionBreakpointFilters</c>).</summary>
        [JsonPropertyName("filters")]
        public List<string>? Filters { get; set; }

        /// <summary>Per-filter options with conditions (requires <c>supportsExceptionFilterOptions</c>).</summary>
        [JsonPropertyName("filterOptions")]
        public List<ExceptionFilterOptions>? FilterOptions { get; set; }

        /// <summary>Path-hierarchy exception options (requires <c>supportsExceptionOptions</c>).</summary>
        [JsonPropertyName("exceptionOptions")]
        public List<ExceptionOptions>? ExceptionOptions { get; set; }
    }
}
