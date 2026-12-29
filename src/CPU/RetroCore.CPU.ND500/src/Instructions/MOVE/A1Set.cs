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
        /// A1Set (a1:=) - Load A1 register
        /// Operation: &lt;source&gt; -&gt; regs.A1
        /// Reference: ND-500 Reference Manual, Chapter 10
        /// </summary>
        void A1Set()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
                return;

            // The operand is a WORD: "a1:=" and "a1=:" move the 32 bit half between the
            // float register and an ordinary operand, so reading it as DataType.F picked the
            // FLOAT register of the same number instead of the integer one named. Status from
            // the value as a word (nd500x A1Set.c, microcode STOREA1 @001170 ST,SAVA).
            ulong value = ReadOperandValue(fi.Operands[0], DataType.W, 4);
            regs.A1 = (uint)value;
            SetStatusZS(value, DataType.W);
        }
    }
}
