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
        /// And - Logical AND
        /// 
        /// Format: tn AND &lt;operand/r/t&gt;
        /// 
        /// Assembly:
        ///   BIn AND (bit 'and' register)   Hex 0xFDCC+(n-1)
        ///   BYn AND (byte 'and' register)  Hex 0xFC90+(n-1)
        ///   Hn  AND (halfword 'and' register) Hex 0xFC94+(n-1)
        ///   Wn  AND (word 'and' register)  Hex 0x00E4+(n-1)
        /// 
        /// Operation: Rn AND &lt;operand&gt; -&gt; Rn
        /// 
        /// Description:
        ///   A bitwise AND is performed between the contents of the specified register 
        ///   and the &lt;operand&gt; and the result is stored in the register. When the data 
        ///   type is BI, BY, or H, the upper part of the register is zero filled.
        /// 
        /// Trap conditions: Addressing traps
        /// 
        /// Data status bits:
        ///   result = 0 -&gt; Z
        ///   result.signbit -&gt; S
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 10.21
        /// </summary>
        void And()
        {
            var fi = regs.fetchedInstruction;
            uint regValue = ReadIntegerRegister(fi.TargetRegister);
            ulong operand = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
            uint result = MaskToDataType((uint)(regValue & operand), fi.DataType);
            WriteIntegerRegister(fi.TargetRegister, result);
            SetStatusZS(result, fi.DataType);
        }
    }
}
