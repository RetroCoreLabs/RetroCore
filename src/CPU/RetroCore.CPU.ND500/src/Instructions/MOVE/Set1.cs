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
        /// Set1 - Set to one
        /// 
        /// Format: t SET1 &lt;operand/w/t&gt;
        /// 
        /// Assembly:
        ///   BI SET1 (bit set to one)      Hex 0xFC86
        ///   BY SET1 (byte set to one)     Hex 0xFC87
        ///   H  SET1 (halfword set to one) Hex 0xFC88
        ///   W  SET1 (word set to one)     Hex 0x004D
        ///   F  SET1 (float set to one)    Hex 0x0047
        ///   D  SET1 (double float set to one) Hex 0xFC89
        /// 
        /// Operation: 1 -&gt; &lt;operand&gt;
        /// 
        /// Description:
        ///   The contents of the destination operand are replaced by one.
        /// 
        /// Trap conditions: Addressing traps
        /// 
        /// Data status bits: All cleared
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 10.18
        /// </summary>
        void Set1()
        {
            var fi = regs.fetchedInstruction;

            // Write one to destination operand. For the F variant (opcode 0x0047) and
            // D variant (opcode 0xFC89) the destination holds a floating value, so store
            // raw IEEE-754 1.0 rather than the integer bit pattern 1. Discriminated on the
            // decoder-set DataType (F/D), which is the unambiguous per-variant signal.
            if (fi.DataType == DataType.F)
            {
                WriteOperandAsIeeeFloat(fi.Operands[0], 1.0, false);
            }
            else if (fi.DataType == DataType.D)
            {
                WriteOperandAsIeeeFloat(fi.Operands[0], 1.0, true);
            }
            else
            {
                WriteOperandValue(fi.Operands[0], 1, fi.DataType, fi.DataWidth);
            }

            // Clear all status flags
            regs.ST.Z = false;
            regs.ST.S = false;
            regs.ST.C = false;
            regs.ST.O = false;
        }
    }
}



