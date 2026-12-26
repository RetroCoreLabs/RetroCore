//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Enums
{
    /// <summary>
    /// <c>VariablePresentationHint.attributes</c> values — bit-flags describing
    /// how the variable should be rendered. On the wire these are a
    /// <c>string[]</c>; in memory we represent them as a flags enum so callers
    /// can combine and test with bitwise operators. Converters translate the
    /// two representations.
    /// </summary>
    [Flags]
    public enum DapPresentationHintAttribute
    {
        /// <summary>No attributes.</summary>
        None = 0,

        /// <summary>Static member.</summary>
        [EnumMember(Value = "static")]
        Static = 1 << 0,

        /// <summary>Constant value.</summary>
        [EnumMember(Value = "constant")]
        Constant = 1 << 1,

        /// <summary>Read-only — client UI should disable <c>setVariable</c>.</summary>
        [EnumMember(Value = "readOnly")]
        ReadOnly = 1 << 2,

        /// <summary>Display as a raw string (no escapes).</summary>
        [EnumMember(Value = "rawString")]
        RawString = 1 << 3,

        /// <summary>Has a referencable object id.</summary>
        [EnumMember(Value = "hasObjectId")]
        HasObjectId = 1 << 4,

        /// <summary>Can produce an object id if requested.</summary>
        [EnumMember(Value = "canHaveObjectId")]
        CanHaveObjectId = 1 << 5,

        /// <summary>Accessing this value triggers side effects in the debuggee.</summary>
        [EnumMember(Value = "hasSideEffects")]
        HasSideEffects = 1 << 6,

        /// <summary>A data breakpoint is attached.</summary>
        [EnumMember(Value = "hasDataBreakpoint")]
        HasDataBreakpoint = 1 << 7,

        /// <summary>This value cannot be re-evaluated (e.g., lazy).</summary>
        [EnumMember(Value = "cannotEvaluate")]
        CannotEvaluate = 1 << 8
    }
}
