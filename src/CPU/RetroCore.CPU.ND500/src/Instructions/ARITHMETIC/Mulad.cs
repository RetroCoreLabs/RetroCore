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
        /// MULAD - Multiply and Add
        /// 
        /// Format: tn MULAD &lt;x/r/t&gt;,&lt;y/r/t&gt;
        /// 
        /// Assembly:
        ///   BYn MULAD (byte multiply and add)         Hex 0xFCE8 + (n-1)
        ///   Hn MULAD  (halfword multiply and add)     Hex 0xFCEC + (n-1)
        ///   Wn MULAD  (word multiply and add)         Hex 0x00A8 + (n-1)
        ///   Fn MULAD  (float multiply and add)        Hex 0xFCF0 + (n-1)
        ///   Dn MULAD  (double float multiply and add) Hex 0xFCF4 + (n-1)
        /// 
        /// Operation: Rn * &lt;x&gt; + &lt;y&gt; -&gt; Rn
        /// 
        /// Description:
        ///   The register contents are multiplied by &lt;x&gt;, &lt;y&gt; is added to 
        ///   the product, and the result is stored in the register.
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Integer overflow (O)
        ///   - Floating overflow (FO)
        ///   - Floating underflow (FU)
        /// 
        /// Data status bits:
        ///   - result = 0 -&gt; Z
        ///   - result.signbit -&gt; S
        ///   - carry from most significant bit -&gt; C (integer)
        ///   - overflow -&gt; O
        ///   - floating underflow -&gt; FU
        ///   - floating overflow -&gt; FO
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 11.19
        /// </summary>
        void Mulad()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
            {
                // DEBUG: Logger.Log($"ND-500: MULAD expects 2 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            if (fi.UsesFloatRegisters)
            {
                // Float/double: Rn * x + y -> Rn. Portable path (helpers only): FloatFinish
                // sets Z,S / clears C,O (rule 4040) / sets+traps FU,FO. Register and operand
                // storage is ND-500 NATIVE bias-256 (helpers convert native<->IEEE; matches
                // the C reference and ND-500 Reference Manual sections 2.5.1.4 / 2.5.3.6).
                // TWO operations, each rounded once (manual 7.2.7): MULADF @002633 issues the
                // multiply and MULADF_01 @027220 the add, and ST,ACCF accumulates the status of
                // both. A single host expression rounds once and loses the intermediate.
                bool isDouble = fi.DataType == DataType.D;
                ulong fa = ReadRegisterValue(fi.TargetRegister, fi.DataType, fi.DataWidth);
                ulong fx = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
                ulong fy = ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth);
                ulong fp = FloatExactOp('*', fa, fx, isDouble, out uint fexc);
                ulong fr = FloatExactOp('+', fp, fy, isDouble, out uint fexc2);
                if (isDouble)
                {
                    WriteDoubleRegister(fi.TargetRegister, fr);
                }
                else
                {
                    WriteFloatRegister(fi.TargetRegister, (uint)fr);
                }
                FloatArithmeticStatus(fr, fexc | fexc2, isDouble, "MULAD");
                return;
            }

            // Integer multiply and add
            ulong regValue = ReadIntegerRegister(fi.TargetRegister);
            ulong x = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
            ulong y = ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth);

            // Perform: Rn * x + y, MODELLING THE HARDWARE'S TWO SEPARATE STEPS.
            //
            // The product is TRUNCATED TO THE DATA-TYPE WIDTH BEFORE the addend is added, because
            // that is what the machine does: MICRO-5800-B30 MULADW (002627..002631) issues
            // AAP2,IMUL with the product landing in the 32-bit scratch SC7, saves the multiply's
            // status with ST,SAVM, and only then adds - ALU,A+B A,SC7 B,SC5. Computing the whole
            // thing in wider arithmetic and truncating once at the end gives a different carry.
            //
            // CARRY IS THE ADD'S CARRY-OUT, NOT "the true result exceeded the width".
            // [CORRECTED 2026-07-25 - the previous code had `carry = (temp > 0xFFFFFFFF)` on the
            // full-precision product+addend, which attributes the MULTIPLY's excess to C. The
            // ND-500 Reference Manual settles it by comparison:
            //     11.1  ADD    - "carry from most significant bit -> C (integer)"      C present
            //     11.7  MUL    - Z, S, O, FU, FO only                                  C ABSENT
            //     11.19 MULAD  - "carry from most significant bit -> C (integer)"      C present
            // MULAD is MUL followed by ADD; C is absent from MUL, present in ADD, and appears in
            // MULAD with ADD's exact wording - so C comes from the ADD. The multiply's excess is
            // already reported through O ("overflow -> O"), so folding it into C double-counted it.
            // The old form also never set C AT ALL for BY/H (the `carry` local was assigned only in
            // the W branch), although the manual scopes C to every integer type.
            // Verified against the real microcode by the differential oracle. The golden vectors in
            // RetroCore.CPU.ND500.Tests/TestData/JsonTests were generated from the OLD behaviour and must
            // be regenerated; until they are, ARITHMETIC_mulad C bits in them are stale.]
            ulong result;
            bool overflow = false;
            bool carry = false;

            int width = fi.DataWidth;               // 1 = BY, 2 = H, 4 = W
            int typeBits = width * 8;
            if (width != 1 && width != 2 && width != 4)
            {
                // DEBUG: Logger.Log($"ND-500: MULAD invalid data type {fi.DataType} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Sign-extend the three inputs from their data-type width.
            long reg = SignExtendToWidth(regValue, width);
            long xVal = SignExtendToWidth(x, width);
            long yVal = SignExtendToWidth(y, width);

            // Step 1: multiply. Overflow if the true product does not fit the SIGNED width - this is
            // the AAP's multiply-overflow latch that ST,SAVM captures.
            long trueProduct = reg * xVal;
            long signedMin = -(1L << (typeBits - 1));
            long signedMax = (1L << (typeBits - 1)) - 1;
            bool mulOverflow = trueProduct < signedMin || trueProduct > signedMax;

            // The truncated product is what actually reaches the adder.
            ulong widthMask = (1UL << typeBits) - 1;
            ulong product = (ulong)trueProduct & widthMask;
            ulong addend = (ulong)yVal & widthMask;

            // Step 2: add at the data-type width. C is the carry OUT of the most significant bit -
            // a property of this binary addition, independent of whether the true value fit.
            ulong sum = product + addend;
            carry = (sum & ~widthMask) != 0;
            result = sum & widthMask;

            // Signed overflow of the ADD: both addends share a sign that differs from the result's.
            long signedProduct = SignExtendToWidth(product, width);
            long signedSum = SignExtendToWidth(result, width);
            bool addOverflow = ((signedProduct < 0) == (yVal < 0)) && ((signedSum < 0) != (signedProduct < 0));

            // O is STICKY across the two steps: the microcode saves the multiply's status with
            // ST,SAVM and then ACCUMULATES the add's with ST,ACCA, so an overflow in EITHER shows.
            overflow = mulOverflow || addOverflow;

            // Mask and write result
            uint maskedResult = MaskToDataType((uint)result, fi.DataType);
            WriteIntegerRegister(fi.TargetRegister, maskedResult);

            // Update status flags
            regs.ST.Z = (maskedResult == 0);
            regs.ST.S = ((maskedResult & (1u << ((fi.DataWidth * 8) - 1))) != 0);
            regs.ST.C = carry;
            regs.ST.O = overflow;
        }

        /// <summary>
        /// Sign-extends the low <paramref name="width"/> bytes of a raw value to a signed 64-bit
        /// value, so multiply/add arithmetic can be done at full precision while the OPERANDS keep
        /// their data-type meaning.
        /// </summary>
        /// <param name="raw">Raw register/operand bits; only the low <paramref name="width"/> bytes are used.</param>
        /// <param name="width">Data-type width in bytes: 1 = BY, 2 = H, 4 = W.</param>
        private static long SignExtendToWidth(ulong raw, int width)
        {
            switch (width)
            {
                case 1: return (sbyte)raw;
                case 2: return (short)raw;
                case 4: return (int)raw;
                default: return (long)raw;
            }
        }
    }
}
