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
    /// A single variable as returned by the <c>variables</c> request. Nesting is
    /// represented by <see cref="VariablesReference"/> — a non-zero value means
    /// the variable has expandable children the client can fetch by calling
    /// <c>variables</c> again with that reference.
    /// </summary>
    [DapWireType("Type")]
    public class Variable
    {
        /// <summary>Variable name as shown in the UI.</summary>
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        /// <summary>Formatted value (hex / decimal / string, per current value-format settings).</summary>
        [JsonPropertyName("value")]
        public string Value { get; set; } = "";

        /// <summary>Type name (C type, register width, etc.) — shown when <c>supportsVariableType</c>.</summary>
        [JsonPropertyName("type")]
        public string? Type { get; set; }

        /// <summary>
        /// What the variable is, in words; for a CPU register the text of its declaration. Not part of
        /// the Debug Adapter Protocol: a client that does not know it passes over it.
        /// </summary>
        [JsonPropertyName("description")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Description { get; set; }

        /// <summary>Optional UI rendering hints.</summary>
        [JsonPropertyName("presentationHint")]
        public VariablePresentationHint? PresentationHint { get; set; }

        /// <summary>Expression that evaluates to this variable's value — used as the default in the watch window.</summary>
        [JsonPropertyName("evaluateName")]
        public string? EvaluateName { get; set; }

        /// <summary>Non-zero = has expandable children; zero = atomic.</summary>
        [JsonPropertyName("variablesReference")]
        public int VariablesReference { get; set; }

        /// <summary>Named-child count for paged inspection.</summary>
        [JsonPropertyName("namedVariables")]
        public int? NamedVariables { get; set; }

        /// <summary>Indexed-child count for paged inspection.</summary>
        [JsonPropertyName("indexedVariables")]
        public int? IndexedVariables { get; set; }

        /// <summary>Memory-address reference for <c>readMemory</c> / <c>writeMemory</c>.</summary>
        [JsonPropertyName("memoryReference")]
        public string? MemoryReference { get; set; }
    }
}
