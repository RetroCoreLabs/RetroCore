//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// A member that the registers base class of the old repository held and the registers base
    /// class of this repository does not. The ND-500 CPU code uses it (the instruction loop writes
    /// it, the <c>fetchedInstruction</c> property reads it), so the ND-500 registers class holds
    /// it itself. It is the old declaration with its old comment. The ND-100 registers class has
    /// the same file.
    /// </summary>
    public partial class Registers
    {
        /// <summary>
        /// Pointer to the currently decoded opcode, Updated when Program Counter moves to next instruction
        /// </summary>
        public FetchedInstructionBase? fetchedInstructionRef;
    }
}
