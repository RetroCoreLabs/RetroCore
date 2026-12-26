//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Responses
{
    /// <summary>Body returned by <c>gotoTargets</c>.</summary>
    [DapWireType("Response")]
    public class GotoTargetsResponseBody
    {
        /// <summary>Valid targets the user can <c>goto</c>.</summary>
        [JsonPropertyName("targets")]
        public List<GotoTarget> Targets { get; set; } = new List<GotoTarget>();
    }

    /// <summary>One valid <c>goto</c> destination.</summary>
    public class GotoTarget
    {
        /// <summary>Adapter-stable target id.</summary>
        [JsonPropertyName("id")]
        public int Id { get; set; }

        /// <summary>Label shown in the UI.</summary>
        [JsonPropertyName("label")]
        public string Label { get; set; } = "";

        /// <summary>Line the target resolves to.</summary>
        [JsonPropertyName("line")]
        public int Line { get; set; }

        /// <summary>Column the target resolves to.</summary>
        [JsonPropertyName("column")]
        public int? Column { get; set; }

        /// <summary>Inclusive end line.</summary>
        [JsonPropertyName("endLine")]
        public int? EndLine { get; set; }

        /// <summary>Inclusive end column.</summary>
        [JsonPropertyName("endColumn")]
        public int? EndColumn { get; set; }

        /// <summary>Opaque instruction reference (for assembly-level <c>goto</c>).</summary>
        [JsonPropertyName("instructionPointerReference")]
        public string? InstructionPointerReference { get; set; }
    }
}
