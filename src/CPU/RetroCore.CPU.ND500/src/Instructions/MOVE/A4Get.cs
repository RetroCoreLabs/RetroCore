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
        /// A4Get (a4=:) - Store A4 register
        /// Operation: regs.A4 -&gt; &lt;dest&gt;
        /// Reference: ND-500 Reference Manual, Chapter 10
        /// </summary>
        void A4Get()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
                return;

            // The operand is a WORD: "a4:=" and "a4=:" move the 32 bit half between the
            // float register and an ordinary operand, so reading it as DataType.F picked the
            // FLOAT register of the same number instead of the integer one named. Status from
            // the value as a word (nd500x A4Get.c, microcode STOREA1 @001170 ST,SAVA).
            ulong value = regs.A4;
            WriteOperandValue(fi.Operands[0], value, DataType.W, 4);
            SetStatusZS(value, DataType.W);
        }
    }
}
