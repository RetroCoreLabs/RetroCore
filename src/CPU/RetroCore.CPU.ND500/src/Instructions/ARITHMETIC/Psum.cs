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
        /// PSUM - Sum of products
        /// 
        /// Format: tn PSUM &lt;x/r/t&gt;, &lt;y/r/t&gt;
        /// 
        /// Assembly:
        ///   BYn PSUM (byte add and multiply)         Hex 0xFCF8+(n-1)
        ///   Hn  PSUM (halfword add and multiply)     Hex 0xFCFC+(n-1)
        ///   Wn  PSUM (word add and multiply)         Hex 0xFD00+(n-1)
        ///   Fn  PSUM (float add and multiply)        Hex 0xFD04+(n-1)
        ///   Dn  PSUM (double float add and multiply) Hex 0xFD08+(n-1)
        /// 
        /// Operation:
        ///   &lt;x&gt; * &lt;y&gt; + Rn → Rn
        /// 
        /// Description:
        ///   The &lt;x&gt; operand is multiplied by the &lt;y&gt; operand and the product 
        ///   is added to the contents of the specified register.
        ///   This is useful for computing dot products and accumulating sums.
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Integer overflow (O)
        ///   - Floating overflow (FO)
        ///   - Floating underflow (FU)
        /// 
        /// Data status bits:
        ///   result = 0              → Z
        ///   result.signbit          → S
        ///   carry from MSB          → C (integer only)
        ///   overflow                → O
        ///   floating underflow      → FU
        ///   floating overflow       → FO
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 11.20
        /// </summary>
        void Psum()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
            {
                // DEBUG: Logger.Log($"ND-500: PSUM expects 2 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Handle based on data type
            if (fi.DataType == DataType.F || fi.DataType == DataType.D)
            {
                // Floating-point PSUM: x * y + Rn -> Rn
                ulong xBits = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
                ulong yBits = ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth);
                ulong regBits = fi.DataType == DataType.F ? ReadFloatRegister(fi.TargetRegister) : ReadDoubleRegister(fi.TargetRegister);

                // Convert to IEEE 754 for calculation
                double fpX, fpY, fpReg;

                if (fi.DataType == DataType.F)
                {
                    ND500Float nd500X = (uint)xBits;
                    ND500Float nd500Y = (uint)yBits;
                    ND500Float nd500Reg = (uint)regBits;
                    fpX = nd500X.ToIeee754Single();
                    fpY = nd500Y.ToIeee754Single();
                    fpReg = nd500Reg.ToIeee754Single();
                }
                else // DataType.D
                {
                    ND500Double nd500X = xBits;
                    ND500Double nd500Y = yBits;
                    ND500Double nd500Reg = regBits;
                    fpX = nd500X.ToIeee754Double();
                    fpY = nd500Y.ToIeee754Double();
                    fpReg = nd500Reg.ToIeee754Double();
                }

                // Calculate: fpX * fpY + fpReg
                double product = fpX * fpY;
                double fpResult = product + fpReg;

                // Check for floating-point exceptions
                bool fpOverflow = false;
                bool fpUnderflow = false;

                if (double.IsInfinity(fpResult))
                {
                    fpOverflow = true;
                    regs.ST.FO = true;
                    cpu.TrapFloatingOverflow(regs.PC, "PSUM floating overflow");
                }
                else if (fpResult != 0.0 && Math.Abs(fpResult) < double.Epsilon)
                {
                    fpUnderflow = true;
                    regs.ST.FU = true;
                    cpu.TrapFloatingUnderflow(regs.PC, "PSUM floating underflow");
                }

                // Convert result back to ND-500 format
                ulong fpResultBits = 0;

                if (fi.DataType == DataType.F)
                {
                    float ieeeResult = (float)fpResult;
                    ND500Float nd500Result = ND500Float.FromIeee754Single(ieeeResult);
                    fpResultBits = nd500Result.Bits;
                    WriteFloatRegister(fi.TargetRegister, (uint)fpResultBits);
                }
                else
                {
                    ND500Double nd500Result = ND500Double.FromIeee754Double(fpResult);
                    fpResultBits = nd500Result.Bits;
                    WriteDoubleRegister(fi.TargetRegister, fpResultBits);
                }

                // Update status flags
                regs.ST.Z = (fpResult == 0.0);
                regs.ST.S = (fpResult < 0.0);
                regs.ST.C = false;  // No carry in floating-point
                regs.ST.O = false;  // No integer overflow

                // DEBUG: Logger.Log($"ND-500: PSUM floating-point implemented at PC={regs.PC:X8} (x: {xBits:X}, y: {yBits:X}, reg: {regBits:X} -> result: {fpResultBits:X}", Logger.LogLevel.Machine);
                return;
            }

            // Integer PSUM: x * y + Rn -> Rn
            ulong regValue = ReadIntegerRegister(fi.TargetRegister);
            ulong intX = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
            ulong intY = ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth);

            // Perform: intX * intY + regValue -> regValue
            // ND-05.009.4 11.20 data status bits: "carry from most significant bit -> C
            // (integer)". The carry out of bit (width-1) of the add depends only on the low
            // width bits of the two addends, so C = (low(x*y) + low(Rn)) > max unsigned value.
            // (It used to compare the signed exact sum with the unsigned maximum, which is not
            // a carry out of the top bit: -10 + 10 gave C=0 although the byte add carries.)
            ulong intResult;
            bool intOverflow = false;
            bool intCarry = false;

            switch (fi.DataType)
            {
                case DataType.BY:
                {
                    sbyte xVal = (sbyte)intX;
                    sbyte yVal = (sbyte)intY;
                    sbyte regVal = (sbyte)regValue;
                    int temp = xVal * yVal + regVal;
                    intResult = (ulong)(byte)temp;
                    intOverflow = (temp < sbyte.MinValue || temp > sbyte.MaxValue);
                    intCarry = ((uint)(byte)(xVal * yVal) + (byte)regVal) > 0xFF;
                    break;
                }
                case DataType.H:
                {
                    short xVal = (short)intX;
                    short yVal = (short)intY;
                    short regVal = (short)regValue;
                    int temp = xVal * yVal + regVal;
                    intResult = (ulong)(ushort)temp;
                    intOverflow = (temp < short.MinValue || temp > short.MaxValue);
                    intCarry = ((uint)(ushort)(xVal * yVal) + (ushort)regVal) > 0xFFFF;
                    break;
                }
                case DataType.W:
                {
                    int xVal = (int)intX;
                    int yVal = (int)intY;
                    int regVal = (int)regValue;
                    long temp = (long)xVal * (long)yVal + (long)regVal;
                    intResult = (ulong)(uint)temp;
                    intOverflow = (temp < int.MinValue || temp > int.MaxValue);
                    intCarry = ((ulong)(uint)((long)xVal * yVal) + (uint)regVal) > 0xFFFFFFFF;
                    break;
                }
                default:
                    // DEBUG: Logger.Log($"ND-500: PSUM invalid data type {fi.DataType} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                    return;
            }

            // Mask and write result
            uint maskedResult = MaskToDataType((uint)intResult, fi.DataType);
            WriteIntegerRegister(fi.TargetRegister, maskedResult);

            // Update status flags
            regs.ST.Z = (maskedResult == 0);
            regs.ST.S = ((maskedResult & (1u << ((fi.DataWidth * 8) - 1))) != 0);
            regs.ST.C = intCarry;
            regs.ST.O = intOverflow;
        }
    }
}
