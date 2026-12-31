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
        /// Temm2Get (temm2=:) - Store TEMM2 register
        /// Operation: TEMM2 -&gt; &lt;dest&gt;
        /// Reference: ND-500 Reference Manual, Chapter 10
        /// </summary>
        void Temm2Get()
        {
            var fi = regs.fetchedInstruction;

            cpu.TakeTrapEnableMaskFromDIT();
            ulong value = regs.TEMM2;
            WriteOperandValue(fi.Operands[0], value, DataType.W, 4);
            SetStatusZS(value, DataType.W);
        }
    }
}
