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
    /// Breakpoint as returned by <c>setBreakpoints</c>, <c>setFunctionBreakpoints</c>,
    /// <c>setDataBreakpoints</c>, <c>setInstructionBreakpoints</c>, and the
    /// <c>breakpoint</c> event.
    /// </summary>
    [DapWireType("Type")]
    public class Breakpoint
    {
        /// <summary>Adapter-stable id — stable across <c>breakpoint</c> events.</summary>
        [JsonPropertyName("id")]
        public int? Id { get; set; }

        /// <summary>True once the adapter has confirmed the breakpoint is live.</summary>
        [JsonPropertyName("verified")]
        public bool Verified { get; set; }

        /// <summary>Optional human-readable message (why verified failed, or status).</summary>
        [JsonPropertyName("message")]
        public string? Message { get; set; }

        /// <summary>Source file the breakpoint resolved to.</summary>
        [JsonPropertyName("source")]
        public Source? Source { get; set; }

        /// <summary>Actual resolved line (may differ from the request).</summary>
        [JsonPropertyName("line")]
        public int? Line { get; set; }

        /// <summary>Actual resolved column.</summary>
        [JsonPropertyName("column")]
        public int? Column { get; set; }

        /// <summary>Inclusive end line for multi-line breakpoints.</summary>
        [JsonPropertyName("endLine")]
        public int? EndLine { get; set; }

        /// <summary>Inclusive end column.</summary>
        [JsonPropertyName("endColumn")]
        public int? EndColumn { get; set; }

        /// <summary>Opaque instruction reference, for instruction breakpoints.</summary>
        [JsonPropertyName("instructionReference")]
        public string? InstructionReference { get; set; }

        /// <summary>Signed byte offset from <see cref="InstructionReference"/>.</summary>
        [JsonPropertyName("offset")]
        public int? Offset { get; set; }
    }
}
