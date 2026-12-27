//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// Shared entry and exit for the mathematical functions SIN COS TAN ASIN ACOS ATAN ATAN2
        /// EXP ALOG ALOG2 ALOG10 and SQRT. The functions give the true value rounded once by the 7.2.7
        /// rule (ND-05.009.4 chapter 12, owner decision 2026-11-24), computed by ND500FloatMath, not by
        /// the host library; SQRT is ND500ExactFloat.
        /// </summary>
        /// <remarks>
        /// Status: the microcode saves it with ST,SAVA on the result's HIGH word alone, so Z is
        /// "the high word is zero" and S is its bit 31 - not a magnitude test over both words. A
        /// double whose high word is zero therefore sets Z even when the low word is not, and TAN's
        /// small-argument exit returns a minus zero with Z clear and S set. C and O are named by no
        /// function's list and are reset (manual 6.5.1); the helper does that.
        /// An invalid operand sets IVO and traps, and the result is stored first: the microcode's
        /// invalid exits (IVOZRO, IVOMIN, IVOMAX) write a result before raising the condition.
        /// </remarks>
        private void FloatMathStore(bool isDouble, ulong result, bool ivo, string name)
        {
            var fi = regs.fetchedInstruction;
            if (isDouble)
            {
                WriteDoubleRegister(fi.TargetRegister, result);
            }
            else
            {
                WriteFloatRegister(fi.TargetRegister, (uint)result);
            }

            uint high = isDouble ? (uint)(result >> 32) : (uint)result;
            SetStatusZS(high, DataType.W);

            if (ivo)
            {
                regs.ST.IVO = true;
                cpu.TrapInvalidOperation(regs.PC, $"{name}: invalid operand");
            }
        }

        /// <summary>
        /// Reads the single argument of a one-operand mathematical function. False means the
        /// instruction was decoded with the wrong operand count and nothing should run.
        /// </summary>
        private bool FloatMathArgument(string name, out ulong x, out bool isDouble)
        {
            var fi = regs.fetchedInstruction;
            isDouble = fi.DataType == DataType.D;
            x = 0;
            if (fi.OperandCount != 1)
            {
                return false;
            }
            x = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
            return true;
        }
    }
}
