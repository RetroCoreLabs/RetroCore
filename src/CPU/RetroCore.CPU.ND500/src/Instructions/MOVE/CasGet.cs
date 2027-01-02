//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// CasGet (cas=:, FE57) - stores the number of the segment the program runs in.
        /// </summary>
        /// <remarks>
        /// The instruction is not in ND-05.009.4: its list of special register instructions (16.8) ends at CAD=: FE55. The
        /// microprogram of the ND-500 (10611) has it:
        ///  - 000512B takes P into a work register and goes to 012560B (FE56 and FE57 have the same word, at 000511B and 000512B).
        ///  - 012560B shifts the work register with the short argument 177745B, which is minus 27: 27 places to the right, zeros
        ///    coming in. What is left is bits 27 to 31 of P, the segment number.
        ///  - 012561B stores that as a word in the operand and saves its status (Z and S).
        /// The ND-5000 has it too (MICRO-5800-A30, 001150B): P is turned until its top five bits are lowest and masked with 31
        /// (011260B to 011262B), and the word is stored with its status (011257B). Norsk Data's test program uses FE56 with the
        /// machine set to ND-5000 (N500-VERIFY, module LOADADDR-1).
        /// </remarks>
        void CasGet()
        {
            var fi = regs.fetchedInstruction;

            ulong value = cpu.CurrentInstructionAddress >> 27;
            WriteOperandValue(fi.Operands[0], value, DataType.W, 4);
            SetStatusZS(value, DataType.W);
        }
    }
}
