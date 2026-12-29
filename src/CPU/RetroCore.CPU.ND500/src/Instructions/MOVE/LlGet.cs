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
        /// LlGet (ll=:) - Store LL register
        /// Operation: LL -&gt; &lt;dest&gt;
        /// Reference: ND-500 Reference Manual, Chapter 10
        /// </summary>
        void LlGet()
        {
            var fi = regs.fetchedInstruction;

            ulong value = regs.LL;
            WriteOperandValue(fi.Operands[0], value, DataType.W, 4);
            SetStatusZS(value, DataType.W);
        }
    }
}
