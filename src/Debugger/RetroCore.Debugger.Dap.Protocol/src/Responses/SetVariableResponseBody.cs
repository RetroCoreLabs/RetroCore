//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Responses
{
    /// <summary>Body returned by <c>setVariable</c>.</summary>
    [DapWireType("Response")]
    public class SetVariableResponseBody
    {
        /// <summary>New value after the write.</summary>
        [JsonPropertyName("value")]
        public string Value { get; set; } = "";

        /// <summary>Type of the written value.</summary>
        [JsonPropertyName("type")]
        public string? Type { get; set; }

        /// <summary>New variables reference — non-zero if the replaced value is composite.</summary>
        [JsonPropertyName("variablesReference")]
        public int? VariablesReference { get; set; }

        /// <summary>Named-child count.</summary>
        [JsonPropertyName("namedVariables")]
        public int? NamedVariables { get; set; }

        /// <summary>Indexed-child count.</summary>
        [JsonPropertyName("indexedVariables")]
        public int? IndexedVariables { get; set; }

        /// <summary>Memory reference for the new value.</summary>
        [JsonPropertyName("memoryReference")]
        public string? MemoryReference { get; set; }
    }
}
