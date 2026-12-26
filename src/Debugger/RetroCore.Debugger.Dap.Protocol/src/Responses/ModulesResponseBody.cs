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
    /// <summary>Body returned by <c>modules</c>.</summary>
    [DapWireType("Response")]
    public class ModulesResponseBody
    {
        /// <summary>Modules in the requested range.</summary>
        [JsonPropertyName("modules")]
        public List<Module> Modules { get; set; } = new List<Module>();

        /// <summary>Total module count (for paged UIs).</summary>
        [JsonPropertyName("totalModules")]
        public int? TotalModules { get; set; }
    }
}
