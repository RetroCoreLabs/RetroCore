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
        /// Temm1Get (temm1=:) - Store TEMM1 register
        /// Operation: TEMM1 -&gt; &lt;dest&gt;
        /// Reference: ND-500 Reference Manual, Chapter 10
        /// </summary>
        void Temm1Get()
        {
            var fi = regs.fetchedInstruction;

            cpu.TakeTrapEnableMaskFromDIT();
            ulong value = regs.TEMM1;
            WriteOperandValue(fi.Operands[0], value, DataType.W, 4);
            SetStatusZS(value, DataType.W);
        }
    }
}
