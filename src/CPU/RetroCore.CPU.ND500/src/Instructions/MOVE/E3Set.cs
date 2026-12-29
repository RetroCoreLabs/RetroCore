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
        /// E3Set (e3:=) - Load E3 register
        /// Operation: &lt;source&gt; -&gt; regs.E3
        /// Reference: ND-500 Reference Manual, Chapter 10
        /// </summary>
        void E3Set()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
                return;

            ulong value = ReadOperandValue(fi.Operands[0], DataType.W, 4);
            regs.E3 = (uint)value;
            SetStatusZS(value, DataType.W);
            // ST,SAVA: C and O cleared; K unchanged.
            regs.ST.C = false;
            regs.ST.O = false;
        }
    }
}
