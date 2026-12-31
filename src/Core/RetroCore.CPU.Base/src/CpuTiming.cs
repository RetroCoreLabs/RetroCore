//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Base
{
    /// <summary>
    /// How a CPU counts its clocks.
    /// </summary>
    /// <remarks>
    /// The program the CPU runs can see the difference, so the machine class chooses it and not the user.
    /// </remarks>
    public enum CpuTiming
    {
        /// <summary>
        /// What the CPU does by itself: <see cref="Normal"/> when it has a table of clocks, else <see cref="Fast"/>.
        /// </summary>
        Automatic = 0,

        /// <summary>
        /// The CPU tells its clocks at every bus access, so a chip is read and written in its own clock. The
        /// machine gives the CPU the clock to tell them to.
        /// </summary>
        Accurate = 1,

        /// <summary>
        /// Each instruction takes the clocks of the real CPU; the chips get them after it.
        /// </summary>
        Normal = 2,

        /// <summary>
        /// Every instruction counts one clock.
        /// </summary>
        Fast = 3,
    }
}
