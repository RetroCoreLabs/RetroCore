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
        /// HCONVR - Convert to halfword with rounding
        ///
        /// Format: t1 HCONVR &lt;source/r/t1&gt;, &lt;dest/w/H&gt;
        ///
        /// Assembly:
        ///   Fn  HCONVR (float to halfword convert with rounding)        Hex 0xFE72+(n-1)
        ///   Dn  HCONVR (double float to halfword convert with rounding) Hex 0xFE73+(n-1)
        ///
        /// Operation: &lt;source&gt; converted to halfword with rounding -&gt; &lt;dest&gt;
        ///
        /// Description:
        ///   The &lt;source&gt; operand is converted to a halfword value with rounding and
        ///   stored in the &lt;dest&gt; operand. The result is rounded according to the
        ///   current rounding mode. This instruction is primarily used for float
        ///   and double float to halfword conversions where precise rounding is required.
        ///
        /// Trap conditions: Addressing traps, Floating overflow (FO), Integer overflow (O)
        ///
        /// Data status bits:
        ///   result = 0 -&gt; Z
        ///   result.signbit -&gt; S
        ///
        /// Reference: ND-500 Reference Manual, Chapter 15.3
        /// </summary>
        void Hconr()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
            {
                // DEBUG: Logger.Log($"ND-500: HCONVR expects 2 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read source operand value (float or double)
            ulong sourceValue = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);

            // Convert source to halfword with rounding
            ushort halfwordResult = 0;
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
                    overflow = rounded < -32768 || rounded > 32767;
                    if (!overflow)
                    {
                        halfwordResult = (ushort)((long)rounded & 0xFFFF);
                    }
                    break;
                }

                default:
                    cpu.TrapInvalidOperation(regs.PC, "HCONVR only supports float and double source operands");
                    return;
            }

            // Handle overflow traps
            if (overflow)
            {
                regs.ST.O = true;
                cpu.TrapIntegerOverflow(regs.PC, "Integer overflow in halfword conversion with rounding");
                return;
            }

            // Write result to destination halfword operand (always H type)
            WriteOperandValue(fi.Operands[1], halfwordResult, DataType.H, 2);

            // Set status bits based on result
            regs.ST.Z = (halfwordResult == 0);
            regs.ST.S = ((short)halfwordResult < 0); // Sign bit of halfword
            regs.ST.C = false;
            regs.ST.O = false;

            // DEBUG: Logger.Log($"ND-500: HCONVR instruction implemented at PC={regs.PC:X8} (source: {sourceValue:X} -> halfword: {halfwordResult:X4})", Logger.LogLevel.Machine);
        }
    }
}
