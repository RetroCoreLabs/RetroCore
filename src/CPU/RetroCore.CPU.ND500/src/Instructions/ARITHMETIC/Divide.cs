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
        /// DIV (/) - Divide register by operand
        /// 
        /// Format: tn / &lt;operand/r/t&gt;
        /// 
        /// Assembly:
        ///   BYn / (byte divide)     Hex 0xFC4C + (n-1)
        ///   Hn /  (halfword divide) Hex 0xFC50 + (n-1)
        ///   Wn /  (word divide)     Hex 0x0078 + (n-1)
        ///   Fn /  (float divide)    Hex 0x007C + (n-1)
        ///   Dn /  (double divide)   Hex 0x0080 + (n-1)
        /// 
        /// Operation: Rn / &lt;operand&gt; -&gt; Rn
        /// 
        /// Description:
        ///   The contents of the specified register are divided by the 
        ///   &lt;operand&gt;. The quotient is stored in the register. The remainder 
        ///   is discarded. Division by zero causes a divide by zero trap.
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Divide by zero (DZ)
        ///   - Integer overflow (O)
        ///   - Floating overflow (FO)
        ///   - Floating underflow (FU)
        /// 
        /// Data status bits:
        ///   - quotient = 0 -&gt; Z
        ///   - quotient.signbit -&gt; S
        ///   - overflow -&gt; O
        ///   - divisor = 0 -&gt; DZ
        ///   - floating underflow -&gt; FU (float)
        ///   - floating overflow -&gt; FO (float)
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 11 (Basic Arithmetic)
        /// </summary>
        void Divide()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: DIV expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            if (fi.UsesFloatRegisters)
            {
                // Exact and rounded once (manual 7.2.7), not host arithmetic - FloatExactOp,
                // which also recognises a divisor whose exponent field is zero as a zero (7.2.5)
                // and stores the largest value with the dividend's sign for it (6.5.1, DZ).
                bool isDouble = fi.DataType == DataType.D;
                ulong fa = ReadRegisterValue(fi.TargetRegister, fi.DataType, fi.DataWidth);
                ulong fb = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
                ulong fr = FloatExactOp('/', fa, fb, isDouble, out uint fexc);
                WriteRegisterValue(fi.TargetRegister, fr, fi.DataType, fi.DataWidth);
                FloatArithmeticStatus(fr, fexc, isDouble, "DIV");
                return;
            }

            // Integer division
            ulong regValue = ReadIntegerRegister(fi.TargetRegister);
            ulong divisor = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);

            // Check for divide by zero
            if (divisor == 0)
            {
                // The ND-500 integer divide is a non-restoring hardware algorithm: on a zero
                // divisor it runs the full shift/subtract recurrence, which leaves the quotient
                // register saturated at the LARGEST-MAGNITUDE value OF THE DIVIDEND'S SIGN before
                // the divide-by-zero trap fires - NOT unconditionally the max positive. This was
                // adjudicated against the real B30 microcode (2026-07-26): the integer divide-by-
                // zero handling BRANCHES on the dividend sign at @024133
                // (C,ALU ALU,A ALUF,ADRC ... COND,MSGN -> INTDN):
                //   - POSITIVE dividend -> @024134-024135 (OR A,BM14 [=1<<octal14=DZ bit12] ST,LOAD):
                //     quotient = max positive (W 0x7FFFFFFF, H 0x7FFF, BY 0x7F), S = 0.
                //   - NEGATIVE dividend -> INTDN @024136-024140 (OR A,SARG=010200 [=DZ bit12 + S
                //     bit7] ST,LOAD): quotient = MIN / most negative (W 0x80000000, H 0x8000,
                //     BY 0x80), S = 1.
                // Traced microword: -12/0 -> X1=0x80000000 S=1; +5/0 -> X1=0x7FFFFFFF S=0. The
                // earlier "always max positive" fix (nd500x ddda6ea) only covered positive
                // dividends and diverged on every NEGATIVE-dividend div-by-zero vector. The sign of
                // the saturated quotient IS the dividend sign, and S reflects that sign.
                // [DIV-by-zero saturation sign 2026-07-26]
                // A ZERO DIVIDEND IS NOT SATURATED - it stays zero, and S stays clear.
                //
                // The recurrence explanation above says why: the non-restoring algorithm builds
                // the quotient by shifting the dividend left, so with a dividend of zero nothing
                // ever becomes non-zero and the register comes out 0 rather than the max magnitude.
                // Saturating unconditionally made 0/0 produce 0x7F.
                //
                // MEASURED 2026-08-31 on the real MICRO-5800-B30 through MacroInstructionOracle
                // (DivideByZeroOracleDiagTests), byte width, divisor 0:
                //
                //   dividend   microword B30      this core, before
                //   0x00       0x00     S=0       0x7F  S=0     <- the bug
                //   0x64       0x7F     S=0       0x7F  S=0
                //   0xAA       0x80     S=1       0x80  S=1
                //   0xFF       0x80     S=1       0x80  S=1
                //
                // The corpus agrees with the microcode on the zero case (Div_DivZeroByZero_TRAP_0
                // expects 0), so two INDEPENDENT sources say 0 and only this core said 0x7F. That
                // is what makes this the safe fix; see the header note about the other rows, where
                // the corpus and the microcode disagree and the corpus is the one that is wrong.
                // Quotient and status as DIV_INT leaves them; see IntegerDivideByZero.
                WriteIntegerRegister(fi.TargetRegister,
                    IntegerDivideByZero((uint)regValue, fi.DataType));
                cpu.TrapDivideByZero(regs.PC, $"DIV divide by zero: {DivZeroContext(fi)}");
                return;
            }

            regs.ST.DZ = false;

            // Perform signed division
            long quotient;
            bool overflow = false;

            switch (fi.DataType)
            {
                case DataType.BY:
                {
                    sbyte dividend = (sbyte)regValue;
                    sbyte div = (sbyte)divisor;
                    if (dividend == sbyte.MinValue && div == -1)
                    {
                        overflow = true;
                        quotient = dividend;
                    }
                    else
                    {
                        quotient = dividend / div;
                    }
                    break;
                }
                case DataType.H:
                {
                    short dividend = (short)regValue;
                    short div = (short)divisor;
                    if (dividend == short.MinValue && div == -1)
                    {
                        overflow = true;
                        quotient = dividend;
                    }
                    else
                    {
                        quotient = dividend / div;
                    }
                    break;
                }
                case DataType.W:
                {
                    int dividend = (int)regValue;
                    int div = (int)divisor;
                    if (dividend == int.MinValue && div == -1)
                    {
                        overflow = true;
                        quotient = dividend;
                    }
                    else
                    {
                        quotient = dividend / div;
                    }
                    break;
                }
                default:
                    // DEBUG: Logger.Log($"ND-500: DIV invalid data type {fi.DataType} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                    return;
            }

            // Mask and write result
            uint maskedResult = MaskToDataType((uint)quotient, fi.DataType);
            WriteIntegerRegister(fi.TargetRegister, maskedResult);

            // Update status flags. C is not named for "/" and is reset:
            // manual 6.5.1: a data status bit the instruction's list does not name is reset
            regs.ST.C = false;
            regs.ST.Z = (maskedResult == 0);
            regs.ST.O = overflow;

            // Set sign bit
            bool signBit = false;
            switch (fi.DataType)
            {
                case DataType.BY: signBit = ((maskedResult & 0x80) != 0); break;
                case DataType.H: signBit = ((maskedResult & 0x8000) != 0); break;
                case DataType.W: signBit = ((maskedResult & 0x80000000) != 0); break;
            }
            regs.ST.S = signBit;
        }
    }
}
