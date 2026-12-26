//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Protocol.Enums;

namespace RetroCore.Debugger.Dap.Server.Hosting
{
    /// <summary>
    /// Translate CPU <see cref="StopMode"/> transitions into DAP
    /// <see cref="DapStopReason"/> values. Lives separately from
    /// <c>DapDebugSession</c> so it can be unit-tested without constructing a
    /// full session.
    /// </summary>
    public static class StopReasonMapper
    {
        /// <summary>
        /// Map a <see cref="StopMode"/> transition to the best-fitting
        /// <see cref="DapStopReason"/>. Defaults to <see cref="DapStopReason.Pause"/>
        /// when no more specific match applies.
        /// </summary>
        public static DapStopReason Map(StopMode mode)
        {
            if ((mode & StopMode.CRASHED) != 0) return DapStopReason.Exception;
            if ((mode & StopMode.HALT) != 0) return DapStopReason.Exception;
            if ((mode & StopMode.WAIT) != 0) return DapStopReason.Pause;
            if ((mode & StopMode.STOP) != 0) return DapStopReason.Breakpoint;
            if ((mode & StopMode.PAUSED) != 0) return DapStopReason.Pause;
            return DapStopReason.Pause;
        }
    }
}
