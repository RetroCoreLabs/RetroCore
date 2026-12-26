//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Serialization;
using RetroCore.Debugger.Dap.Protocol.Types;

namespace RetroCore.Debugger.Dap.Protocol.Requests
{
    /// <summary>Arguments for <c>variables</c> — fetch members of a scope or composite variable.</summary>
    [DapWireType("Request")]
    public class VariablesRequest
    {
        /// <summary>Scope / composite variable reference.</summary>
        [JsonPropertyName("variablesReference")]
        public int VariablesReference { get; set; }

        /// <summary>Subset of members to return (indexed / named / none).</summary>
        [JsonPropertyName("filter")]
        public DapVariableFilter Filter { get; set; }

        /// <summary>Zero-based start index (paging).</summary>
        [JsonPropertyName("start")]
        public int? Start { get; set; }

        /// <summary>Maximum number of members to return.</summary>
        [JsonPropertyName("count")]
        public int? Count { get; set; }

        /// <summary>Value formatting options.</summary>
        [JsonPropertyName("format")]
        public ValueFormat? Format { get; set; }
    }
}
