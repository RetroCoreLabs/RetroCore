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
        /// DIV4 - Divide with Remainder to Register (Modulo)
        /// 
        /// Format: tn DIV4 &lt;a/r/t&gt;,&lt;b/r/t&gt;,&lt;c/w/t&gt;
        /// 
        /// Assembly:
        ///   BYn DIV4 (byte divide with remainder)     Hex 0xFC2C + (n-1)
        ///   Hn DIV4  (halfword divide with remainder) Hex 0xFC30 + (n-1)
        ///   Wn DIV4  (word divide with remainder)     Hex 0xFC7C + (n-1)
        /// 
        /// Operation:
        ///   &lt;a&gt; / &lt;b&gt; -&gt; &lt;c&gt;
        ///   remainder -&gt; Rn
        /// 
        /// Description:
        ///   The &lt;a&gt; operand is divided by the &lt;b&gt; operand and the quotient is 
        ///   stored in the &lt;c&gt; operand. The remainder is stored in the specified 
        ///   register. The register content complies with ADA and SIMULA remainder 
        ///   rules. Separate testing must be done to obtain status. The operands are 
        ///   assumed to have the same data type.
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Integer overflow (O)
        ///   - Divide by zero (DZ)
        /// 
        /// Data status bits:
        ///   - quotient = 0 -&gt; Z
        ///   - quotient.signbit -&gt; S
        ///   - overflow -&gt; O
        ///   - divisor = 0 -&gt; DZ
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 11.14
        /// </summary>
        void Div4()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 3)
            {
                // DEBUG: Logger.Log($"ND-500: DIV4 expects 3 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read operands
            ulong dividend = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
            ulong divisor = ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth);

            // A constant cannot take the quotient.
            if (QuotientRefused(fi.Operands[2], divisor == 0))
            {
                return;
            }

            // Check for divide by zero
            if (divisor == 0)
            {
                // DIV4_COMM @027476 to @027500 stores the DIV_INT quotient and a zero remainder.
                WriteOperandValue(fi.Operands[2], IntegerDivideByZero((uint)dividend, fi.DataType),
                    fi.DataType, fi.DataWidth);
                WriteIntegerRegister(fi.TargetRegister, 0);
                cpu.TrapDivideByZero(regs.PC, $"DIV4 divide by zero: {DivZeroContext(fi)}");
                return;
            }

            regs.ST.DZ = false;

            // Perform signed division
            long quotient, remainder;
            bool overflow = false;

            switch (fi.DataType)
            {
                case DataType.BY:
                {
                    sbyte a = (sbyte)dividend;
                    sbyte b = (sbyte)divisor;
                    // Check for overflow (most negative / -1)
                    if (a == sbyte.MinValue && b == -1)
                    {
                        overflow = true;
                        quotient = a;  // Result undefined, keep dividend
                        remainder = 0;
                    }
                    else
                    {
                        quotient = a / b;
                        remainder = a % b;
                    }
                    break;
                }
                case DataType.H:
                {
                    short a = (short)dividend;
                    short b = (short)divisor;
                    if (a == short.MinValue && b == -1)
                    {
                        overflow = true;
                        quotient = a;
                        remainder = 0;
                    }
                    else
                    {
                        quotient = a / b;
                        remainder = a % b;
                    }
                    break;
                }
                case DataType.W:
                {
                    int a = (int)dividend;
                    int b = (int)divisor;
                    if (a == int.MinValue && b == -1)
                    {
                        overflow = true;
                        quotient = a;
                        remainder = 0;
                    }
                    else
                    {
                        quotient = a / b;
                        remainder = a % b;
                    }
                    break;
                }
                default:
                    // DEBUG: Logger.Log($"ND-500: DIV4 invalid data type {fi.DataType} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                    return;
            }

            // Write quotient to destination
            WriteOperandValue(fi.Operands[2], (ulong)quotient, fi.DataType, fi.DataWidth);

            // Write remainder to register - DATATYPE-WIDTH, not sign-extended to 32 bits.
            // The real B30 microcode (the oracle authority) writes the byte remainder of
            // -24 % 10 = -4 (BY) as 0x000000FC, i.e. the low datatype-width bits with the
            // high bytes cleared - exactly matching the quotient's own datatype-width path
            // (WriteOperandValue writes the byte quotient -2 as 0x000000FE, high bytes 0).
            // The previous `(uint)remainder` sign-extended a negative byte/halfword remainder
            // to 0xFFFFFFxx, so the remainder register disagreed with the quotient register on
            // the very same instruction (verified against the microword: Div4_0_3E8_A wanted
            // I1=0x000000FC, functional produced 0xFFFFFFFC). Both functional cores (this one
            // and nd500x) carried the copied sign-extension bug. Mask to the datatype width so
            // the remainder register matches the microword and stays consistent with the
            // quotient. [#50 Div4 remainder datatype-width 2026-08-22]
            uint remMasked = fi.DataType switch
            {
                DataType.BY => (uint)(remainder & 0xFF),
                DataType.H => (uint)(remainder & 0xFFFF),
                _ => (uint)remainder,
            };
            WriteIntegerRegister(fi.TargetRegister, remMasked);

            // Update status flags
            regs.ST.C = false;   // manual 6.5.1: a data status bit the instruction's list does not name is reset
            regs.ST.Z = (quotient == 0);
            regs.ST.O = overflow;

            // Set sign bit based on quotient
            bool signBit = false;
            switch (fi.DataType)
            {
                case DataType.BY: signBit = ((quotient & 0x80) != 0); break;
                case DataType.H: signBit = ((quotient & 0x8000) != 0); break;
                case DataType.W: signBit = ((quotient & 0x80000000) != 0); break;
            }
            regs.ST.S = signBit;
        }
    }
}
