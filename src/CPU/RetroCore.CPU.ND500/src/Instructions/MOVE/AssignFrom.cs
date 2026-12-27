//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// AssignFrom (=:) - Store register to destination operand
        /// 
        /// Format: tn =: &lt;dest/w/t&gt;
        /// 
        /// Assembly:
        ///   BIn =: (store bit)          Hex 0xFC0C + (n-1)
        ///   BYn =: (store byte)         Hex 0x001C + (n-1)
        ///   Hn  =: (store halfword)     Hex 0xFC10 + (n-1)
        ///   Wn  =: (store word)         Hex 0x0020 + (n-1)
        ///   Fn  =: (store float)        Hex 0x0024 + (n-1)
        ///   Dn  =: (store double float) Hex 0x0028 + (n-1)
        /// 
        /// Operation: Rn -&gt; &lt;dest&gt;
        /// 
        /// Description:
        ///   The datatype-dependent part of the contents of the specified register 
        ///   is stored in the memory location or register specified in the operand 
        ///   specifier. The datatype-dependent part of the register is the least 
        ///   significant bits of the register needed to represent the data type in 
        ///   question. Constant operands are illegal. The source register is unaffected.
        /// 
        ///   If the destination is a register, the instruction has the same effect 
        ///   as a load destination register. If the data type is BI, BY, or H, 
        ///   the upper part of the register is zero filled.
        /// 
        /// Trap conditions: Addressing traps
        /// 
        /// Data status bits:
        ///   datatype-dependent part of register = 0 -&gt; Z
        ///   datatype-dependent part of register.signbit -&gt; S
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 10.4
        /// </summary>
        void AssignFrom()
        {
            var fi = regs.fetchedInstruction;

            // Validate operand count
            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: AssignFrom expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read value from source register
            ulong value;
            if (fi.UsesFloatRegisters)
            {
                value = (fi.DataType == DataType.F)
                    ? ReadFloatRegister(fi.TargetRegister)
                    : ReadDoubleRegister(fi.TargetRegister);
            }
            else
            {
                // Read integer register and mask to data type
                value = MaskToDataType(ReadIntegerRegister(fi.TargetRegister), fi.DataType);
            }

            // Write to destination operand
            DecodedOperand dest = fi.Operands[0];
            WriteOperandValue(dest, value, fi.DataType, fi.DataWidth);

            // Update status flags (Z and S based on stored value)
            SetStatusZS(value, fi.DataType);
        }
    }
}
