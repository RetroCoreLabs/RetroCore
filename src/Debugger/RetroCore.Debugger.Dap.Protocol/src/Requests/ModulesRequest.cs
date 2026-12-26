//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Requests
{
    /// <summary>Arguments for <c>modules</c>.</summary>
    [DapWireType("Request")]
    public class ModulesRequest
    {
        /// <summary>Index of the first module to return (paging).</summary>
        [JsonPropertyName("startModule")]
        public int? StartModule { get; set; }

        /// <summary>Maximum number of modules to return.</summary>
        [JsonPropertyName("moduleCount")]
        public int? ModuleCount { get; set; }
    }
}
