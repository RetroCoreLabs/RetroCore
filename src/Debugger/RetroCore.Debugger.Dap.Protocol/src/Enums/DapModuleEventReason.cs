//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Enums
{
    /// <summary>Reason carried on a <c>module</c> event body.</summary>
    public enum DapModuleEventReason
    {
        /// <summary>A new module was loaded.</summary>
        [EnumMember(Value = "new")]
        New,

        /// <summary>A loaded module's metadata changed (symbols resolved, path updated).</summary>
        [EnumMember(Value = "changed")]
        Changed,

        /// <summary>A module was unloaded.</summary>
        [EnumMember(Value = "removed")]
        Removed
    }
}
