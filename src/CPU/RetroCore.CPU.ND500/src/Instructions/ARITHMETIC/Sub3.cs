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
        // ╔══════════════════════════════════════════════════════════════════════════════╗
        // ║                    ND-500 CARRY FLAG CONVENTION FOR SUBTRACTION              ║
        // ╠══════════════════════════════════════════════════════════════════════════════╣
        // ║                                                                              ║
        // ║  For subtraction A - B:                                                      ║
        // ║    C = 1  when A >= B (unsigned) - NO borrow occurred                        ║
        // ║    C = 0  when A <  B (unsigned) - borrow occurred                           ║
        // ║                                                                              ║
        // ║  PROOF from ND-500 Reference Manual (Page 194, SUBC instruction):            ║
        // ║    Operation: "Rn + C - subtrahend - 1 -> Rn"                                ║
        // ║    This equals: Rn - subtrahend - (1 - C)                                    ║
        // ║    If C=1 (no borrow):  Rn - subtrahend                                      ║
        // ║    If C=0 (borrow):     Rn - subtrahend - 1                                  ║
        // ║                                                                              ║
        // ║  DO NOT CHANGE WITHOUT CONSULTING THE ND-500 REFERENCE MANUAL!               ║
        // ║  Source: ND-05.009.4 EN ND-500 Reference Manual                              ║
        // ║                                                                              ║
        // ╚══════════════════════════════════════════════════════════════════════════════╝

        /// <summary>
        /// SUB3 - Extended Subtract (Three Operands)
        ///
        /// Format: tn SUB3 &lt;a/r/t&gt;, &lt;b/r/t&gt;, &lt;c/w/t&gt;
        ///
        /// Assembly:
        ///   BYn SUB3 (byte extended subtract)     Hex 0xFC54 + (n-1)
        ///   Hn SUB3  (halfword extended subtract) Hex 0xFC58 + (n-1)
        ///   Wn SUB3  (word extended subtract)     Hex 0x0084 + (n-1)
        ///   Fn SUB3  (float extended subtract)    Hex 0x0088 + (n-1)
        ///   Dn SUB3  (double extended subtract)   Hex 0x008C + (n-1)
        ///
        /// Operation: &lt;a&gt; - &lt;b&gt; -&gt; &lt;c&gt;
        ///
        /// Description:
        ///   The &lt;b&gt; operand is subtracted from the &lt;a&gt; operand and the result
        ///   is stored in the &lt;c&gt; operand location. This is a three-operand
        ///   version that allows subtraction without affecting any register contents.
        ///
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Integer overflow (O)
        ///   - Floating overflow (FO)
        ///   - Floating underflow (FU)
        ///
        /// Data status bits:
        ///   - difference = 0 -&gt; Z
        ///   - difference.signbit -&gt; S
        ///   - carry from most significant bit -&gt; C (integer)
        ///     IMPORTANT: C=1 means NO borrow (a &gt;= b), C=0 means borrow (a &lt; b)
        ///     See carry convention documentation block above.
        ///   - overflow -&gt; O
        ///   - floating underflow -&gt; FU (float)
        ///   - floating overflow -&gt; FO (float)
        ///
        /// Reference: ND-500 Reference Manual, Chapter 11 (Extended Arithmetic), Pages 186-187
        /// </summary>
        void Sub3()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 3)
            {
                cpu.TrapInstructionSequenceError(regs.PC, "SUB3 expects 3 operands");
                return;
            }

            // Float/double: a - b -> <c>. Portable path (helpers only): FloatFinish
            // sets Z,S / clears C,O (rule 4040) / sets+traps FU,FO. Storage is raw
            // IEEE-754 (matches the C reference and the validation suite).
            if (fi.DataType == DataType.F || fi.DataType == DataType.D)
            {
                // Exact and rounded once (manual 7.2.7), not host arithmetic - FloatExactOp.
                bool isDouble = fi.DataType == DataType.D;
                ulong fa = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
                ulong fb = ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth);
                ulong fr = FloatExactOp('-', fa, fb, isDouble, out uint fexc);
                WriteOperandValue(fi.Operands[2], fr, fi.DataType, fi.DataWidth);
                FloatArithmeticStatus(fr, fexc, isDouble, "SUB3");
                return;
            }

            // Read operand a value
            ulong aValue = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);

            // Read operand b value
            ulong bValue = ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth);

            // Perform subtraction: a - b
            ulong result = 0;
            bool overflow = false;
            bool carry = false;

            switch (fi.DataType)
            {
                case DataType.BY:
                {
                    sbyte aByte = (sbyte)(aValue & 0xFF);
                    sbyte bByte = (sbyte)(bValue & 0xFF);
                    int diff = aByte - bByte;
                    result = (ulong)(byte)(diff & 0xFF);
                    overflow = diff < -128 || diff > 127;

                    // ND-500 CARRY: C=1 means NO borrow (a >= b), C=0 means borrow (a < b)
                    // See ND-500 Reference Manual Page 194 for proof.
                    carry = (aValue & 0xFF) >= (bValue & 0xFF);
                }
                break;

                case DataType.H:
                {
                    short aHalf = (short)(aValue & 0xFFFF);
                    short bHalf = (short)(bValue & 0xFFFF);
                    int diff = aHalf - bHalf;
                    result = (ulong)(ushort)(diff & 0xFFFF);
                    overflow = diff < -32768 || diff > 32767;

                    // ND-500 CARRY: C=1 means NO borrow (a >= b), C=0 means borrow (a < b)
                    carry = (aValue & 0xFFFF) >= (bValue & 0xFFFF);
                }
                break;

                case DataType.W:
                {
                    int aWord = (int)(aValue & 0xFFFFFFFF);
                    int bWord = (int)(bValue & 0xFFFFFFFF);
                    long diff = (long)aWord - (long)bWord;
                    result = (ulong)(uint)(diff & 0xFFFFFFFF);
                    overflow = diff < int.MinValue || diff > int.MaxValue;

                    // ND-500 CARRY: C=1 means NO borrow (a >= b), C=0 means borrow (a < b)
                    carry = (aValue & 0xFFFFFFFF) >= (bValue & 0xFFFFFFFF);
                }
                break;

            }

            // Write result to operand c location
            WriteOperandValue(fi.Operands[2], result, fi.DataType, fi.DataWidth);

            // Update status flags based on result
            regs.ST.Z = (result == 0);
            regs.ST.S = IsNegativeResult(result, fi.DataType);
            regs.ST.C = carry;
            regs.ST.O = overflow;

            // Handle trap conditions (integer overflow)
            if (overflow)
            {
                cpu.TrapIntegerOverflow(regs.PC, "SUB3 integer overflow");
                return;
            }

            // DEBUG: Logger.Log($"ND-500: SUB3 instruction implemented at PC={regs.PC:X8} (a: {aValue:X}, b: {bValue:X} -> result: {result:X})", Logger.LogLevel.Machine);
        }
    }
}
