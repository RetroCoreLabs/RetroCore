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
        /// ADDC - Add with Carry
        /// 
        /// Format: Wn ADDC &lt;addend/r/t&gt;
        /// 
        /// Assembly:
        ///   Wn ADDC (word add with carry) Hex 0xFE40 + (n-1)
        /// 
        /// Operation: Rn + C + &lt;addend&gt; -&gt; Rn
        /// 
        /// Description:
        ///   The &lt;addend&gt; operand, the carry bit (interpreted as 0 or 1), and 
        ///   the contents of the specified register are added. The result is 
        ///   stored in the register. This instruction is used for multiple-precision 
        ///   arithmetic.
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Integer overflow (O)
        /// 
        /// Data status bits:
        ///   - sum = 0 -&gt; Z
        ///   - sum.signbit -&gt; S
        ///   - integer overflow -&gt; O
        ///   - carry from most significant bit -&gt; C
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 11.17
        /// </summary>
        void Addc()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: ADDC expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read register and operand
            uint regValue = ReadIntegerRegister(fi.TargetRegister);
            uint addend = (uint)ReadOperandValue(fi.Operands[0], DataType.W, 4);
            uint carryIn = regs.ST.C ? 1u : 0u;

            // Perform addition with carry
            ulong result64 = (ulong)regValue + (ulong)addend + (ulong)carryIn;
            uint result = (uint)result64;

            // Write result back to register
            WriteIntegerRegister(fi.TargetRegister, result);

            // Detect carry out
            bool carryOut = (result64 > 0xFFFFFFFF);

            // Detect overflow for signed addition
            bool overflow = DetectAddOverflow(regValue, addend + carryIn, result, DataType.W);

            // Update status flags
            regs.ST.Z = (result == 0);
            regs.ST.S = ((result & 0x80000000) != 0);
            regs.ST.C = carryOut;
            regs.ST.O = overflow;
        }
    }
}
