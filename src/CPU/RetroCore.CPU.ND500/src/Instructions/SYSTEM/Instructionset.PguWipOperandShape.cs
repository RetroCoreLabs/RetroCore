//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// Describes the operand RPGU/RWIP/ZPGU/ZWIP were handed, as the decoder built it.
        ///
        /// WHY THIS IS A DIAGNOSTIC AND NOT A FIX. These four read their argument through
        /// ReadOperandValue, which for DataType.BI returns a single BIT READ FROM MEMORY - 0 or
        /// 1 - rather than a number. Measured on the NC-A06 reproducer: 256 ZPGU and 256 ZWIP,
        /// every one arriving as type=BI operand=0. SINTRAN is plainly walking a range of pages
        /// and we clear bit 0 five hundred times.
        ///
        /// The microcode says the argument comes from SARG - the instruction's own argument
        /// field - and is used two ways: written into DPROCC, whose bit 7 (SWP) selects WIP or
        /// PGU, and ANDed to form the 16-bit MASK that clears a broadside on BOTH the I-side and
        /// D-side buffers (CONT-STORE-10611 010614-010656; NEC-01 3.17.8.4).
        ///
        /// What it does NOT say is how that argument reaches this decoder, and guessing the
        /// wrong answer would replace a visible wrong value with an invisible one. So this
        /// prints the operand STRUCTURE - mode, base, register, displacement, effective address,
        /// bit position, constant - and changes no behaviour. One run then says whether SINTRAN
        /// passes a constant mask, an address, or something else, and the fix can be made
        /// against evidence.
        ///
        /// Deliberately performs NO memory access of its own: it runs inside instruction
        /// execution, and a diagnostic that can fault is worse than no diagnostic.
        /// </summary>
        /// <param name="fi">The instruction being executed.</param>
        /// <returns>A one-line description of operand 0.</returns>
        private static string PguWipOperandShape(FetchedInstruction fi)
        {
            StringBuilder sb = new StringBuilder(128);

            if (fi.Operands == null || fi.Operands.Length == 0 || fi.Operands[0] == null)
            {
                sb.Append("operand[0] MISSING");
                return sb.ToString();
            }

            DecodedOperand d = fi.Operands[0];
            sb.Append("mode=").Append(d.Mode);
            sb.Append(" base=").Append(d.BaseReg);
            sb.Append(" reg=").Append(d.RegisterNumber);
            sb.Append(" disp=").Append(d.Displacement);
            sb.Append(d.NeedsMemoryRead ? " MEM" : " REG");
            sb.Append(" ea=0x").Append(d.EffectiveAddress.ToString("X8"));
            sb.Append(" bitpos=").Append(d.BitPosition);
            sb.Append(" const=0x").Append(d.ConstantValue.ToString("X"));
            sb.Append(" size=").Append(d.DataSize);
            if (d.IsIndirect) sb.Append(" INDIRECT");

            return sb.ToString();
        }
    }
}
