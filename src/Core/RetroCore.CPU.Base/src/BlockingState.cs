//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Base
{
    /// <summary>
    /// Indicates what the CPU is currently blocked on (if anything).
    /// Used by debugger to show meaningful status when stepping doesn't advance.
    /// </summary>
    public enum BlockingState
    {
        /// <summary>CPU is not blocked, running normally.</summary>
        None = 0,

        /// <summary>Waiting for terminal/console input (e.g., MON 503 DVINST).</summary>
        WaitingForInput,

        /// <summary>Waiting for terminal/console output to complete.</summary>
        WaitingForOutput,

        /// <summary>Waiting for disk I/O operation.</summary>
        WaitingForDisk,

        /// <summary>Waiting for network I/O operation.</summary>
        WaitingForNetwork,

        /// <summary>Waiting for timer/delay.</summary>
        WaitingForTimer,

        /// <summary>Waiting for interrupt.</summary>
        WaitingForInterrupt,

        /// <summary>Blocked on semaphore/mutex.</summary>
        WaitingForSemaphore,

        /// <summary>Generic blocking state with custom description.</summary>
        Other
    }
}
