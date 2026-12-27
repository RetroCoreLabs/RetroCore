//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// Describe WHERE a divide-by-zero's operands came from, for the trap reason string.
        /// </summary>
        /// <remarks>
        /// WHY THIS EXISTS. Every divide handler used to raise the trap with a bare
        /// "DIV2 divide by zero". That names the instruction and nothing else, and the question
        /// it leaves open is the only one that matters: DID THE PROGRAM MEAN IT, or did our
        /// operand fetch deliver a zero where memory holds something else?
        ///
        /// MEASURED 2026-08-26: two independent vendor compilers stopped the same way on the
        /// real-CPU lane - NC-A06 with "divide by zero / program terminated", CAT-CAT5-B06 with
        /// "divide by zero / in line 393 / in procedure GET_CMD_LIST". Both messages come from
        /// the PROGRAM'S own runtime, so the ND-500 raised the trap and the domain's local
        /// handler reported it. Two different programs failing identically is what makes "the
        /// program meant it" worth doubting; a bare mnemonic could not tell the two apart.
        ///
        /// WHAT IT REPORTS, and why each field earns its place:
        ///   - the divisor's ADDRESSING MODE: a register divisor and a memory divisor fail for
        ///     completely different reasons, and this is the first fork.
        ///   - EffectiveAddress and NeedsMemoryRead: for a memory divisor, WHERE it was read
        ///     from. That address can then be checked against what SINTRAN actually placed
        ///     there - which is the difference between a wrong value and a wrong address.
        ///   - the data type and width: a divisor that is non-zero as a word and zero as a byte
        ///     is a WIDTH bug, not a value bug, and this is what would show it.
        ///
        /// READS NOTHING. It only formats fields the decoder already filled in, so it cannot
        /// fault, cannot trap, and cannot change behaviour on the path where it is called -
        /// which matters because that path has already raised a trap.
        /// </remarks>
        private static string DivZeroContext(FetchedInstruction fi)
        {
            var sb = new StringBuilder(128);
            sb.Append("type=").Append(fi.DataType).Append('/').Append(fi.DataWidth);
            sb.Append(" ops=").Append(fi.OperandCount);

            // The divisor is the LAST operand in every member of this family: DIV2 a/b -> a,
            // DIV3 a/b -> c reads operands 0 and 1, DIV4 likewise. Guard the index anyway -
            // an operand-count mismatch already raises ISE elsewhere and must not turn into an
            // index-out-of-range while formatting a DIFFERENT trap's message.
            int di = fi.OperandCount >= 2 ? 1 : 0;
            if (fi.Operands != null && di < fi.Operands.Length && fi.Operands[di] != null)
            {
                DecodedOperand d = fi.Operands[di];
                sb.Append(" divisor[").Append(di).Append("]: mode=").Append(d.Mode);
                sb.Append(" base=").Append(d.BaseReg).Append(" reg=").Append(d.RegisterNumber);
                sb.Append(" disp=").Append(d.Displacement);
                sb.Append(d.NeedsMemoryRead ? " MEM" : " REG");
                sb.Append(" ea=0x").Append(d.EffectiveAddress.ToString("X8"));
                if (d.IsIndirect) sb.Append(" INDIRECT");
            }
            return sb.ToString();
        }
    }
}
