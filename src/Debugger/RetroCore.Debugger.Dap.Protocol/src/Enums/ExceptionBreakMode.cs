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
    /// Break-on-exception mode — used by <c>setExceptionBreakpoints</c> and
    /// <c>ExceptionInfo</c>.
    /// </summary>
    public enum ExceptionBreakMode
    {
        /// <summary>Never break on this exception category.</summary>
        [EnumMember(Value = "never")]
        Never,

        /// <summary>Always break.</summary>
        [EnumMember(Value = "always")]
        Always,

        /// <summary>Break only when the exception is unhandled.</summary>
        [EnumMember(Value = "unhandled")]
        Unhandled,

        /// <summary>Break when unhandled by user code (frameworks may have handlers).</summary>
        [EnumMember(Value = "userUnhandled")]
        UserUnhandled
    }
}
