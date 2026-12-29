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
        /// PGet (p=:) - Store PC register
        /// Operation: PC -&gt; &lt;dest&gt;
        /// Reference: ND-500 Reference Manual, Chapter 10
        /// </summary>
        void PGet()
        {
            var fi = regs.fetchedInstruction;

            // "The value of P will be the address of the P=: instruction" (manual 16.8), not
            // the address of the next one. PC has already advanced by the time a handler runs.
            ulong value = fi.StartAddress;
            WriteOperandValue(fi.Operands[0], value, DataType.W, 4);
            SetStatusZS(value, DataType.W);
        }
    }
}
