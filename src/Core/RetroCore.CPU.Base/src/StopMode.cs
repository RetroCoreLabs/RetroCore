//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.Base
{
    /// <summary>Combinable stop conditions reported by a CPU when it is not running normally.</summary>
    /// <remarks>The execute loop checks this on every iteration and yields back to the debugger when any bit is set.</remarks>
    [Flags]
    public enum StopMode
    {
        /// <summary>No stop condition; CPU is running normally.</summary>
        NONE = 0,

        /// <summary>CPU crashed and requires <c>Reset</c> before it can run again — set by invalid opcodes.</summary>
        CRASHED = 1 << 0,

        /// <summary>Debugger-initiated pause from the host UI; cleared on Continue or Step.</summary>
        PAUSED = 1 << 1,

        /// <summary>Instruction-triggered stop — BRK (6502), HLT (Z80/8080), STOP (68K). Only the CPU stops; I/O devices keep running.</summary>
        STOP = 1 << 2,

        /// <summary>Low-power wait state until an interrupt arrives — set by STOP (68K) and similar wait instructions.</summary>
        WAIT = 1 << 3,

        /// <summary>Processor halted — HLT (x86), program exit (ND500), system shutdown. More severe than STOP; typically requires explicit resume or reset.</summary>
        HALT = 1 << 4
    }
}
