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
        /// TosSet (tos:=) - Load TOS register
        /// Operation: &lt;source&gt; -&gt; TOS
        /// Reference: ND-500 Reference Manual, Chapter 10
        /// </summary>
        void TosSet()
        {
            var fi = regs.fetchedInstruction;

            ulong value = ReadOperandValue(fi.Operands[0], DataType.W, 4);
            regs.TOS = (uint)value;
            SetStatusZS(value, DataType.W);
        }
    }
}
