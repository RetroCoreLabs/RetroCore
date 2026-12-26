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
    /// A variable scope within a stack frame — <c>Locals</c>, <c>Arguments</c>,
    /// <c>Registers</c>, <c>Globals</c>, or adapter-specific custom scopes.
    /// Clients call <c>variables</c> with <see cref="VariablesReference"/> to
    /// enumerate the members.
    /// </summary>
    [DapWireType("Type")]
    public class Scope
    {
        /// <summary>Display name of the scope.</summary>
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        /// <summary>Opaque reference used to fetch variables in this scope via the <c>variables</c> request.</summary>
        [JsonPropertyName("variablesReference")]
        public int VariablesReference { get; set; }

        /// <summary>Count of named members, for paged inspection.</summary>
        [JsonPropertyName("namedVariables")]
        public int? NamedVariables { get; set; }

        /// <summary>Count of indexed members, for paged inspection.</summary>
        [JsonPropertyName("indexedVariables")]
        public int? IndexedVariables { get; set; }

        /// <summary>True if expanding this scope is expensive — client should defer until user-requested.</summary>
        [JsonPropertyName("expensive")]
        public bool? Expensive { get; set; }

        /// <summary>Source file backing the scope, if any.</summary>
        [JsonPropertyName("source")]
        public Source? Source { get; set; }

        /// <summary>Scope's starting line in <see cref="Source"/>.</summary>
        [JsonPropertyName("line")]
        public int? Line { get; set; }

        /// <summary>Scope's starting column in <see cref="Source"/>.</summary>
        [JsonPropertyName("column")]
        public int? Column { get; set; }

        /// <summary>Scope's ending line (inclusive).</summary>
        [JsonPropertyName("endLine")]
        public int? EndLine { get; set; }

        /// <summary>Scope's ending column (inclusive).</summary>
        [JsonPropertyName("endColumn")]
        public int? EndColumn { get; set; }

        /// <summary>
        /// Well-known scope name when applicable — <c>DapScopeName.Other</c> for
        /// adapter-specific custom scopes whose <see cref="Name"/> is free-form.
        /// </summary>
        [JsonIgnore]
        public Enums.DapScopeName WellKnownName { get; set; }
    }
}
