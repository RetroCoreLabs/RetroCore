//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Enums
{
    /// <summary>Reason carried on a <c>thread</c> event body.</summary>
    public enum DapThreadEventReason
    {
        /// <summary>A new thread started.</summary>
        [EnumMember(Value = "started")]
        Started,

        /// <summary>An existing thread exited.</summary>
        [EnumMember(Value = "exited")]
        Exited
    }
}
