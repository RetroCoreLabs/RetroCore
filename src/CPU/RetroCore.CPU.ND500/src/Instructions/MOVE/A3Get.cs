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
        /// A3Get (a3=:) - Store A3 register
        /// Operation: regs.A3 -&gt; &lt;dest&gt;
        /// Reference: ND-500 Reference Manual, Chapter 10
        /// </summary>
        void A3Get()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
                return;

            // The operand is a WORD: "a3:=" and "a3=:" move the 32 bit half between the
            // float register and an ordinary operand, so reading it as DataType.F picked the
            // FLOAT register of the same number instead of the integer one named. Status from
            // the value as a word (nd500x A3Get.c, microcode STOREA1 @001170 ST,SAVA).
            ulong value = regs.A3;
            WriteOperandValue(fi.Operands[0], value, DataType.W, 4);
            SetStatusZS(value, DataType.W);
        }
    }
}
