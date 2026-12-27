//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.Microcode.ND5000UC
{
    /// <summary>
    /// The ND-5000 ALU: the 16 operations of the ALU field with carry select, updating the
    /// micro-status flags.
    /// </summary>
    /// <remarks>
    /// Operation semantics from microcode-5000-def.json (ND-05.022.1 Appendix A):
    /// 0 FZRO, 1 ADIRC (complement), 2 AND, 3 ANDCB, 4 A (pass + carry), 5 XOR, 6 ANDCA,
    /// 7 OR, 8 A-1, 9 A/2, 10 A-B, 11 (A-B)*2, 12 (A+B)/2, 13 A+B, 14 B-A, 15 (A+B)*2.
    /// Carry select: 0 = zero, 1 = CRY,ONE, 2 = CRY,C (main-status C), 3 = CRY,MC (micro
    /// carry). Subtracts are A + NOT B + carry-in, so carry-in 0 gives A-B-1 and CRY,ONE
    /// gives A-B (the "carry selects -1 or +C" note in the definition).
    /// Micro-status (MZRO/MSGN/MCRY/MOVFL) updates on every operation; shift-right ops put
    /// the carry into bit 31 per the definition ("FBUS(31) = CARRY").
    /// All arithmetic is 32-bit; data-type width handling is a memory/BCD concern and is
    /// wired later [OPEN, see docs\TICK-MODEL.md].
    /// </remarks>
    public static class Alu
    {
        /// <summary>
        /// Executes one ALU operation and updates the micro-status flags.
        /// </summary>
        /// <param name="regs">
        /// The register file; supplies CRY,C / CRY,MC carry-in sources and receives the
        /// micro-status result flags.
        /// </param>
        /// <param name="op">
        /// The 4-bit ALU operation (ALU_TRUE_ALU or ALU_FALSE_ALU value).
        /// </param>
        /// <param name="carrySelect">
        /// The 2-bit carry select (0 zero, 1 one, 2 main-status C, 3 micro carry).
        /// </param>
        /// <param name="a">
        /// The A operand.
        /// </param>
        /// <param name="b">
        /// The B operand.
        /// </param>
        /// <param name="dataType">
        /// The word's DATATYPE field: masks the F-bus result and the zero/sign flags to
        /// the operand width (TYP,HW = 16 bits, TYP,BY = 8 bits; word/float = 32).
        /// Calibrated from B30 SHIFT_ROT's <c>ALU,A TYP,BY A,Q</c> byte extract at 017072.
        /// Carry/overflow stay 32-bit [OPEN - refine against width-sensitive routines].
        /// </param>
        /// <returns>
        /// The width-masked result (F bus value).
        /// </returns>
        public static uint Execute(Registers regs, int op, int carrySelect, uint a, uint b, int dataType)
        {
            uint carryIn = carrySelect switch
            {
                1 => 1u,
                2 => regs.Cry != 0 ? 1u : 0u,
                3 => regs.MCry != 0 ? 1u : 0u,
                _ => 0u,
            };

            uint result;
            int carryOut = 0;
            int overflow = 0;
            // Raw per-bit signed-overflow accumulator (x^result)&(y^result) from the last Add,
            // kept at full 32-bit width so the width-masking block can extract the overflow at the
            // DATATYPE sign bit into MOvflWidth WITHOUT altering the 32-bit MOvfl. Zero for the
            // non-Add (logical/shift) ops, which carry no signed overflow.
            uint ovflBits = 0;
            // Raw per-bit carry chain (x^y^result) from the last Add - lets the width block sample the
            // carry OUT of the DATATYPE top bit into MCryWidth WITHOUT altering the 32-bit MCry that
            // internal microloops read. Zero for non-Add ops (logical: no carry).
            uint carryBits = 0;

            switch (op)
            {
                case 0: // ALU,FZRO - force zero output.
                    result = 0;
                    break;
                case 1: // ALU,ADIRC - A complemented.
                    result = ~a;
                    break;
                case 2: // ALU,AND
                    result = a & b;
                    break;
                case 3: // ALU,ANDCB - A AND (NOT B).
                    result = a & ~b;
                    break;
                case 4: // ALU,A - A direct through the ALU; carry-in adds (CRY,ONE => A+1).
                    result = Add(a, 0, carryIn, ref carryOut, ref overflow, ref ovflBits, ref carryBits);
                    break;
                case 5: // ALU,XOR
                    result = a ^ b;
                    break;
                case 6: // ALU,ANDCA - (NOT A) AND B.
                    result = ~a & b;
                    break;
                case 7: // ALU,OR
                    result = a | b;
                    break;
                case 8: // ALU,A-1 - decrement A (carry-in restores: CRY,ONE => A).
                    result = Add(a, 0xFFFFFFFFu, carryIn, ref carryOut, ref overflow, ref ovflBits, ref carryBits);
                    break;
                case 9: // ALU,A,/2 - FBUS = A/2, FBUS(31) = carry-in.
                    result = (a >> 1) | (carryIn << 31);
                    carryOut = (int)(a & 1);
                    break;
                case 10: // ALU,A-B - A + NOT B + carry-in.
                    result = Add(a, ~b, carryIn, ref carryOut, ref overflow, ref ovflBits, ref carryBits);
                    break;
                case 11: // ALU,A-B,*2 - FBUS = (A-B)*2, FBUS(00) = 0.
                {
                    uint preShift = Add(a, ~b, carryIn, ref carryOut, ref overflow, ref ovflBits, ref carryBits);
                    // Latch the ADDER MSB before the shift - the divide loop's true
                    // remainder sign (see Registers.DivStepSign).
                    regs.DivStepSign = (int)(preShift >> 31);
                    result = preShift << 1;
                }
                break;
                case 12: // ALU,A+B,/2 - FBUS = (A+B)/2, FBUS(31) = carry out.
                    result = Add(a, b, carryIn, ref carryOut, ref overflow, ref ovflBits, ref carryBits);
                    result = (result >> 1) | ((uint)carryOut << 31);
                    break;
                case 13: // ALU,A+B
                    result = Add(a, b, carryIn, ref carryOut, ref overflow, ref ovflBits, ref carryBits);
                    break;
                case 14: // ALU,B-A - B + NOT A + carry-in.
                    result = Add(b, ~a, carryIn, ref carryOut, ref overflow, ref ovflBits, ref carryBits);
                    break;
                default: // 15: ALU,A+B,*2 - FBUS = (A+B)*2, FBUS(00) = 0.
                {
                    uint preShift = Add(a, b, carryIn, ref carryOut, ref overflow, ref ovflBits, ref carryBits);
                    regs.DivStepSign = (int)(preShift >> 31);
                    result = preShift << 1;
                }
                break;
            }

            // Width masking per DATATYPE: 2 = TYP,HW, 3 = TYP,BY; everything else 32-bit.
            // The RAW pre-mask bit 31 is sampled first: COND,MSGN reads the FBUS(31) signal,
            // not the datatype sign bit (see Registers.MSgnRaw - BYCONV @01535 proof case).
            regs.MSgnRaw = (int)(result >> 31);
            int signBit = 31;
            if (dataType == 2)
            {
                result &= 0xFFFF;
                signBit = 15;
            }
            else if (dataType == 3)
            {
                result &= 0xFF;
                signBit = 7;
            }

            regs.MZro = result == 0 ? 1 : 0;
            regs.MSgn = (int)((result >> signBit) & 1);
            regs.MCry = carryOut;
            regs.MOvfl = overflow;  // 32-bit overflow, unchanged (internal COND,MOVFL loops read this)
            // Parallel width-correct overflow at the DATATYPE sign bit for ST,SAVC's true-comparison
            // sign correction. For word/float (signBit=31) this equals MOvfl; for byte/half it is
            // the sub-word overflow the 0x80/0x8000 COMP boundary needs.
            regs.MOvflWidth = (int)((ovflBits >> signBit) & 1);
            // Parallel WIDTH-correct carry: carry OUT of the DATATYPE top bit = carry INTO bit
            // signBit+1 = carryBits[signBit+1]. For word/float (signBit=31) the carry is beyond the
            // 32-bit carryBits, so use the true 32-bit carryOut; for byte/half it is the sub-word
            // ADD carry (BY + that overflows the byte but not 32 bits) the macro C needs.
            regs.MCryWidth = signBit == 31 ? carryOut : (int)((carryBits >> (signBit + 1)) & 1);
            return result;
        }

        /// <summary>
        /// 32-bit add with carry-in, producing carry-out and signed overflow (branch-free).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint Add(uint x, uint y, uint carryIn, ref int carryOut, ref int overflow, ref uint ovflBits, ref uint carryBits)
        {
            ulong wide = (ulong)x + y + carryIn;
            uint result = (uint)wide;
            carryOut = (int)(wide >> 32);
            // Signed overflow: operands share a sign that differs from the result's sign. Keep the
            // full per-bit accumulator so the caller can also pick the overflow at a sub-word sign
            // bit (byte/half); bit 31 is the 32-bit overflow reported through the ref parameter.
            ovflBits = (x ^ result) & (y ^ result);
            overflow = (int)(ovflBits >> 31);
            // Full CARRY chain: for x + y + carryIn, sum[i] = x[i]^y[i]^carry_in[i], so the carry INTO
            // bit i = result[i]^x[i]^y[i]. The caller samples the carry OUT of the DATATYPE top bit
            // (carry INTO bit signBit+1) for the width-correct MCry the sub-word ADD/SUB carry needs.
            carryBits = x ^ y ^ result;
            return result;
        }
    }
}
