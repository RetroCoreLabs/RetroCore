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
    /// <summary>Instruction-address breakpoint request DTO.</summary>
    [DapWireType("Type")]
    public class InstructionBreakpoint
    {
        /// <summary>Opaque instruction reference — typically returned by <c>disassemble</c>.</summary>
        [JsonPropertyName("instructionReference")]
        public string InstructionReference { get; set; } = "";

        /// <summary>Signed byte offset from the reference.</summary>
        [JsonPropertyName("offset")]
        public int? Offset { get; set; }

        /// <summary>Conditional expression.</summary>
        [JsonPropertyName("condition")]
        public string? Condition { get; set; }

        /// <summary>Hit-count expression.</summary>
        [JsonPropertyName("hitCondition")]
        public string? HitCondition { get; set; }

        /// <summary>
        /// A message to send to the client instead of stopping. Parts in curly brackets are
        /// worked out in the language of break point conditions: <c>{PC}</c>, <c>{A + 1}</c>,
        /// <c>{[0x700]}</c>. The standard has this field on source break points only.
        /// </summary>
        [JsonPropertyName("logMessage")]
        public string? LogMessage { get; set; }
    }
}
