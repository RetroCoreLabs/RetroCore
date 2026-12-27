//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;

namespace RetroCore.CPU.ND100
{
    /// <summary>
    /// Members that the registers base class of the old repository held and the registers base
    /// class of this repository does not. The ND-100 CPU code uses them, so the ND-100 registers
    /// class holds them itself. Each one is the old declaration with its old comment.
    /// </summary>
    public partial class Registers
    {
        /// <summary>
        /// Counts how many clock-cycles the instruction has remaining (for cycle excact processing)
        /// </summary>
        public byte Cycles { get; set; } = 0;

        /// <summary>
        /// Pointer to the currently decoded opcode, Updated when Program Counter moves to next instruction
        /// </summary>
        public FetchedInstructionBase? fetchedInstructionRef;

        /// <summary>
        /// Clears the stop mode on the CPU that owns these registers. The old registers base class held
        /// the stop mode itself; in this repository it is on the CPU class, which sets this in its
        /// constructor. A registers object made without a CPU has no stop mode to clear.
        /// </summary>
        internal System.Action? ClearStopModeOnCpu;
    }
}
