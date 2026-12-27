//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Microcode.ND500UC
{
    /// <summary>
    /// The classic ND-500 ALU (six 5001 CPU-SLICE boards, 74181-style function set).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The 5-bit function code (ALU_TRUE bits 141-137) is bit 4 = mode (0 arithmetic,
    /// 1 logic) + bits 3-0 = S3..S0, confirmed by all 26 ALU,* Appendix A rows
    /// (FIELD-EXTRACTION-NOTES.md). The function SEMANTICS implemented here follow the
    /// Appendix A row comments verbatim (e.g. 21B = "AOPR NAND BOPR"), not a raw TI
    /// 74181 truth table - the ND naming is the byte-verified source.
    /// </para>
    /// <para>
    /// Carry select (bits 136-135): CRY,ZRO=0 (+0), CRY,ONE=1 (+1), CRY,STAT=2
    /// (main-status carry - not modeled yet, throws), CRY,MISTAT=3 (micro carry).
    /// </para>
    /// <para>
    /// Only the function codes the real init path (and near neighbors) need are
    /// implemented; every other code throws with its octal value and CS address so
    /// real-microcode runs surface exactly what to build next.
    /// </para>
    /// </remarks>
    public static class Alu
    {
        /// <summary>ALU function A-1 (code 0 - also the value of a word with no ALU mnemonic).</summary>
        public const int FnAMinus1 = 0x00;

        /// <summary>ALU function A-B-1 (code 6B; A-B is the composite 6B + CRY,ONE).</summary>
        public const int FnAMinusBMinus1 = 0x06;

        /// <summary>ALU function A+B (code 11B).</summary>
        public const int FnAPlusB = 0x09;

        /// <summary>ALU function A+A (code 14B).</summary>
        public const int FnAPlusA = 0x0C;

        /// <summary>ALU function A pass-through, arithmetic (code 17B; A+1 is 17B + CRY,ONE).</summary>
        public const int FnAArith = 0x0F;

        /// <summary>ALU function NOT A (ADIRC, code 20B).</summary>
        public const int FnAdirC = 0x10;

        /// <summary>ALU function forced one - all bits set (FONE, code 23B).</summary>
        public const int FnFOne = 0x13;

        /// <summary>ALU function NOT B (BDIRC, code 25B).</summary>
        public const int FnBdirC = 0x15;

        /// <summary>ALU function XOR (code 31B).</summary>
        public const int FnXor = 0x19;

        /// <summary>ALU function B direct (BDIR, code 32B).</summary>
        public const int FnBdir = 0x1A;

        /// <summary>ALU function OR (code 33B).</summary>
        public const int FnOr = 0x1B;

        /// <summary>ALU function forced zero (FZRO, code 34B).</summary>
        public const int FnFZro = 0x1C;

        /// <summary>ALU function A AND NOT B (ANDCB, code 35B).</summary>
        public const int FnAndCb = 0x1D;

        /// <summary>ALU function AND (code 36B).</summary>
        public const int FnAnd = 0x1E;

        /// <summary>ALU function A direct (ADIR, code 37B).</summary>
        public const int FnAdir = 0x1F;

        /// <summary>
        /// Executes one ALU operation and updates the micro status flags.
        /// </summary>
        /// <param name="fn">
        /// The 5-bit ALU function code.
        /// </param>
        /// <param name="carrySelect">
        /// The 2-bit carry select (CRY,ZRO/ONE/STAT/MISTAT).
        /// </param>
        /// <param name="a">
        /// The A operand.
        /// </param>
        /// <param name="b">
        /// The B operand.
        /// </param>
        /// <param name="typ">
        /// The word's TYP field: 0=W (32-bit), 1=F (32-bit float format, flag width
        /// 32), 2=HW (16-bit), 3=BY (8-bit). Selects the width the status flags are
        /// computed over.
        /// </param>
        /// <param name="state">
        /// Micro status flags, updated in place (MZro/MSgn always; MCry/MOvfl on
        /// arithmetic functions, cleared on logic functions).
        /// </param>
        /// <param name="address">
        /// The control-store address, for diagnostics.
        /// </param>
        /// <returns>
        /// The ALU output, zero-extended from the TYP width (TYP,W/F words carry all
        /// 32 bits - which is how the sign-extended SARG constants of the init path
        /// land in full; TYP,HW/BY words deliver a width-masked result, pinned by the
        /// MICFU extract at CS 007632 - see the logic-branch comment).
        /// </returns>
        /// <exception cref="NotImplementedException">
        /// Thrown for function codes and carry selects not implemented yet, with the
        /// octal code and CS address.
        /// </exception>
        public static uint Execute(int fn, int carrySelect, uint a, uint b, int typ, ref CpuState state, int address)
        {
            // Flag width mask from the data type. TYP,F is a 32-bit format - the
            // external unit does the float semantics; through the ALU it is 32 bits.
            uint mask = typ switch
            {
                2 => 0x0000FFFFu,   // TYP,HW
                3 => 0x000000FFu,   // TYP,BY
                _ => 0xFFFFFFFFu,   // TYP,W / TYP,F
            };
            int signShift = typ switch
            {
                2 => 15,
                3 => 7,
                _ => 31,
            };

            uint result;
            if (fn < 0x10)
            {
                // Arithmetic (mode bit 0). Carry in:
                uint carryIn = carrySelect switch
                {
                    0 => 0u,                                // CRY,ZRO
                    1 => 1u,                                // CRY,ONE
                    3 => state.MCry ? 1u : 0u,              // CRY,MISTAT
                    _ => throw new NotImplementedException(
                        $"CRY,STAT (main-status carry) at CS {Convert.ToString(address, 8)}B: main status is not modeled yet"),
                };

                // Second addend per function (subtractions add the complement).
                uint x = a & mask;
                uint y = fn switch
                {
                    FnAMinus1 => mask,                      // A-1 = A + all-ones
                    FnAMinusBMinus1 => ~b & mask,           // A-B-1 = A + ~B
                    FnAPlusB => b & mask,
                    FnAPlusA => a & mask,
                    FnAArith => 0u,                         // A (+ carry = A+1)
                    _ => throw new NotImplementedException(
                        $"ALU arithmetic function {Convert.ToString(fn, 8)}B at CS {Convert.ToString(address, 8)}B not implemented yet"),
                };

                ulong sum = (ulong)x + y + carryIn;
                result = (uint)sum & mask;
                state.MCry = sum > mask;
                // Signed overflow: both addends same sign, result different sign
                // (within the typed width).
                uint sx = (x >> signShift) & 1;
                uint sy = (y >> signShift) & 1;
                uint sr = (result >> signShift) & 1;
                state.MOvfl = sx == sy && sr != sx;
            }
            else
            {
                // Logic (mode bit 1): semantics per the Appendix A row comments.
                result = fn switch
                {
                    FnAdirC => ~a,
                    0x11 => ~(a & b),                       // NAND (21B)
                    0x12 => ~a | b,                         // ORCA (22B)
                    FnFOne => 0xFFFFFFFFu,
                    0x14 => ~(a | b),                       // NOR (24B)
                    FnBdirC => ~b,
                    0x16 => ~(a ^ b),                       // XNOR (26B)
                    0x17 => a | ~b,                         // ORCB (27B)
                    0x18 => ~a & b,                         // ANDCA (30B)
                    FnXor => a ^ b,
                    FnBdir => b,
                    FnOr => a | b,
                    FnFZro => 0u,
                    FnAndCb => a & ~b,
                    FnAnd => a & b,
                    FnAdir => a,
                    _ => throw new NotImplementedException(
                        $"ALU logic function {Convert.ToString(fn, 8)}B at CS {Convert.ToString(address, 8)}B not implemented yet"),
                };
                // Width-mask the logic result like the arithmetic branch already
                // does (result = sum & mask). INFERRED for logic, pinned by the
                // MICFU extract 007632 "CAR := SARG 177777 AND AM#20, TYP,HW":
                // AM#20's MOST half holds a stale IODIN link-word half there, and
                // only a halfword-masked result makes CAR a valid dispatch
                // displacement for the JMPREL at 007635. (A,XD,SARG stays
                // sign-extended to 32 bits regardless of TYP - the milestone-1 pin
                // from 000640 - so the masking must happen on the result side.)
                result &= mask;
                // Logic functions produce no carry/overflow on the 74181.
                state.MCry = false;
                state.MOvfl = false;
            }

            state.MZro = (result & mask) == 0;
            state.MSgn = ((result >> signShift) & 1) != 0;
            // ODD parity of the width-masked result for COND,PARITY (SSPAR's
            // even/odd arms - see CpuState.MPar). PopCount is a single
            // instruction on this hardware; the mask keeps it to the data type.
            state.MPar = (System.Numerics.BitOperations.PopCount(result & mask) & 1) != 0;
            return result;
        }
    }
}
