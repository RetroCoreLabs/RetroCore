//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Enums
{
    /// <summary>
    /// Reason carried on a <c>stopped</c> event. Wire strings match the DAP spec
    /// (lowercase, with spaces in the multi-word forms) — <c>libdap</c> uses the
    /// same strings verbatim, so <see cref="EnumMemberAttribute.Value"/> preserves
    /// them for the JSON converter.
    /// </summary>
    public enum DapStopReason
    {
        /// <summary>Unspecified — not emitted on the wire.</summary>
        None = 0,

        /// <summary>A step (in/over/out/back) completed.</summary>
        [EnumMember(Value = "step")]
        Step,

        /// <summary>A line or source breakpoint was hit.</summary>
        [EnumMember(Value = "breakpoint")]
        Breakpoint,

        /// <summary>A CPU/runtime exception was raised.</summary>
        [EnumMember(Value = "exception")]
        Exception,

        /// <summary>The user issued a pause.</summary>
        [EnumMember(Value = "pause")]
        Pause,

        /// <summary>Stopped at the debuggee's entry point.</summary>
        [EnumMember(Value = "entry")]
        Entry,

        /// <summary>A goto/jump completed.</summary>
        [EnumMember(Value = "goto")]
        Goto,

        /// <summary>A function breakpoint was hit.</summary>
        [EnumMember(Value = "function breakpoint")]
        FunctionBreakpoint,

        /// <summary>A data breakpoint (watchpoint) was hit.</summary>
        [EnumMember(Value = "data breakpoint")]
        DataBreakpoint,

        /// <summary>An instruction breakpoint was hit.</summary>
        [EnumMember(Value = "instruction breakpoint")]
        InstructionBreakpoint
    }
}
