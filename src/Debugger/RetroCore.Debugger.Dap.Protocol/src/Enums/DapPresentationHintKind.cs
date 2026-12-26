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
    /// <c>VariablePresentationHint.kind</c> values — broad category for the
    /// variable so the UI picks an appropriate icon and font.
    /// </summary>
    public enum DapPresentationHintKind
    {
        /// <summary>Default — no specific kind.</summary>
        None = 0,

        /// <summary>An object property (getter/setter).</summary>
        [EnumMember(Value = "property")]
        Property,

        /// <summary>A member method.</summary>
        [EnumMember(Value = "method")]
        Method,

        /// <summary>A class definition.</summary>
        [EnumMember(Value = "class")]
        Class,

        /// <summary>A plain data field.</summary>
        [EnumMember(Value = "data")]
        Data,

        /// <summary>An event source.</summary>
        [EnumMember(Value = "event")]
        Event,

        /// <summary>A base-class sub-object.</summary>
        [EnumMember(Value = "baseClass")]
        BaseClass,

        /// <summary>A nested (inner) class.</summary>
        [EnumMember(Value = "innerClass")]
        InnerClass,

        /// <summary>An interface definition.</summary>
        [EnumMember(Value = "interface")]
        Interface,

        /// <summary>The most-derived concrete class in a polymorphic hierarchy.</summary>
        [EnumMember(Value = "mostDerivedClass")]
        MostDerivedClass,

        /// <summary>A virtual member (C++ style).</summary>
        [EnumMember(Value = "virtual")]
        Virtual,

        /// <summary>This variable has a data breakpoint attached.</summary>
        [EnumMember(Value = "dataBreakpoint")]
        DataBreakpoint
    }
}
