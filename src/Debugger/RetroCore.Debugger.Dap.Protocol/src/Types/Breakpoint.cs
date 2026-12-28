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

        /// <summary>
        /// RetroCore-custom, in the answers of <c>listInstructionBreakpoints</c> and
        /// <c>listDataBreakpoints</c>: false when the break point is switched off
        /// (<c>setBreakpointEnabled</c>). Left out by other answers.
        /// </summary>
        [JsonPropertyName("enabled")]
        public bool? Enabled { get; set; }

        /// <summary>
        /// RetroCore-custom, in the two list answers: how many times the machine came to the
        /// break point while it was switched on, whether it stopped there or not.
        /// </summary>
        [JsonPropertyName("hitCount")]
        public long? HitCount { get; set; }

        /// <summary>
        /// RetroCore-custom, in the two list answers: when the machine last came to the break
        /// point, as UTC time in the round-trip form (<c>2026-12-28T01:02:03.0000000Z</c>).
        /// Left out while it has not been there.
        /// </summary>
        [JsonPropertyName("lastHitTime")]
        public string? LastHitTime { get; set; }

        /// <summary>
        /// RetroCore-custom, in the answer of <c>listInstructionBreakpoints</c>: the break point
        /// as it has to be sent again to stay, with its condition, hit count and message. A list
        /// that is set anew is the complete list, so a client that adds one break point sends
        /// the others back with it. Left out for the one-time stop of a step.
        /// </summary>
        [JsonPropertyName("instructionBreakpoint")]
        public InstructionBreakpoint? InstructionBreakpoint { get; set; }

        /// <summary>
        /// The same in the answer of <c>listDataBreakpoints</c>: a break point on memory, on an
        /// I/O port, on a register or on a change of level.
        /// </summary>
        [JsonPropertyName("dataBreakpoint")]
        public DataBreakpoint? DataBreakpoint { get; set; }
    }
}
