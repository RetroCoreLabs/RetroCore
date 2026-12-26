//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.MCS51
{
    /// <summary>
    /// Thrown when the program reaches something this core does not model: a part of the chip
    /// that is not built yet (timer 2), or a case the manual leaves undefined (DIV AB by zero,
    /// the reserved opcode A5h, MOV A,ACC, an SFR address that holds no register). The core
    /// never returns a made-up value in these cases; each one is listed in Nuget/BUGS.md.
    /// </summary>
    public sealed class Mcs51NotModeledException : NotSupportedException
    {
        /// <summary>
        /// Build the exception.
        /// </summary>
        /// <param name="what">
        /// What was reached, in plain words. The message starts with "not modeled yet: ".
        /// </param>
        /// <param name="pc">
        /// Address of the instruction that reached it.
        /// </param>
        public Mcs51NotModeledException(string what, ushort pc)
            : base("not modeled yet: " + what + " (instruction at " + pc.ToString("X4") + "h)")
        {
            Pc = pc;
        }

        /// <summary>
        /// Address of the instruction that reached the unmodelled case.
        /// </summary>
        public ushort Pc { get; }
    }
}
