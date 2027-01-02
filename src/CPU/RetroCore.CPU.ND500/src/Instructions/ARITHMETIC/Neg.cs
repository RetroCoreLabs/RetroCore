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
        /// Neg - Negate register
        /// 
        /// Format: tn NEG
        /// 
        /// Assembly:
        ///   BYn NEG (byte register negate)  Hex 0xFE08 + (n-1)
        ///   Hn  NEG (halfword register negate) Hex 0xFE0C + (n-1)
        ///   Wn  NEG (word register negate)  Hex 0x0090 + (n-1)
        ///   Fn  NEG (float register negate) Hex 0x0094 + (n-1)
        ///   Dn  NEG (double float register negate) Hex 0x0094 + (n-1)
        /// 
        /// Operation: -Rn -&gt; Rn
        /// 
        /// Description:
        ///   The contents of the specified register are negated. An integer value 
        ///   is negated by taking the two's complement of its value. A floating 
        ///   point value is negated by inverting its sign bit. Byte and halfword 
        ///   negate will clear the upper part of the register.
        /// 
        ///   Integer overflow occurs if and only if the greatest negative integer 
        ///   is negated. Carry is zero except when integer zero is negated.
        /// 
        /// Trap conditions: Integer overflow (O)
        /// 
        /// Data status bits:
        ///   negated register = 0 -&gt; Z
        ///   negated register.signbit -&gt; S
        ///   carry -&gt; C
        ///   overflow -&gt; O
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 10.12
        /// </summary>
        void Neg()
        {
            var fi = regs.fetchedInstruction;

            // Read current register value
            ulong value = fi.UsesFloatRegisters
                ? (fi.DataType == DataType.F ? ReadFloatRegister(fi.TargetRegister) : ReadDoubleRegister(fi.TargetRegister))
                : ReadRegisterValue(fi.TargetRegister, fi.DataType, fi.DataWidth);

            ulong result;
            bool overflow = false;
            bool carry = false;

            if (fi.UsesFloatRegisters)
            {
                // Float/double negate = invert the sign bit, EXCEPT that negating (raw) ZERO yields
                // +0.0, NOT -0.0. The ND-5000 microcode NEG_F @003244 is a conditional ALU:
                // "C,ALU ALU,FZRO ALUF,XOR ... COND,MZRO" - when the operand is zero (MZRO) it FORCES
                // zero (FZRO -> +0.0); only a non-zero operand takes the XOR sign-flip. So NEG(0.0)=+0.0
                // (Z=1, S=0), matching the microword. The old unconditional "value ^ signbit" produced
                // -0.0 (0x80000000, S=1) and diverged on F1/D1 NEG of zero. nd500x Neg.c mirrors this.
                // MZRO is the RAW ALU zero (bits == 0), so only an all-zero operand is forced. [NEG zero +0.0 2026-07-25]
                // One operation code serves F and D, and both machines test the upper word alone (ND-500 000041B, ND-5000 003244B with TYP,F): an upper word of 0 is
                // not changed, and the lower word never is.
                if (fi.DataType == DataType.F)
                {
                    result = value == 0 ? 0u : (value ^ 0x80000000);
                    WriteFloatRegister(fi.TargetRegister, (uint)result);
                }
                else
                {
                    result = (value >> 32) == 0 ? value : (value ^ 0x8000000000000000ul);
                    WriteDoubleRegister(fi.TargetRegister, result);
                }

                // C is on after the negation of a floating 0. The manual says "Carry is zero except when integer zero is negated" (10.12); this is right after the
                // microprogram (ND-500 001143B and 001144B) and Norsk Data's test program N500-VERIFY, module FLOAT-COMP, on all three machines.
                carry = (uint)(fi.DataType == DataType.F ? value : value >> 32) == 0;
            }
            else
            {
                // Integer: two's complement
                result = (~value + 1);

                // Mask to data type and clear upper bits for BY/H
                result = MaskToDataType((uint)result, fi.DataType);
                WriteIntegerRegister(fi.TargetRegister, (uint)result);

                // Overflow: greatest negative negated
                switch (fi.DataType)
                {
                    case DataType.BY: overflow = (value == 0x80); break;
                    case DataType.H: overflow = (value == 0x8000); break;
                    case DataType.W: overflow = (value == 0x80000000); break;
                }

                // Carry: zero except when negating zero
                carry = (value == 0);
            }

            // Update status flags. Z and S of a D number are those of the upper word too: the status is saved from that word.
            if (fi.DataType == DataType.D)
            {
                SetStatusZSCO(result >> 32, DataType.W, carry, overflow);
                return;
            }
            SetStatusZSCO(result, fi.DataType, carry, overflow);
        }
    }
}
