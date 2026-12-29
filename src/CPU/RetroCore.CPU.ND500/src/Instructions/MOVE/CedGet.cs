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
        /// CedGet (ced=:) - Store CED register
        /// Operation: CED -&gt; &lt;dest&gt;
        /// Reference: ND-500 Reference Manual, Chapter 10
        /// </summary>
        void CedGet()
        {
            var fi = regs.fetchedInstruction;

            ulong value = regs.CED;
            WriteOperandValue(fi.Operands[0], value, DataType.W, 4);
            SetStatusZS(value, DataType.W);
        }
    }
}
