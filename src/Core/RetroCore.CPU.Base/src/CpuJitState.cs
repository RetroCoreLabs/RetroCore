//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Base
{
    /// <summary>
    /// What the JIT of a CPU does now.
    /// </summary>
    public enum CpuJitState
    {
        /// <summary>
        /// Off, or the CPU has none.
        /// </summary>
        Off = 0,

        /// <summary>
        /// On.
        /// </summary>
        On = 1,

        /// <summary>
        /// On, but held back: something looks at every instruction, such as a breakpoint or a trace, or the way the clocks are
        /// counted now needs every instruction run alone.
        /// </summary>
        Waiting = 2,
    }
}
