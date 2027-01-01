//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Status:
//	Implemented: SKIP instruction
// Missing
// * Test code that tests SKIP instructions

using System.Diagnostics;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND100
{
    public partial class Instructions
    {

        #region SKIP Instructions

        /*

		Chapter 3.2.2.2, page 3-33 in ND-06.014.02_ND-100_Reference_Manual_January_1982_ocr
		
		+-----------+------+-----+-------+-------+
		|15  -   11 |10 - 8| 7-6 | 5-4-3 | 2-1-0 |
		+-----------+------+-----+-------+-------+
		|   SKP     | cond | 00  |  sr   |  dr   |
		+-----------+------+-----+-------+-------+

		Fetch() sets these values

		case InstrType.SkipInstruction:
			di.skpCondition = (SkipCondition)((di.opcode >> 8) & 0x07); // Bit 10-9-8

			// Reuse ro registers
			di.roSrc = (ROPRegister)((di.opcode >> 3) & 0x07); // Bit 5-3
			di.roDst = (ROPRegister)(di.opcode & 0x07); // Bit 2-0

		*/


        /// <summary>
        /// SKP - Skip next instruction if the specified condition is true
        /// Code: 140 000
        /// Format: SKP &lt;dr&gt; &lt;cond.&gt; &lt;sr&gt;
        ///
        /// The condition is tested on the result of (dr) - (sr). The registers and the status register are not changed.
        /// A register field of 0 gives the value 0. If P is specified as source or destination, the value used is that of the following instruction.
        ///
        /// ND-06.014 chapter 3.2.2.4 and ND-06.029.1 page 95. Microcode: ND-110 007400 - 007434 (SKEQL to SKMLS, one word per condition), ND-100 000231 - 000251.
        ///
        /// Affected: (P)
        /// </summary>
        public void SKP()
        {
            int destination = GetRopRegister(regs.fetched.roDst);
            int source = GetRopRegister(regs.fetched.roSrc);

            // Indicators of the subtraction: sign (bit 15 of the result), zero, carry (no borrow) and overflow. The sign is
            // equal to the overflow when dr is greater than or equal to sr, both taken as numbers with a sign.
            int result = destination - source;

            bool skip = regs.fetched.skpCondition switch
            {
                SkipCondition.EQL => result == 0,                           // Zero
                SkipCondition.GEQ => (result & 0x8000) == 0,                // Sign is 0
                SkipCondition.GRE => (short)destination >= (short)source,   // Sign is equal to overflow
                SkipCondition.MGRE => result >= 0,                          // Carry is 1
                SkipCondition.UEQ => result != 0,                           // Not zero
                SkipCondition.LSS => (result & 0x8000) != 0,                // Sign is 1
                SkipCondition.LST => (short)destination < (short)source,    // Sign is not equal to overflow
                SkipCondition.MLST => result < 0,                           // Carry is 0
                _ => false
            };

            if (skip) regs.currentRegisters.P++;
        }

        #endregion SKIP Instructions
    }
}
