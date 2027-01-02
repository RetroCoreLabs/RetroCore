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
        /// FCONVR - Convert to float with rounding
        ///
        /// Format: t1 FCONVR &lt;source/r/t1&gt;, &lt;dest/w/F&gt;
        ///
        /// Assembly:
        ///   Wn  FCONVR (word to float convert with rounding)        Hex 0xFE83+(n-1)
        ///   Dn  FCONVR (double float to float convert with rounding) Hex 0xFE84+(n-1)
        ///
        /// Operation: &lt;source&gt; converted to float with rounding -&gt; &lt;dest&gt;
        ///
        /// Description:
        ///   The &lt;source&gt; operand is converted to a float value with rounding and
        ///   stored in the &lt;dest&gt; operand. The result is rounded according to the
        ///   current rounding mode. This instruction is used for word to float and
        ///   double float to float conversions where precise rounding is required.
        ///   For double to float conversion, precision may be lost.
        ///
        /// Trap conditions: Addressing traps, Floating overflow (FO)
        ///
        /// Data status bits:
        ///   result = 0 -&gt; Z
        ///   result.signbit -&gt; S
        ///
        /// Reference: ND-500 Reference Manual, Chapter 15.3
        /// </summary>
        void Fconr()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
            {
                // DEBUG: Logger.Log($"ND-500: FCONVR expects 2 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read source operand value (word or double)
            ulong sourceValue = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);

            // Convert source to float with rounding
            uint floatResult = 0;
            bool floatOverflow = false;

            switch (fi.DataType)
            {
                case DataType.W:
                    // Word to float, rounded once by 7.2.7. FromInt32 cuts the bits that do not fit, which is
                    // W FCONV: 7FFFFFFFH came out as 47FFFFFFH and not as 2**31.
                    int wordValue = (int)(sourceValue & 0xFFFFFFFF);
                    floatResult = (uint)ND500ExactFloat.RoundExact(wordValue, 0, false, out _);
                    break;

                case DataType.D:
                    // The FPU's EX,DTOFR (D FCONR 441B, 2767B in CONT-STORE-10611), rounded once
                    // by ND-05.009.4 7.2.7 at the bit after the 23rd significant bit; see
                    // ND500ExactFloat.DoubleToSingleRounded. This used ND500Double.ToSingle, which
                    // CUTS the low 32 mantissa bits (that is D FCONV, not the rounding convert), so
                    // a double whose G bit was 1 came out one unit too low.
                    floatResult = ND500ExactFloat.DoubleToSingleRounded(sourceValue, out uint roundExc);
                    floatOverflow = (roundExc & ND500ExactFloat.ExcFo) != 0;
                    break;

                default:
                    cpu.TrapInvalidOperation(regs.PC, "FCONVR only supports word and double source operands");
                    return;
            }

            // A number with exponent 0 and other bits set is too small on the ND-500: a zero with the sign, FU and no Z. The manual calls it zero (7.2.5), but this is
            // right after the microprogram (the adder, 002767B) and Norsk Data's test program N500-VERIFY, module FLOAT-CONR (status 2000 in the ND-500 table at
            // DSEG 2DC0, 0020 in the ND-5000 table at 2E08).
            if (fi.DataType == DataType.D && cpu.Generation == Servicer.Nd500Generation.ND500 && ND500ExactFloat.HasBitsAtExponentZero(sourceValue, isDouble: true))
            {
                floatResult = (uint)(sourceValue >> 32) & 0x80000000u;
                WriteOperandValue(fi.Operands[1], floatResult, DataType.F, 4);
                FloatArithmeticStatus(floatResult, ND500ExactFloat.ExcFu, isDouble: false, "FCONR");
                return;
            }

            // Write result to destination float operand (always F type). On a rounding overflow
            // the value written is the largest single with the sign (manual 6.5.1: floating
            // overflow STORES "the largest possible floating point value ... with the sign of the
            // result"), so it is written before the trap, as every other rounding float op does.
            WriteOperandValue(fi.Operands[1], floatResult, DataType.F, 4);

            // Set status bits based on result
            ND500Float resultFloat = floatResult;
            regs.ST.Z = resultFloat.IsZero;
            regs.ST.S = resultFloat.IsNegative;
            regs.ST.C = false;
            regs.ST.O = false;

            // The rounding carried out of the largest single: FO and its trap (6.5.1).
            if (floatOverflow)
            {
                regs.ST.FO = true;
                cpu.TrapFloatingOverflow(regs.PC, "FCONVR floating overflow in the rounding");
            }

            // DEBUG: Logger.Log($"ND-500: FCONVR instruction implemented at PC={regs.PC:X8} (source: {sourceValue:X} -> float: {floatResult:X})", Logger.LogLevel.Machine);
        }
    }
}
