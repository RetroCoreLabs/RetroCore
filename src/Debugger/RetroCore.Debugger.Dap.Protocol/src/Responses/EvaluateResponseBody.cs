//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;
using RetroCore.Debugger.Dap.Protocol.Types;

namespace RetroCore.Debugger.Dap.Protocol.Responses
{
    /// <summary>Body returned by <c>evaluate</c>.</summary>
    [DapWireType("Response")]
    public class EvaluateResponseBody
    {
        /// <summary>Evaluation result (formatted string).</summary>
        [JsonPropertyName("result")]
        public string Result { get; set; } = "";

        /// <summary>Result type.</summary>
        [JsonPropertyName("type")]
        public string? Type { get; set; }

        /// <summary>UI hints.</summary>
        [JsonPropertyName("presentationHint")]
        public VariablePresentationHint? PresentationHint { get; set; }

        /// <summary>Non-zero if the result has expandable children.</summary>
        [JsonPropertyName("variablesReference")]
        public int VariablesReference { get; set; }

        /// <summary>Named-child count.</summary>
        [JsonPropertyName("namedVariables")]
        public int? NamedVariables { get; set; }

        /// <summary>Indexed-child count.</summary>
        [JsonPropertyName("indexedVariables")]
        public int? IndexedVariables { get; set; }

        /// <summary>Memory reference.</summary>
        [JsonPropertyName("memoryReference")]
        public string? MemoryReference { get; set; }
    }
}
