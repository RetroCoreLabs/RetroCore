//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Enums
{
    /// <summary><c>VariablePresentationHint.visibility</c> values.</summary>
    public enum DapVisibility
    {
        /// <summary>Not set.</summary>
        None = 0,

        /// <summary>Public.</summary>
        [EnumMember(Value = "public")]
        Public,

        /// <summary>Private.</summary>
        [EnumMember(Value = "private")]
        Private,

        /// <summary>Protected.</summary>
        [EnumMember(Value = "protected")]
        Protected,

        /// <summary>Internal (assembly/module-scoped).</summary>
        [EnumMember(Value = "internal")]
        Internal,

        /// <summary>Final (cannot be overridden).</summary>
        [EnumMember(Value = "final")]
        Final
    }
}
