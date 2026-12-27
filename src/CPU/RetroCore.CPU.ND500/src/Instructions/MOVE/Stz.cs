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
        /// Stz - Store zero
        /// 
        /// Format: t STZ &lt;operand/w/t&gt;
        /// 
        /// Assembly:
        ///   BI STZ (bit store zero)      Hex 0xFC85
        ///   BY STZ (byte store zero)     Hex 0x0048
        ///   H  STZ (halfword store zero) Hex 0x0049
        ///   W  STZ (word store zero)     Hex 0x004A
        ///   F  STZ (float store zero)    Hex 0x004B
        ///   D  STZ (double float store zero) Hex 0x004C
        /// 
        /// Operation: 0 -&gt; &lt;operand&gt;
        /// 
        /// Description:
        ///   The contents of the destination operand are replaced by zero.
        /// 
        /// Trap conditions: Addressing traps
        /// 
        /// Data status bits: 1 -&gt; Z
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 10.17
        /// </summary>
        void Stz()
        {
            var fi = regs.fetchedInstruction;

            // Write zero to destination operand
            WriteOperandValue(fi.Operands[0], 0, fi.DataType, fi.DataWidth);

            // Set Z flag (result is always zero)
            // The list is "1 -> Z"; S, C and O are not named, so they are reset:
            // manual 6.5.1: a data status bit the instruction's list does not name is reset
            regs.ST.Z = true;
            regs.ST.S = false;
            regs.ST.C = false;
            regs.ST.O = false;
        }
    }
}
