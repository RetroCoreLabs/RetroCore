//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Enums
{
    /// <summary>Reason carried on a <c>breakpoint</c> event body.</summary>
    public enum DapBreakpointEventReason
    {
        /// <summary>A new breakpoint was registered.</summary>
        [EnumMember(Value = "new")]
        New,

        /// <summary>Existing breakpoint state changed (verified, moved, hit-count updated).</summary>
        [EnumMember(Value = "changed")]
        Changed,

        /// <summary>A breakpoint was removed.</summary>
        [EnumMember(Value = "removed")]
        Removed
    }
}
