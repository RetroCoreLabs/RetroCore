//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// MUL4 - Multiply with Overflow to Register (Quad Multiplication)
        /// 
        /// Format: tn MUL4 &lt;a/r/t&gt;, &lt;b/r/t&gt;, &lt;c/w/t&gt;
        /// 
        /// Assembly:
        ///   BYn MUL4 (byte multiply with overflow)     Hex 0xFC7C + (n-1)
        ///   Hn MUL4  (halfword multiply with overflow) Hex 0xFC80 + (n-1)
        ///   Wn MUL4  (word multiply with overflow)     Hex 0x00C0 + (n-1)
        /// 
        /// Operation: &lt;a&gt; * &lt;b&gt; -&gt; &lt;c&gt;
        ///           overflow part -&gt; Rn
        /// 
        /// Description:
        ///   The &lt;a&gt; operand is multiplied by the &lt;b&gt; operand and the product
        ///   is stored in &lt;c&gt;. The upper half of the double-length result is
        ///   stored in the specified register. This instruction provides the
        ///   full precision result of multiplication for extended arithmetic.
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Integer overflow (O)
        /// 
        /// Data status bits:
        ///   - product = 0 -&gt; Z
        ///   - product.signbit -&gt; S
        ///   - overflow -&gt; O
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 11 (Extended Arithmetic)
        /// </summary>
        void Mul4()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 3)
            {
                cpu.TrapInstructionSequenceError(regs.PC, "MUL4 expects 3 operands");
                return;
            }

            if (fi.UsesFloatRegisters)
            {
                cpu.TrapInstructionSequenceError(regs.PC, "MUL4 requires integer registers");
                return;
            }

            // Read operands
            long operandA = (long)ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
            long operandB = (long)ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth);

            // Sign extend based on data type
            switch (fi.DataType)
            {
                case DataType.BY:
                    operandA = (sbyte)operandA;
                    operandB = (sbyte)operandB;
                    break;
                case DataType.H:
                    operandA = (short)operandA;
                    operandB = (short)operandB;
                    break;
                case DataType.W:
                    operandA = (int)operandA;
                    operandB = (int)operandB;
                    break;
            }

            // Perform full-width multiplication
            long fullProduct = operandA * operandB;

            // Extract lower and upper parts based on data type
            uint lowerPart = 0;
            uint upperPart = 0;
            bool overflow = false;

            switch (fi.DataType)
            {
                case DataType.BY:
                    lowerPart = (uint)(fullProduct & 0xFF);
                    upperPart = (uint)((fullProduct >> 8) & 0xFF);
                    overflow = (fullProduct < sbyte.MinValue || fullProduct > sbyte.MaxValue);
                    break;
                case DataType.H:
                    lowerPart = (uint)(fullProduct & 0xFFFF);
                    upperPart = (uint)((fullProduct >> 16) & 0xFFFF);
                    overflow = (fullProduct < short.MinValue || fullProduct > short.MaxValue);
                    break;
                case DataType.W:
                    lowerPart = (uint)(fullProduct & 0xFFFFFFFF);
                    upperPart = (uint)((fullProduct >> 32) & 0xFFFFFFFF);
                    overflow = (fullProduct < int.MinValue || fullProduct > int.MaxValue);
                    break;
            }

            // Write lower part to destination operand
            WriteOperandValue(fi.Operands[2], lowerPart, fi.DataType, fi.DataWidth);

            // Write upper part to specified register
            WriteIntegerRegister(fi.TargetRegister, upperPart);

            // Update status flags based on the LOWER (stored) part of the product, not the
            // full double-length product. The high half goes to Rn; Z/S describe what was
            // actually written to <c>. This matters on overflow: e.g. a product whose low
            // byte is 0 but whose full value is non-zero must still set Z. Mirrors the C
            // reference (Mul4.c), which failed 4 corpus cases when Z/S used the full product.
            regs.ST.C = false;   // manual 6.5.1: a data status bit the instruction's list does not name is reset
            regs.ST.O = overflow;

            bool signBit = false;
            switch (fi.DataType)
            {
                case DataType.BY:
                    regs.ST.Z = (lowerPart & 0xFF) == 0;
                    signBit = (lowerPart & 0x80) != 0;
                    break;
                case DataType.H:
                    regs.ST.Z = (lowerPart & 0xFFFF) == 0;
                    signBit = (lowerPart & 0x8000) != 0;
                    break;
                case DataType.W:
                    regs.ST.Z = (lowerPart & 0xFFFFFFFF) == 0;
                    signBit = (lowerPart & 0x80000000) != 0;
                    break;
            }
            regs.ST.S = signBit;

            // Handle overflow trap
            if (overflow)
            {
                cpu.TrapIntegerOverflow(regs.PC, "MUL4 integer overflow");
            }
        }
    }
}
