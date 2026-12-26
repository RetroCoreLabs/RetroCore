//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Abstractions
{
    /// <summary>
    /// Return values from a memory hook (see <see cref="IMemoryHookProvider"/>).
    /// Machines register memory hooks to intercept CPU execution at specific program
    /// counters — the classic use case is CP/M BDOS intercept at PC=0x0005 to emulate
    /// BDOS function calls without running the real CP/M kernel.
    /// </summary>
    public enum MemoryHookInfo
    {
        /// <summary>Everything ok, continue running normally. Same effect as no hook being present.</summary>
        EverythingOK = 0x00,

        /// <summary>Return from the current subroutine — the CPU executes an RTS/RET on the host's behalf.</summary>
        ReturnWithRTS = 0x01,

        /// <summary>Like <see cref="ReturnWithRTS"/>, but also enables debug logging for the next phase of execution.</summary>
        ReturnWithRTSEnableDebuglog = 0x02,

        /// <summary>Continue normally but turn on debug logging for subsequent instructions.</summary>
        EverythingOKEnableDebugLog = 0x03,

        /// <summary>Stop the CPU completely. Usually indicates an unrecoverable condition in the hook handler.</summary>
        StopExecuting = 0xFE,

        /// <summary>No hook matched the current PC — CPU should continue normally.</summary>
        NoHookFound = 0xFD,

        /// <summary>Loop — call the same hook again on the next instruction boundary without advancing.</summary>
        EverythingOkCallmeAgain = 0xFF,
    }
}
