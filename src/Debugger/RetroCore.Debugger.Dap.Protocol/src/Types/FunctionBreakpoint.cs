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
    /// <summary>Symbol/function breakpoint request DTO.</summary>
    [DapWireType("Type")]
    public class FunctionBreakpoint
    {
        /// <summary>Function symbol to break on.</summary>
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        /// <summary>Conditional expression.</summary>
        [JsonPropertyName("condition")]
        public string? Condition { get; set; }

        /// <summary>Hit-count expression.</summary>
        [JsonPropertyName("hitCondition")]
        public string? HitCondition { get; set; }
    }
}
