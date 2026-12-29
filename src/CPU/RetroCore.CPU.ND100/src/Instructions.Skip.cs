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
        /// SKP - Skip next instruction if specified condition is true. 
        /// Code: 140 000
        /// Format: SKP&lt;dr&gt; &lt;cond.&gt; &lt;sr&gt;
        /// 
        /// The cond.field specifies one of sight conditions between the registers &lt;dr&gt; and&lt;sr&gt;.
        /// If the specified condition is true, the next instruction is skipped. If not, the next instruction is not skipped. 
        /// The registers &lt;dr&gt; (destination register) and &lt;sr&gt; (source register) are specified as for register operation registers.
        /// 
        /// Note that bits 6 and 7 are both zero.Otherwise, the instruction would belong to the EXTended instructions. See Section 3.2.2.3.2.
        ///
        /// This C# opcode implementation is heavily influenced by logic in the nd100em
        /// </summary>
        public void SKP()
        {
            ushort source_value = 0;
            ushort dest_value = 0;


            byte z, o, c, s;
            short ss, sd;
            bool doSkip = false;
            int sgr, ovf;

            if (regs.fetched.roSrc != ROPRegister.Invalid)
                source_value = GetRopRegister(regs.fetched.roSrc);

            dest_value = GetRopRegister(regs.fetched.roDst);

            ss = (short)source_value;
            sd = (short)dest_value;


            // Set the ALU flags
            z = 0;
            if ((dest_value - source_value) == 0)
            {
                z = 1;
            }

            sgr = sd - ss;
            ovf = (short)((sd & ~ss & ~sgr) | (~sd & ss & sgr));

            // Overflow
            o = 0;
            if (ovf < 0) o = 1;

            // Carry
            c = 0;
            if (dest_value - source_value >= 0) c = 1;

            // S = SIGNED!
            s = ((byte)((sgr >> 15) & 0x01));

            switch (regs.fetched.skpCondition)
            {
                case SkipCondition.EQL:
                    doSkip = (z != 0);
                    break;
                case SkipCondition.GEQ:
                    doSkip = (s == 0);
                    break;
                case SkipCondition.GRE:
                    doSkip = (sd >= ss);
                    break;
                case SkipCondition.MGRE:
                    doSkip = (c != 0);
                    break;
                case SkipCondition.UEQ:
                    doSkip = (z == 0);
                    break;
                case SkipCondition.LSS:
                    doSkip = (sd < ss);
                    break;
                case SkipCondition.LST:
                    doSkip = (sd < ss);
                    break;
                case SkipCondition.MLST:
                    doSkip = (c == 0);
                    break;
                default:
                    doSkip = false;
                    break;
            }

            if (doSkip) regs.currentRegisters.P++;
        }

        #endregion SKIP Instructions
    }
}
