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
    /// Access type for a data breakpoint (watchpoint). Matches DAP spec
    /// <c>DataBreakpointAccessType</c>.
    /// </summary>
    public enum DapDataAccessType
    {
        /// <summary>Fire on read access.</summary>
        [EnumMember(Value = "read")]
        Read,

        /// <summary>Fire on write access.</summary>
        [EnumMember(Value = "write")]
        Write,

        /// <summary>Fire on either read or write.</summary>
        [EnumMember(Value = "readWrite")]
        ReadWrite
    }
}
