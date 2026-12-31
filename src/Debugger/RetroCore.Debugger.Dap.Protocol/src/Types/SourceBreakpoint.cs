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
    /// <summary>Source-line breakpoint request DTO — sent in <c>setBreakpoints.breakpoints[]</c>.</summary>
    [DapWireType("Type")]
    public class SourceBreakpoint
    {
        /// <summary>1-based line to break on.</summary>
        [JsonPropertyName("line")]
        public int Line { get; set; }

        /// <summary>1-based column (optional).</summary>
        [JsonPropertyName("column")]
        public int? Column { get; set; }

        /// <summary>Adapter-specific condition expression — break only when truthy.</summary>
        [JsonPropertyName("condition")]
        public string? Condition { get; set; }

        /// <summary>Hit-count condition — e.g., <c>"> 10"</c>, <c>"% 3"</c>.</summary>
        [JsonPropertyName("hitCondition")]
        public string? HitCondition { get; set; }

        /// <summary>When set, the breakpoint logs the message and does NOT pause — a "logpoint".</summary>
        [JsonPropertyName("logMessage")]
        public string? LogMessage { get; set; }

        /// <summary>
        /// RetroCore-custom: the processor of the machine the break point is for, by its name in the
        /// <c>cpu.list</c> command. Left out for the one this connection debugs.
        /// </summary>
        [JsonPropertyName("processor")]
        public string? Processor { get; set; }

        /// <summary>
        /// RetroCore-custom: the program it stops in, for a processor that tells programs apart:
        /// a number, or the kind and a number (<c>context:3</c>). Left out for any program.
        /// </summary>
        [JsonPropertyName("program")]
        [JsonConverter(typeof(NumberOrTextConverter))]
        public string? Program { get; set; }
    }
}
