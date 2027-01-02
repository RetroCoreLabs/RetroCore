//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// DCONV - Convert to double float
        ///
        /// Format: t1 DCONV &lt;source/r/t1&gt;, &lt;dest/w/D&gt;
        ///
        /// Assembly:
        ///   BIn DCONV (bit to double float convert)     Hex 0xFD48+(n-1)
        ///   BYn DCONV (byte to double float convert)    Hex 0xFD4D+(n-1)
        ///   Hn  DCONV (halfword to double float convert) Hex 0xFD52+(n-1)
        ///   Wn  DCONV (word to double float convert)    Hex 0xFD57+(n-1)
        ///   Fn  DCONV (float to double float convert)  Hex 0xFD5C+(n-1)
        ///   Dn  DCONV (double float to double float convert) Hex 0xFD61+(n-1)
        ///
        /// Operation: &lt;source&gt; type converted to double float -&gt; &lt;dest&gt;
        ///
        /// Description:
        ///   The &lt;source&gt; operand is converted to a double float value and stored
        ///   in the &lt;dest&gt; operand. For integer types, conversion to double float
        ///   preserves the numeric value with higher precision. For float to double
        ///   float conversion, precision is preserved. The result is not rounded.
        ///
        /// Trap conditions: Addressing traps, Invalid operation (IVO)
        ///
        /// Data status bits:
        ///   result = 0 -&gt; Z
        ///   result.signbit -&gt; S
        ///
        /// Reference: ND-500 Reference Manual, Chapter 15.2
        /// </summary>
        void Dconv()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
            {
                // DEBUG: Logger.Log($"ND-500: DCONV expects 2 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read source operand value
            ulong sourceValue = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);

            // Convert source to ND-500 double format (64-bit with bias 256)
            ulong doubleResult = 0;
            bool invalidOp = false;

            switch (fi.DataType)
            {
                case DataType.BI:
                    // Bit to double: 0 -> 0.0, 1 -> 1.0
                    if ((sourceValue & 0x1) != 0)
                    {
                        doubleResult = ND500Double.FromInt64(1).Bits;
                    }
                    // else doubleResult = 0 (already zero)
                    break;

                case DataType.BY:
                    // Byte to double: convert integer to double
                    int byteValue = (int)(sbyte)(sourceValue & 0xFF);
                    doubleResult = ND500Double.FromInt64(byteValue).Bits;
                    break;

                case DataType.H:
                    // Halfword to double: convert integer to double
                    int halfValue = (int)(short)(sourceValue & 0xFFFF);
                    doubleResult = ND500Double.FromInt64(halfValue).Bits;
                    break;

                case DataType.W:
                    // Word to double: convert integer to double
                    int wordValue = (int)(sourceValue & 0xFFFFFFFF);
                    doubleResult = ND500Double.FromInt64(wordValue).Bits;
                    break;

                case DataType.F:
                    // Float to double: exact widening -- shared 9-bit bias-256 exponent,
                    // mantissa 22 -> 54 bits zero-filled (F->D->F is bit-exact).
                    // Was routed via ToInt32()/FromInt64(), which destroyed all
                    // fractional precision -- fixed 2026-07-09 in sync with the C emulator.
                    ND500Float sourceFloat = (uint)(sourceValue & 0xFFFFFFFF);
                    doubleResult = ND500Double.FromSingle(sourceFloat).Bits;
                    break;

                case DataType.D:
                    // Double to double: direct assignment (already in ND-500 format)
                    doubleResult = sourceValue;
                    break;
            }

            // Handle invalid operation trap
            if (invalidOp)
            {
                cpu.TrapInvalidOperation(regs.PC, "Invalid operation in double conversion");
                return;
            }

            // Exponent 0 and other bits set: too small on the ND-500, not zero as in the manual (7.2.5). The number goes through the adder (000424B) as in D FCONR, which
            // Norsk Data's test program N500-VERIFY has in the module FLOAT-CONR.
            if (fi.DataType == DataType.F && cpu.Generation == Servicer.Nd500Generation.ND500 && ND500ExactFloat.HasBitsAtExponentZero(sourceValue, isDouble: false))
            {
                doubleResult = (sourceValue & 0x80000000ul) << 32;
                WriteOperandValue(fi.Operands[1], doubleResult, DataType.D, 8);
                FloatArithmeticStatus(doubleResult, ND500ExactFloat.ExcFu, isDouble: true, "DCONV");
                return;
            }

            // Write result to destination double operand (always D type)
            WriteOperandValue(fi.Operands[1], doubleResult, DataType.D, 8);

            // Set status bits based on result
            ND500Double resultDouble = doubleResult;
            regs.ST.Z = resultDouble.IsZero;
            regs.ST.S = resultDouble.IsNegative;
            regs.ST.C = false;
            regs.ST.O = false;

            // DEBUG: Logger.Log($"ND-500: DCONV instruction implemented at PC={regs.PC:X8} (source: {sourceValue:X} -> double: {doubleResult:X})", Logger.LogLevel.Machine);
        }
    }
}
