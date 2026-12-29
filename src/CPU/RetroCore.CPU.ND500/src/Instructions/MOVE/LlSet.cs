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
        /// LlSet (ll:=) - Load LL register
        /// Operation: &lt;source&gt; -&gt; LL
        /// Reference: ND-500 Reference Manual, Chapter 10
        /// </summary>
        void LlSet()
        {
            var fi = regs.fetchedInstruction;

            ulong value = ReadOperandValue(fi.Operands[0], DataType.W, 4);
            regs.LL = (uint)value;
            SetStatusZS(value, DataType.W);
        }
    }
}
