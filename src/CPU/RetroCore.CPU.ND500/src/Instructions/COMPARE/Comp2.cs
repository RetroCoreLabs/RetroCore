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
        /// Comp2 - Compare two operands
        /// 
        /// Format: t COMP2 &lt;op1/r/t&gt;,&lt;op2/r/t&gt;
        /// 
        /// Assembly:
        ///   BI COMP2 (bit compare)      Hex 0xFC15
        ///   BY COMP2 (byte compare)     Hex 0x002D
        ///   H  COMP2 (halfword compare) Hex 0xFC16
        ///   W  COMP2 (word compare)     Hex 0x002E
        ///   F  COMP2 (float compare)    Hex 0x002F
        ///   D  COMP2 (double float compare) Hex 0x0040
        /// 
        /// Operation: &lt;op1&gt; - &lt;op2&gt;
        /// 
        /// Description:
        ///   The compare two operands instruction subtracts the second operand 
        ///   from the first. The result sets the data status bits accordingly, 
        ///   but the result is otherwise discarded.
        /// 
        /// Trap conditions: Addressing traps, Floating underflow (FU), Floating overflow (FO)
        /// 
        /// Data status bits:
        ///   result = 0 -&gt; Z
        ///   result.signbit XOR Overflow -&gt; S
        ///   C = 1 if NO borrow (op1 >= op2 unsigned), C = 0 if borrow
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 10.10
        /// </summary>
        void Comp2()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
                return;

            // Floating compares (F/D COMP2) must compare as IEEE FLOATS, not raw integer bit
            // patterns. Doing integer subtraction on ND float bits sets S/C (and Z for some
            // encodings, e.g. +0.0 vs -0.0) wrong, which flips the conditional branch that
            // consumes them - e.g. the freelist size-bucket rounding at 0x0802CED9 (d comp2 /
            // if = go). Compare the decoded IEEE values instead. Ported 2026-07-14 from nd500x
            // Comp2.c. op1 - op2: Z = equal, S = op1 < op2 (result sign), C = no borrow (op1 >= op2).
            if (fi.DataType == DataType.F || fi.DataType == DataType.D)
            {
                // F COMP2 runs COMP2F @002155 and D COMP2 runs COMP2D @002161: an AAP floating
                // subtract, formed exactly (FloatExactOp), then ST,SAVF with C cleared.
                bool isDouble = fi.DataType == DataType.D;
                ulong fa = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
                ulong fb = ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth);
                ulong fd = FloatExactOp('-', fa, fb, isDouble, out uint fexc);
                FloatCompareStatus(fd, fexc, isDouble);
                return;
            }

            // Read both operands.
            //
            // WIDTH INVARIANT (why the 64-bit "result == 0" below is correct):
            // ReadOperandValue returns every integer operand already bounded to the
            // datatype width - memory reads zero-extend (ReadMemoryValue), and constants
            // are sign-extended WITHIN the type width and then zero-extended to 64 bits
            // (SignExtendConstant: e.g. H immediate -1 -> (ulong)(ushort)0xFFFF =
            // 0x000000000000FFFF, matching a memory halfword 0xFFFF). Because both
            // operands occupy only the low <width> bits, their difference is 0 exactly
            // when the <width>-bit values are equal, so deriving Z from the full 64-bit
            // result needs no extra masking here.
            //
            // The nd500x reference had a bug here (Comp2.c, fixed their commit 2848b05):
            // it sign-extended the immediate to full 64 bits while zero-extending the
            // memory halfword, so 0x000000000000FFFF - 0xFFFFFFFFFFFFFFFF = 0x10000 != 0
            // wrongly cleared Z on equal halfwords. C# does not have that bug because the
            // constant is truncated to the type width BEFORE the subtraction (above).
            // Bound both operands to the datatype width. Memory/constant operands already
            // arrive width-bounded (see invariant above), but a REGISTER operand comes from
            // ReadIntegerRegister UNMASKED (full 32-bit), so an H/BY COMP2 on a register with
            // dirty upper bits would mis-set Z/C without this. Masking is a no-op for the
            // already-bounded cases and mirrors the nd500x reference.
            ulong mask = DataTypeWidthMask(fi.DataType);
            ulong op1 = mask & ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
            ulong op2 = mask & ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth);

            // Perform subtraction (result not stored)
            ulong result = op1 - op2;

            // ND-500 convention: C=1 means NO borrow (op1 >= op2 unsigned)
            // This matches the conditional jump table where IF>>= GO jumps when C=1
            bool carry = (op1 >= op2);
            bool overflow = DetectSubOverflow(op1, op2, result, fi.DataType);

            // Update status flags
            regs.ST.Z = (result == 0);
            regs.ST.C = carry;
            regs.ST.O = false;   // the list does not name O, so it is reset (6.5.1)

            // Sign bit XOR overflow
            bool signBit = false;
            switch (fi.DataType)
            {
                // BI (bit) compare: microword COMP2_BI @003241 subtracts as a BYTE
                // (ALU,A-B ... TYP,BY), so the true-comparison sign is the BYTE sign (0x80) of the
                // single-bit diff, NOT bit 0. Same adjudication as Comp.cs (CS 003234): bit-0 sign
                // wrongly flagged a +1 diff as negative. See MacroOracleBitTestCorpusTests +
                // project_nd500_three_core_json_conformance.
                case DataType.BI: signBit = (result & 0x80) != 0; break;
                case DataType.BY: signBit = (result & 0x80) != 0; break;
                case DataType.H: signBit = (result & 0x8000) != 0; break;
                case DataType.W:
                case DataType.F: signBit = (result & 0x80000000) != 0; break;
                case DataType.D: signBit = (result & 0x8000000000000000ul) != 0; break;
            }
            regs.ST.S = signBit ^ overflow;
        }
    }
}
