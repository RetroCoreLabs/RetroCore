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
        /// WCONVR - Convert to word with rounding
        ///
        /// Format: t1 WCONVR &lt;source/r/t1&gt;, &lt;dest/w/W&gt;
        ///
        /// Assembly:
        ///   Fn  WCONVR (float to word convert with rounding)        Hex 0xFE74+(n-1)
        ///   Dn  WCONVR (double float to word convert with rounding) Hex 0xFE75+(n-1)
        ///
        /// Operation: &lt;source&gt; converted to word with rounding -&gt; &lt;dest&gt;
        ///
        /// Description:
        ///   The &lt;source&gt; operand is converted to a word value with rounding and
        ///   stored in the &lt;dest&gt; operand. The result is rounded according to the
        ///   current rounding mode. This instruction is primarily used for float
        ///   and double float to word conversions where precise rounding is required.
        ///
        /// Trap conditions: Addressing traps, Floating overflow (FO), Integer overflow (O)
        ///
        /// Data status bits:
        ///   result = 0 -&gt; Z
        ///   result.signbit -&gt; S
        ///
        /// Reference: ND-500 Reference Manual, Chapter 15.3
        /// </summary>
        void Wconr()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
            {
                // DEBUG: Logger.Log($"ND-500: WCONVR expects 2 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read source operand value (float or double)
            ulong sourceValue = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);

            // Convert source to word with rounding
            uint wordResult = 0;
            bool overflow = false;
            bool floatOverflow = false;

            switch (fi.DataType)
            {
                case DataType.F:
                case DataType.D:
                {
                    // 15.3 "The result is rounded": the 7.2.7 rule at the integer position, a half
                    // goes to the even neighbour (owner decision 2026-11-24, ND500ExactFloat.RoundToInteger).
                    bool isDouble = fi.DataType == DataType.D;
                    System.Numerics.BigInteger magnitude = ND500ExactFloat.RoundToInteger(isDouble ? sourceValue : (sourceValue & 0xFFFFFFFF), isDouble, out bool negative);
                    System.Numerics.BigInteger rounded = negative ? -magnitude : magnitude;
                    overflow = rounded < int.MinValue || rounded > int.MaxValue;
                    if (!overflow)
                    {
                        wordResult = (uint)((long)rounded & 0xFFFFFFFF);
                    }
                    break;
                }

                default:
                    cpu.TrapInvalidOperation(regs.PC, "WCONVR only supports float and double source operands");
                    return;
            }

            // Handle overflow traps
            if (overflow)
            {
                regs.ST.O = true;
                cpu.TrapIntegerOverflow(regs.PC, "Integer overflow in word conversion with rounding");
                return;
            }

            // Write result to destination word operand (always W type)
            WriteOperandValue(fi.Operands[1], wordResult, DataType.W, 4);

            // Set status bits based on result
            regs.ST.Z = (wordResult == 0);
            regs.ST.S = ((int)wordResult < 0); // Sign bit of word
            regs.ST.C = false;
            regs.ST.O = false;

            // DEBUG: Logger.Log($"ND-500: WCONVR instruction implemented at PC={regs.PC:X8} (source: {sourceValue:X} -> word: {wordResult:X8})", Logger.LogLevel.Machine);
        }
    }
}
