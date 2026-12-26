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
    /// Selects which members of a composite variable the <c>variables</c> request
    /// should return — useful for paged inspection of large collections.
    /// </summary>
    public enum DapVariableFilter
    {
        /// <summary>No filter — return both indexed and named members.</summary>
        None = 0,

        /// <summary>Numerically-indexed members (e.g., array elements).</summary>
        [EnumMember(Value = "indexed")]
        Indexed,

        /// <summary>Named members (e.g., struct fields).</summary>
        [EnumMember(Value = "named")]
        Named
    }
}
