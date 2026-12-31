//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Base
{
    /// <summary>
    /// Whether a CPU runs its program as code of the computer RetroCore runs on (JIT).
    /// </summary>
    /// <remarks>
    /// The program the CPU runs cannot see the difference: registers, memory and clocks are the same.
    /// </remarks>
    public enum CpuJit
    {
        /// <summary>
        /// On where the CPU has a JIT and it has been tried on this kind of computer.
        /// </summary>
        Automatic = 0,

        /// <summary>
        /// On wherever it can work. Where it cannot, the CPU runs without it.
        /// </summary>
        On = 1,

        /// <summary>
        /// Off.
        /// </summary>
        Off = 2,
    }
}
