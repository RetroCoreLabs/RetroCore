//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// The ND-5000 B30 float-TEST mask, held in SRF-word 4 and applied by the microword at
        /// <c>0o3001</c> as <c>ALU,AND A,SRF4 B,SC1</c>.
        /// </summary>
        /// <remarks>
        /// It covers the exponent and the top mantissa bits, NOT the whole magnitude
        /// (<c>0x7FFFFFFF</c>), so a value can be non-zero and still mask to zero. That is exactly
        /// why the sign and the zero tests below use DIFFERENT masks and must not be merged.
        /// </remarks>
        private const uint FloatTestMaskSrf4 = 0x7FC00000;

        /// <summary>
        /// Test - Test against zero
        /// 
        /// Format: t TEST &lt;operand/r/t&gt;
        /// 
        /// Assembly:
        ///   BI TEST (bit test against zero)   Hex 0x0041
        ///   BY TEST (byte test against zero)  Hex 0x0042
        ///   H  TEST (halfword test against zero) Hex 0x0043
        ///   W  TEST (word test against zero)  Hex 0x0044
        ///   F  TEST (float test against zero) Hex 0x0045
        ///   D  TEST (double test against zero) Hex 0x0046
        /// 
        /// Operation: &lt;operand&gt; - 0
        /// 
        /// Description:
        ///   This instruction is similar to comparing two operands, except that 
        ///   the second operand is implicitly zero.
        /// 
        /// Trap conditions: Addressing traps
        /// 
        /// Data status bits:
        ///   result = 0 -&gt; Z
        ///   result.signbit XOR Overflow -&gt; S
        ///   1 -&gt; C (integer)
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 10.11
        /// </summary>
        void Test()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
                return;

            // Read operand
            ulong value = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);

            // Float/double: derive Z/S from the raw IEEE-754 bits using only bit masks
            // (portable, magnitude-based zero test so -0.0 still sets Z). No C for float;
            // clear O. Matches the C reference.
            if (fi.DataType == DataType.F || fi.DataType == DataType.D)
            {
                // The result is value minus zero, an arithmetic operation, and an operand
                // whose exponent field is zero "is treated as exactly zero, with no respect
                // to the sign nor the mantissa" (manual 7.2.5). A minus zero therefore tests
                // as Z set and S clear, at both widths; the double branch was reading the raw
                // sign bit and setting S for it. Microcode F TEST @000252, D TEST @000253.
                bool isDouble = fi.DataType == DataType.D;
                ulong exponent = isDouble ? (value >> 54) & 0x1FF : (value >> 22) & 0x1FF;
                bool sign = isDouble ? (value & 0x8000000000000000ul) != 0
                                     : (value & 0x80000000ul) != 0;
                regs.ST.Z = false;
                regs.ST.S = false;
                regs.ST.C = false;
                regs.ST.O = false;
                if (exponent == 0) regs.ST.Z = true;
                else if (sign) regs.ST.S = true;
                return;
            }

            // Test against zero (result = value - 0 = value)
            regs.ST.Z = (value == 0);

            // C flag for integer test-against-zero.
            //
            // EXCEPTION - BIT (BI) test sets NO carry (C=0), NOT 1. The real ND-5000 B30
            // microcode is ground truth here: the TEST_BI tail at CS 003243 is
            //   ALU,B-A CRY,ONE A,BM10(=256) B,SC5 ST,SAVC
            // i.e. it computes SC5(0 or 1) - 256, which produces NO carry-out, so C=0.
            // The manual 10.11 generic "1 -> C (integer)" does NOT hold for the BI width;
            // the microcode wins. Ronny-adjudicated over manual 10.11 (LIND-style
            // "macrocode/functional may be wrong, verify vs microcode"). Scoped to BI ONLY:
            // BY/H/W keep the manual's integer "1 -> C" semantics below.
            // That is the ND-5000 only. The microcode of the ND-500 sets C for BI too, as the manual says.
            // Sign bit (no XOR overflow for test against zero). The helper resets C and O,
            // so the named C is set AFTER it, not before.
            SetStatusZS(value, fi.DataType);
            regs.ST.C = fi.DataType != DataType.BI || cpu.Generation == Servicer.Nd500Generation.ND500;
        }
    }
}
