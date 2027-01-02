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
        /// UDIV - Unsigned Divide
        /// 
        /// Format: Wn UDIV &lt;a/r/t&gt;,&lt;b/r/t&gt;,&lt;c/w/t&gt;
        /// 
        /// Assembly:
        ///   Wn UDIV (word unsigned divide) Hex 0xFE48 + (n-1)
        /// 
        /// Operation:
        ///   &lt;a&gt; / &lt;b&gt; -&gt; &lt;c&gt;
        ///   remainder -&gt; Rn
        /// 
        /// Description:
        ///   The operands are treated as unsigned. The &lt;a&gt; operand is divided 
        ///   by the &lt;b&gt; operand, and the quotient is stored in &lt;c&gt;. The 
        ///   remainder is stored in the specified register. Byte and halfword 
        ///   constants are sign-extended and treated as unsigned.
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Divide by zero (DZ)
        /// 
        /// Data status bits:
        ///   - quotient = 0 -&gt; Z
        ///   - quotient.signbit -&gt; S
        ///   - divisor = 0 -&gt; DZ
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 11.16
        /// </summary>
        void Udiv()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 3)
            {
                // DEBUG: Logger.Log($"ND-500: UDIV expects 3 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read operands as unsigned
            uint dividend = (uint)ReadOperandValue(fi.Operands[0], DataType.W, 4);
            uint divisor = (uint)ReadOperandValue(fi.Operands[1], DataType.W, 4);

            // A constant cannot take the quotient.
            if (QuotientRefused(fi.Operands[2], divisor == 0))
            {
                return;
            }

            // Check for divide by zero
            if (divisor == 0)
            {
                // UDIV_COMM @027502 to @027505, then UDIV_END stores the quotient and a zero remainder.
                WriteOperandValue(fi.Operands[2],
                    IntegerDivideByZero(dividend, DataType.W, isUnsigned: true), DataType.W, 4);
                WriteIntegerRegister(fi.TargetRegister, 0);
                cpu.TrapDivideByZero(regs.PC, $"UDIV divide by zero: {DivZeroContext(fi)}");
                return;
            }

            regs.ST.DZ = false;

            // Perform unsigned division
            uint quotient = dividend / divisor;
            uint remainder = dividend % divisor;

            // Write quotient to destination (unsigned word)
            WriteOperandValue(fi.Operands[2], quotient, DataType.W, 4);

            // Write remainder to register
            WriteIntegerRegister(fi.TargetRegister, remainder);

            // Update status flags
            // UDIV names Z and S only, so C and O are reset (manual 6.5.1).
            regs.ST.C = false;
            regs.ST.O = false;
            regs.ST.Z = (quotient == 0);
            regs.ST.S = ((quotient & 0x80000000) != 0);
        }
    }
}
