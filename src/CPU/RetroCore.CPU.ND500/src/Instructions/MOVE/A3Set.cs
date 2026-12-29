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
        /// A3Set (a3:=) - Load A3 register
        /// Operation: &lt;source&gt; -&gt; regs.A3
        /// Reference: ND-500 Reference Manual, Chapter 10
        /// </summary>
        void A3Set()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
                return;

            // The operand is a WORD: "a3:=" and "a3=:" move the 32 bit half between the
            // float register and an ordinary operand, so reading it as DataType.F picked the
            // FLOAT register of the same number instead of the integer one named. Status from
            // the value as a word (nd500x A3Set.c, microcode STOREA1 @001170 ST,SAVA).
            ulong value = ReadOperandValue(fi.Operands[0], DataType.W, 4);
            regs.A3 = (uint)value;
            SetStatusZS(value, DataType.W);
        }
    }
}
