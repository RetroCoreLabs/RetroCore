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
        /// Helper function to execute the decoded instruction while checking for null references
        /// </summary>
        /// <returns>True if the instruction was executed</returns>
        // (Users: the copied instruction tests, 170 calls in 8 files; nothing in the ND-100 CPU
        // itself. Counted from the compiler's list of the test project, 2026-12-27.)
        public bool ExecuteFetchedInstruction()
        {
            var instr = fetchedInstructionRef?.instruction?.Execute;
            if (instr == null) return false;
            instr.Invoke();

            return true;
        }
    }
}
