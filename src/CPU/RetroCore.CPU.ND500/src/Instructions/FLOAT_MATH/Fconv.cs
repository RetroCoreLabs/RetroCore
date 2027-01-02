//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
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
        /// FCONV - Convert to float
        ///
        /// Format: t1 FCONV &lt;source/r/t1&gt;, &lt;dest/w/F&gt;
        ///
        /// Assembly:
        ///   BIn FCONV (bit to float convert)            Hex 0xFD47+(n-1)
        ///   BYn FCONV (byte to float convert)           Hex 0xFD4C+(n-1)
        ///   Hn  FCONV (halfword to float convert)       Hex 0xFD51+(n-1)
        ///   Wn  FCONV (word to float convert)           Hex 0xFD56+(n-1)
        ///   Fn  FCONV (float to float convert)         Hex 0xFD5C+(n-1)
        ///   Dn  FCONV (double float to float convert)  Hex 0xFD61+(n-1)
        ///
        /// Operation: &lt;source&gt; type converted to float -&gt; &lt;dest&gt;
        ///
        /// Description:
        ///   The &lt;source&gt; operand is converted to a float value and stored in the
        ///   &lt;dest&gt; operand. For integer types, conversion to float preserves the
        ///   numeric value. For double float to float conversion, precision may
        ///   be lost. The result is not rounded.
        ///
        /// Trap conditions: Addressing traps, Invalid operation (IVO)
        ///
        /// Data status bits:
        ///   result = 0 -&gt; Z
        ///   result.signbit -&gt; S
        ///
        /// Reference: ND-500 Reference Manual, Chapter 15.2
        /// </summary>
        void Fconv()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
            {
                // DEBUG: Logger.Log($"ND-500: FCONV expects 2 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read source operand value
            ulong sourceValue = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);

            // Convert source to ND-500 float format (32-bit with bias 256)
            uint floatResult = 0;
            bool invalidOp = false;

            switch (fi.DataType)
            {
                case DataType.BI:
                    // Bit to float: 0 -> 0.0, 1 -> 1.0
                    if ((sourceValue & 0x1) != 0)
                    {
                        floatResult = ND500Float.FromInt32(1);
                    }
                    // else floatResult = 0 (already zero)
                    break;

                case DataType.BY:
                    // Byte to float: convert integer to float
                    int byteValue = (int)(sbyte)(sourceValue & 0xFF);
                    floatResult = ND500Float.FromInt32(byteValue);
                    break;

                case DataType.H:
                    // Halfword to float: convert integer to float
                    int halfValue = (int)(short)(sourceValue & 0xFFFF);
                    floatResult = ND500Float.FromInt32(halfValue);
                    break;

                case DataType.W:
                    // Word to float: convert integer to float
                    int wordValue = (int)(sourceValue & 0xFFFFFFFF);
                    floatResult = ND500Float.FromInt32(wordValue);
                    break;

                case DataType.F:
                    // Float to float: direct assignment (already in ND-500 format)
                    floatResult = (uint)(sourceValue & 0xFFFFFFFF);
                    break;

                case DataType.D:
                    // The ND-500 adds 1 to the last bit first, unless the upper half is zero (microcode
                    // 000431B, 002752B, 002756B, 002757B), and then cuts the lower half off. So a lower
                    // half of all ones comes out one unit higher.
                    if (cpu.Generation == Servicer.Nd500Generation.ND500 && (sourceValue >> 32) != 0)
                    {
                        sourceValue = unchecked(sourceValue + 1);
                    }
                    // Double to float: precision may be lost
                    ND500Double sourceDouble = sourceValue;
                    ND500Float convertedFloat = sourceDouble.ToSingle();
                    floatResult = convertedFloat.Bits;
                    break;
            }

            // Handle invalid operation trap
            if (invalidOp)
            {
                cpu.TrapInvalidOperation(regs.PC, "Invalid operation in float conversion");
                return;
            }

            // Exponent 0 and other bits set: too small on the ND-500, not zero as in the manual (7.2.5). The number goes through the adder (002754B) as in D FCONR, which
            // Norsk Data's test program N500-VERIFY has in the module FLOAT-CONR.
            if (fi.DataType == DataType.D && cpu.Generation == Servicer.Nd500Generation.ND500 && ND500ExactFloat.HasBitsAtExponentZero(sourceValue, isDouble: true))
            {
                floatResult = (uint)(sourceValue >> 32) & 0x80000000u;
                WriteOperandValue(fi.Operands[1], floatResult, DataType.F, 4);
                FloatArithmeticStatus(floatResult, ND500ExactFloat.ExcFu, isDouble: false, "FCONV");
                return;
            }

            // Write result to destination float operand (always F type)
            WriteOperandValue(fi.Operands[1], floatResult, DataType.F, 4);

            // Set status bits based on result
            ND500Float resultFloat = floatResult;
            regs.ST.Z = resultFloat.IsZero;
            regs.ST.S = resultFloat.IsNegative;
            regs.ST.C = false;
            regs.ST.O = false;

            // DEBUG: Logger.Log($"ND-500: FCONV instruction implemented at PC={regs.PC:X8} (source: {sourceValue:X} -> float: {floatResult:X})", Logger.LogLevel.Machine);
        }
    }
}
