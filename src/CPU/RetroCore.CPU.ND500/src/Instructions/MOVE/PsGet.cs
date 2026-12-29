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
        /// PsGet (ps=:) - Store PS register
        /// Operation: PS -&gt; &lt;dest&gt;
        /// Reference: ND-500 Reference Manual, Chapter 10
        /// </summary>
        void PsGet()
        {
            var fi = regs.fetchedInstruction;

            ulong value = regs.PS;
            WriteOperandValue(fi.Operands[0], value, DataType.W, 4);
            SetStatusZS(value, DataType.W);
        }
    }
}
