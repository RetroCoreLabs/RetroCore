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
    /// Areas an <c>invalidated</c> event marks stale — tells the client which
    /// cached UI artefacts to discard and re-fetch.
    /// </summary>
    public enum DapInvalidatedArea
    {
        /// <summary>Everything is stale — refresh all UI.</summary>
        [EnumMember(Value = "all")]
        All,

        /// <summary>Stack frames are stale.</summary>
        [EnumMember(Value = "stacks")]
        Stacks,

        /// <summary>Thread list is stale.</summary>
        [EnumMember(Value = "threads")]
        Threads,

        /// <summary>Variable values are stale.</summary>
        [EnumMember(Value = "variables")]
        Variables
    }
}
