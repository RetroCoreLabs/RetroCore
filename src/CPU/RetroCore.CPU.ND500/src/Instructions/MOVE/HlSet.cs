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
        /// HlSet (hl:=) - Load HL register
        /// Operation: &lt;source&gt; -&gt; HL
        /// Reference: ND-500 Reference Manual, Chapter 10
        /// </summary>
        void HlSet()
        {
            var fi = regs.fetchedInstruction;

            ulong value = ReadOperandValue(fi.Operands[0], DataType.W, 4);
            regs.HL = (uint)value;
            SetStatusZS(value, DataType.W);
        }
    }
}
