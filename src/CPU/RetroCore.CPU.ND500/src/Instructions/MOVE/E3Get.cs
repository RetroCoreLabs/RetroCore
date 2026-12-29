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
        /// E3Get (e3=:) - Store E3 register
        /// Operation: regs.E3 -&gt; &lt;dest&gt;
        /// Reference: ND-500 Reference Manual, Chapter 10
        /// </summary>
        void E3Get()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
                return;

            ulong value = regs.E3;
            WriteOperandValue(fi.Operands[0], value, DataType.W, 4);
            SetStatusZS(value, DataType.W);
            // ST,SAVA: C and O cleared; K unchanged.
            regs.ST.C = false;
            regs.ST.O = false;
        }
    }
}
