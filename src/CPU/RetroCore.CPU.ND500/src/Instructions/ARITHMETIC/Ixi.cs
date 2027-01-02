//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// IXI - I to the J'th Power (Integer Exponentiation)
        /// 
        /// Format: tn IXI &lt;i/r/t&gt;, &lt;j/r/t&gt;
        /// 
        /// Assembly:
        ///   BYn IXI (byte I to the J'th power)          Hex 0xFCC8 + (n-1)
        ///   Hn IXI  (halfword I to the J'th power)      Hex 0xFCCC + (n-1)
        ///   Wn IXI  (word I to the J'th power)          Hex 0xFCD0 + (n-1)
        /// 
        /// Operation: &lt;i&gt;**&lt;j&gt; -&gt; Rn (datatype dependent part)
        /// 
        /// Description:
        ///   The integer operand &lt;i&gt; is raised to the power of the integer
        ///   operand &lt;j&gt; and the result is stored in the specified register.
        ///   For byte and halfword types, the result is stored in the lower part
        ///   of the register. Negative exponents with non-unit bases give zero.
        ///   Negative exponents with zero base cause illegal operand trap.
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Integer overflow (O)
        ///   - Illegal operand value (IOV)
        /// 
        /// Data status bits:
        ///   - result = 0 -&gt; Z
        ///   - result.signbit -&gt; S
        ///   - overflow -&gt; O
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 12.2 (Mathematical Functions)
        /// </summary>
        void Ixi()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
            {
                cpu.TrapInstructionSequenceError(regs.PC, "IXI expects 2 operands");
                return;
            }

            if (fi.UsesFloatRegisters)
            {
                cpu.TrapInstructionSequenceError(regs.PC, "IXI requires integer register");
                return;
            }

            // Read operands
            long baseValue = (long)ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
            long exponent = (long)ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth);

            // Sign extend based on data type
            switch (fi.DataType)
            {
                case DataType.BY:
                    baseValue = (sbyte)baseValue;
                    exponent = (sbyte)exponent;
                    break;
                case DataType.H:
                    baseValue = (short)baseValue;
                    exponent = (short)exponent;
                    break;
                case DataType.W:
                    baseValue = (int)baseValue;
                    exponent = (int)exponent;
                    break;
            }

            long result = 0;
            bool overflow = false;
            bool illegalOperand = false;

            // Handle special cases
            if (exponent == 0)
            {
                result = 1;  // Any number to the power of 0 is 1
            }
            else if (exponent < 0)
            {
                if (baseValue == 0)
                {
                    illegalOperand = true;
                    result = 0;
                }
                else if (baseValue == 1 || baseValue == -1)
                {
                    result = (baseValue == 1) ? 1 : ((exponent % 2 == 0) ? 1 : -1);
                }
                else
                {
                    result = 0;  // Negative exponent with non-unit base gives 0
                }
            }
            else
            {
                // Positive exponent - calculate power
                result = 1;
                for (long i = 0; i < exponent; i++)
                {
                    // Check for overflow before multiplication
                    if (WillMultiplyOverflow(result, baseValue, fi.DataType))
                    {
                        overflow = true;
                        // Continue calculation to get least significant part
                    }
                    result *= baseValue;
                }
            }

            // Too large: the ND-500 stores the largest number, or the most negative one for a negative number to an odd power (001703B to 001706B). The manual has the least
            // significant part (6.5.1, O), and so has the ND-5000; this is right after the microprogram and Norsk Data's test program N500-VERIFY, module FLOAT-FUNC, which has
            // 7F, 7FFF and 7FFFFFFF with O in its tables for the ND-500/I.
            if (overflow && cpu.Generation == Servicer.Nd500Generation.ND500)
            {
                long largest = (1L << (fi.DataWidth * 8 - 1)) - 1;
                result = baseValue < 0 && (exponent & 1) != 0 ? ~largest : largest;
            }

            // Mask result to data type size
            uint maskedResult = MaskToDataType((uint)result, fi.DataType);
            WriteIntegerRegister(fi.TargetRegister, maskedResult);

            // Update status flags
            regs.ST.C = false;   // manual 6.5.1: a data status bit the instruction's list does not name is reset
            regs.ST.Z = (maskedResult == 0);

            // Set sign bit
            bool signBit = false;
            switch (fi.DataType)
            {
                case DataType.BY: signBit = ((maskedResult & 0x80) != 0); break;
                case DataType.H: signBit = ((maskedResult & 0x8000) != 0); break;
                case DataType.W: signBit = ((maskedResult & 0x80000000) != 0); break;
            }
            regs.ST.S = signBit;
            regs.ST.O = overflow;

            // Handle trap conditions
            if (illegalOperand)
            {
                // Operand value out of legal range is IOV (bit 16), not IVO (bit 11).
                // ND-05.009.4 6.5.3.1 names the bit-field/call family as its example.
                cpu.TrapIllegalOperandValue(regs.PC, "IXI negative exponent with zero base");
            }
            else if (overflow)
            {
                cpu.TrapIntegerOverflow(regs.PC, "IXI integer overflow");
            }
        }

        /// <summary>
        /// Check if multiplication will cause overflow for the given data type
        /// </summary>
        private bool WillMultiplyOverflow(long a, long b, DataType dataType)
        {
            // Handle b == 0 case - multiplication by 0 never overflows
            if (b == 0) return false;
            // Handle a == 0 case - 0 * anything never overflows
            if (a == 0) return false;

            switch (dataType)
            {
                case DataType.BY:
                    if (b > 0)
                        return (a > sbyte.MaxValue / b) || (a < sbyte.MinValue / b);
                    else
                        return (a < sbyte.MaxValue / b) || (a > sbyte.MinValue / b);
                case DataType.H:
                    if (b > 0)
                        return (a > short.MaxValue / b) || (a < short.MinValue / b);
                    else
                        return (a < short.MaxValue / b) || (a > short.MinValue / b);
                case DataType.W:
                    if (b > 0)
                        return (a > int.MaxValue / b) || (a < int.MinValue / b);
                    else
                        return (a < int.MaxValue / b) || (a > int.MinValue / b);
                default:
                    return false;
            }
        }
    }
}
