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
        /// ThaSet (tha:=) - Load THA register
        /// Operation: &lt;source&gt; -&gt; THA
        /// Reference: ND-500 Reference Manual, Chapter 10
        /// </summary>
        void ThaSet()
        {
            var fi = regs.fetchedInstruction;

            ulong value = ReadOperandValue(fi.Operands[0], DataType.W, 4);
            regs.THA = (uint)value;
            // THA lives in the domain information table (ND-05.009.4 Table 6, 266B). Section 16.27:
            // "Registers residing in the domain information table are modified whenever they are
            // changed. These registers are loaded from the domain information table before
            // execution is started." So the table copy of the current domain is written too;
            // without it a reload on activation hands the program the old value back. No table
            // configured: nothing is written (WriteDIT_THA checks DitConfigured).
            cpu.WriteDIT_THA((byte)regs.CED, (uint)value);
            SetStatusZS(value, DataType.W);
        }
    }
}
