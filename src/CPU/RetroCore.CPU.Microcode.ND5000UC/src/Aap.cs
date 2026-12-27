//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.Microcode.ND5000UC
{
    /// <summary>
    /// The AAP ("Additional Arithmetic Processor") — the ND-5000 floating-point / arithmetic
    /// accumulator coprocessor. The microcode reaches it through the AAP_CTRL microword field
    /// (an <c>AAP2,&lt;func&gt;</c> op starts a primitive) and the AAPSYNC field (a later word
    /// waits for the result). This class is the compute core of that unit.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this exists</b></para>
    /// A microword trace of the B30 arithmetic family (docs\ORACLE-CORPUS-FINDINGS) shows that
    /// float/double ADD/SUB/MUL are NOT built from the 16 ALU ops. Each issues one
    /// <c>ALU,FZRO</c> word carrying an <c>AAP2,ADD</c> / <c>AAP2,SUBBA</c> (B−A) / <c>AAP2,MUL</c>
    /// field, then a later word with <c>AAPSYNC</c> reads the hardware result off the F-bus and
    /// saves the float status (<c>ST,SAVF</c>). Integer multiply is the same engine in
    /// <c>AAP2,IMUL</c> mode. This models the FPU that does the exponent-align + mantissa
    /// add/sub + normalize + round internally, in one primitive, exactly as the hardware does.
    /// <para><b>Number format — ND-500 native (NOT IEEE-754)</b></para>
    /// Single: 1 sign + 9 exponent (bias 256) + 22 mantissa; the mantissa has an implicit
    /// leading 0.1 so M ∈ [0.5, 1.0). Exponent field 0 means EXACTLY zero. Double: 1 sign +
    /// 9 exponent (bias 256) + 54 mantissa. Both from the ND-500 Reference Manual chapter 7.2.5/6.
    /// The constants and codec below MIRROR <c>Emulated.HW.ND.CPU.ND500.ND500Float</c> /
    /// <c>ND500Double</c> byte-for-byte, because the microword engine is cross-checked against
    /// the functional CpuND500 in the instruction oracle and must produce identical bits. We
    /// cannot reference that type directly (this NuGet CPU does not depend on Emulated.HW), so
    /// the codec is duplicated here with a pointer back to the shared reference.
    /// <para><b>Arithmetic path - exact, rounded once by the manual's rule</b></para>
    /// ADD/SUB/MUL/DIV form the result exactly and round it once (ND-05.009.4 7.2.7), with the
    /// overflow and underflow results of 6.5.1. They used to go through host floats and doubles
    /// to match the functional CpuND500, which is itself inexact; the manual is the reference.
    /// </remarks>
    public static class Aap
    {
        // ---- ND-500 single (32-bit) format constants (mirror ND500Float) ----
        private const uint S_SIGN = 0x80000000;
        private const uint S_EXP = 0x7FC00000;   // 9 bits, positions 30-22
        private const uint S_MANT = 0x003FFFFF;  // 22 bits, positions 21-0
        private const int S_EXP_SHIFT = 22;

        // ---- ND-500 double (64-bit) format constants (mirror ND500Double) ----
        private const ulong D_SIGN = 0x8000000000000000;
        private const ulong D_EXP = 0x7FC0000000000000;  // 9 bits, positions 62-54
        private const ulong D_MANT = 0x003FFFFFFFFFFFFF;  // 54 bits, positions 53-0
        private const int D_EXP_SHIFT = 54;

        private const int EXP_BIAS = 256;

        // ===================================================================
        //  Native <-> host-double codec (mirrors ND500Float/ND500Double)
        // ===================================================================

        /// <summary>ND-500 native single bits → host double (full native range).</summary>
        public static double SingleToDouble(uint bits)
        {
            uint eField = (bits & S_EXP) >> S_EXP_SHIFT;
            if (eField == 0) return 0.0;                       // exponent 0 == exactly zero
            uint mant = bits & S_MANT;
            double m = 0.5 + (double)mant / 8388608.0;         // 2^23
            double v = Math.ScaleB(m, (int)eField - EXP_BIAS);
            return (bits & S_SIGN) != 0 ? -v : v;
        }

        /// <summary>Host double → ND-500 native single bits (overflow→max, underflow→zero).</summary>
        public static uint SingleFromDouble(double value, out bool overflow, out bool underflow)
        {
            overflow = false;
            underflow = false;
            if (value == 0.0) return 0;
            bool sign = double.IsNegative(value);
            uint signBit = sign ? S_SIGN : 0u;
            double a = Math.Abs(value);
            int e = Math.ILogB(a) + 1;                         // frexp exponent, m in [0.5,1)
            double m = Math.ScaleB(a, -e);
            long mant = (long)Math.Round((m - 0.5) * 8388608.0, MidpointRounding.AwayFromZero);
            if (mant > S_MANT) { mant = 0; e += 1; }
            int eField = e + EXP_BIAS;
            if (eField > 511) { overflow = true; return signBit | S_EXP | S_MANT; }
            if (eField < 1) { underflow = true; return signBit; }
            return signBit | ((uint)eField << S_EXP_SHIFT) | (uint)mant;
        }

        /// <summary>ND-500 native double bits → host double (full native range).</summary>
        public static double DoubleToDouble(ulong bits)
        {
            uint eField = (uint)((bits & D_EXP) >> D_EXP_SHIFT);
            if (eField == 0) return 0.0;
            ulong mant = bits & D_MANT;
            double m = 0.5 + (double)mant / 36028797018963968.0;  // 2^55
            double v = Math.ScaleB(m, (int)eField - EXP_BIAS);
            return (bits & D_SIGN) != 0 ? -v : v;
        }

        /// <summary>Host double → ND-500 native double bits (overflow→max, underflow→zero).</summary>
        public static ulong DoubleFromDouble(double value, out bool overflow, out bool underflow)
        {
            overflow = false;
            underflow = false;
            if (value == 0.0) return 0;
            bool sign = double.IsNegative(value);
            ulong signBit = sign ? D_SIGN : 0ul;
            double a = Math.Abs(value);
            int e = Math.ILogB(a) + 1;
            double m = Math.ScaleB(a, -e);
            long mant = (long)Math.Round((m - 0.5) * 36028797018963968.0, MidpointRounding.AwayFromZero);
            if (mant > (long)D_MANT) { mant = 0; e += 1; }
            int eField = e + EXP_BIAS;
            if (eField > 511) { overflow = true; return signBit | D_EXP | D_MANT; }
            if (eField < 1) { underflow = true; return signBit; }
            return signBit | ((ulong)eField << D_EXP_SHIFT) | (ulong)mant;
        }

        // ===================================================================
        //  Integer <-> native-single CONVERT primitives (AAP2,CTF / AAP2,CTI)
        //  Ported BIT-FOR-BIT from Emulated.HW.ND.CPU.ND500.ND500Float.FromInt32 /
        //  ToInt32 so the microword converts match the functional CpuND500 oracle
        //  EXACTLY (exact for |value| <= 2^22; larger values lose precision the same
        //  way the hardware and the functional codec do). Do NOT re-route these through
        //  the host-double codec above - the rounding at the mantissa boundary differs
        //  from the functional shift-based codec and would break the oracle match.
        // ===================================================================

        /// <summary>AAP2,CTF single: signed 32-bit integer -> ND-500 native single bits.
        /// Verbatim port of ND500Float.FromInt32 (ND-05.009 7.2.5).</summary>
        public static uint SingleFromInt32(int value)
        {
            if (value == 0) return 0;                       // exponent 0 == exactly zero
            bool sign = value < 0;
            uint absValue = sign ? (uint)(-value) : (uint)value;
            // Highest set bit position (0-31): the implicit-0.1 normalisation point.
            int highestBit = 31 - System.Numerics.BitOperations.LeadingZeroCount(absValue);
            // value = 2^(exp-256) * M, M in [0.5,1) -> exp = highestBit + 256 + 1.
            int exponent = highestBit + EXP_BIAS + 1;
            uint mant;
            if (highestBit <= 22)
            {
                // Value fits - shift low bits up to the top of the 22-bit mantissa field.
                mant = (absValue << (22 - highestBit)) & S_MANT;
            }
            else
            {
                // Value wider than the mantissa - shift down, losing precision (as HW does).
                mant = (absValue >> (highestBit - 22)) & S_MANT;
            }
            uint result = sign ? S_SIGN : 0u;
            result |= (uint)(exponent << S_EXP_SHIFT);
            result |= mant;
            return result;
        }

        /// <summary>Signed 32-bit integer -> ND-500 native DOUBLE bits. Same construction as
        /// <see cref="SingleFromInt32"/> with the 54-bit mantissa, so every int32 is exact
        /// (|value| &lt; 2^54). Used by the D LOOP constant feed, whose step and limit operands are
        /// integer constants that the D routines consume as doubles.</summary>
        public static ulong DoubleFromInt32(int value)
        {
            if (value == 0) return 0;                       // exponent 0 == exactly zero
            bool sign = value < 0;
            uint absValue = sign ? (uint)(-(long)value) : (uint)value;
            int highestBit = 31 - System.Numerics.BitOperations.LeadingZeroCount(absValue);
            int exponent = highestBit + EXP_BIAS + 1;
            // 54-bit mantissa always has room for a 32-bit magnitude: shift up, never down.
            ulong mant = ((ulong)absValue << (D_MB - highestBit)) & D_MANT;
            ulong result = sign ? D_SIGN : 0ul;
            result |= (ulong)exponent << D_EXP_SHIFT;
            result |= mant;
            return result;
        }
        /// <summary>AAP2,CTI single: ND-500 native single bits -> signed 32-bit integer,
        /// truncated toward zero. Verbatim port of ND500Float.ToInt32.</summary>
        public static int SingleToInt32(uint bits)
        {
            uint eField = (bits & S_EXP) >> S_EXP_SHIFT;
            if (eField == 0) return 0;                       // exponent 0 == exactly zero
            bool sign = (bits & S_SIGN) != 0;
            uint mantissa = bits & S_MANT;
            int actualExp = (int)eField - EXP_BIAS;
            const int MANTISSA_BITS = 22;
            uint significand = (1U << MANTISSA_BITS) | mantissa;   // implicit 0.1 -> bit 22
            // value = significand * 2^(actualExp - 23); shift the binary point to bit 0.
            int shift = (MANTISSA_BITS + 1) - actualExp;
            uint intValue;
            if (shift >= 32) return 0;                       // |value| < 1 -> truncates to 0
            else if (shift > 0) intValue = significand >> shift;
            else if (shift > -32) intValue = significand << (-shift);
            else intValue = 0x7FFFFFFFu;                     // overflow: saturate
            return sign ? -(int)intValue : (int)intValue;
        }

        /// <summary>AAP2,CTI double: ND-500 native double bits -> signed 32-bit integer,
        /// truncated toward zero (ND-05.009.4 15.2: "conversion of longer to shorter data types is
        /// by truncation ... the result is not rounded"). <paramref name="overflow"/> is set when
        /// the truncated value does not fit an int32; the result then saturates like
        /// <see cref="SingleToInt32"/>. The 54-bit mantissa never carries more than 53 bits of a
        /// value below 2^31, so the host double is exact here. [B31 cause 4, 2026-09-27]</summary>
        public static int DoubleToInt32(ulong bits, out bool overflow)
        {
            overflow = false;
            if (((bits & D_EXP) >> D_EXP_SHIFT) == 0) return 0;   // exponent 0 == exactly zero
            double v = System.Math.Truncate(DoubleToDouble(bits));
            if (v > int.MaxValue) { overflow = true; return int.MaxValue; }
            if (v < int.MinValue) { overflow = true; return int.MinValue; }
            return (int)v;
        }

        // ===================================================================
        //  Exact floating point arithmetic (ND-05.009.4 7.2.5-7.2.7, 6.5.1)
        //  The AAP1 is the ND-570 floating point unit (ND-05.022.1 5.2). Each
        //  primitive forms its result exactly and rounds it once by the manual's
        //  rule: with L the last kept mantissa bit, G the next bit and St the OR
        //  of all bits below G, "if G=1 and (St=1 or L=1) then add one to the
        //  least significant bit of mantissa". Floating overflow gives the
        //  largest value and floating underflow a zero, both with the sign of the
        //  result. An operand with exponent field 0 is exactly zero.
        //
        //  These used to go through host floats (single) and host doubles
        //  (double). IEEE single rounds at 24 bits before the ND-500's 23, and
        //  IEEE double keeps 53 bits against the ND-500's 55, so the microcoded
        //  mathematical functions (SIN, EXP, ALOG, ...) came out wrong in the last
        //  bits. The same rules are in nd500x src/cpu/float_exact.c.
        // ===================================================================

        private const int S_MB = 22;
        private const int D_MB = 54;

        private static void Decode(ulong bits, int mb, out bool negative, out ulong significand, out int scale)
        {
            negative = ((bits >> (mb + 9)) & 1) != 0;
            int exponent = (int)((bits >> mb) & 0x1FF);
            if (exponent == 0)
            {
                significand = 0;
                scale = 0;
                return;
            }
            significand = (1ul << mb) | (bits & ((1ul << mb) - 1));
            scale = exponent - EXP_BIAS - (mb + 1);
        }

        private static int BitLength(UInt128 v) => v == 0 ? 0 : 128 - (int)UInt128.LeadingZeroCount(v);

        /// <summary>Round value = (negative ? -1 : 1) * magnitude * 2**scale (plus a sticky remainder).</summary>
        private static ulong Round(bool negative, UInt128 magnitude, int scale, bool sticky, int mb,
            out bool overflow, out bool underflow)
        {
            overflow = false;
            underflow = false;
            if (magnitude == 0) return 0;
            ulong sign = negative ? 1ul << (mb + 9) : 0ul;
            int keep = mb + 1;
            int shift = BitLength(magnitude) - keep;
            UInt128 q;
            bool g = false;
            bool st = sticky;
            if (shift > 0)
            {
                q = magnitude >> shift;
                g = ((magnitude >> (shift - 1)) & 1) != 0;
                st |= (magnitude & ((UInt128.One << (shift - 1)) - 1)) != 0;
            }
            else
            {
                q = magnitude << -shift;
            }
            if (g && (st || (q & 1) != 0))
            {
                q += 1;
                if (BitLength(q) > keep)
                {
                    q >>= 1;
                    shift++;
                }
            }
            int exponent = scale + shift + keep + EXP_BIAS;
            if (exponent > 511)
            {
                overflow = true;
                return sign | (511ul << mb) | ((1ul << mb) - 1);
            }
            if (exponent < 1)
            {
                underflow = true;
                return sign;
            }
            return sign | ((ulong)exponent << mb) | ((ulong)q & ((1ul << mb) - 1));
        }

        /// <summary>a + b, or a - b when negateB.</summary>
        private static ulong ExactAdd(ulong a, ulong b, bool negateB, int mb, out bool overflow, out bool underflow)
        {
            Decode(a, mb, out bool na, out ulong sa, out int xa);
            Decode(b, mb, out bool nb, out ulong sb, out int xb);
            nb ^= negateB;
            if (sa == 0) return Round(nb, sb, xb, false, mb, out overflow, out underflow);
            if (sb == 0) return Round(na, sa, xa, false, mb, out overflow, out underflow);
            if (xb > xa)
            {
                (na, nb) = (nb, na);
                (sa, sb) = (sb, sa);
                (xa, xb) = (xb, xa);
            }
            // Aligning b more than 64 bits below a changes only the sticky bit; b then counts
            // as one unit far below every kept bit.
            int d = xa - xb;
            bool far = d > 64;
            if (far) d = 64;
            UInt128 va = (UInt128)sa << (d + 2);
            UInt128 vb = far ? UInt128.One : (UInt128)sb << 2;
            int scale = xa - d - 2;
            UInt128 m;
            bool neg;
            if (na == nb) { m = va + vb; neg = na; }
            else if (va >= vb) { m = va - vb; neg = na; }
            else { m = vb - va; neg = nb; }
            return Round(neg, m, scale, false, mb, out overflow, out underflow);
        }

        private static ulong ExactMul(ulong a, ulong b, int mb, out bool overflow, out bool underflow)
        {
            Decode(a, mb, out bool na, out ulong sa, out int xa);
            Decode(b, mb, out bool nb, out ulong sb, out int xb);
            if (sa == 0 || sb == 0)
            {
                overflow = false;
                underflow = false;
                return 0;
            }
            return Round(na != nb, (UInt128)sa * sb, xa + xb, false, mb, out overflow, out underflow);
        }

        /// <summary>n / d. A zero divisor reports divideByZero and returns 0.</summary>
        private static ulong ExactDiv(ulong n, ulong d, int mb, out bool overflow, out bool underflow, out bool divideByZero)
        {
            Decode(n, mb, out bool nn, out ulong sn, out int xn);
            Decode(d, mb, out bool nd, out ulong sd, out int xd);
            overflow = false;
            underflow = false;
            divideByZero = sd == 0;
            if (divideByZero || sn == 0) return 0;
            int k = mb + 4;
            UInt128 num = (UInt128)sn << k;
            UInt128 q = num / sd;
            bool sticky = num % sd != 0;
            return Round(nn != nd, q, xn - xd - k, sticky, mb, out overflow, out underflow);
        }

        // ===================================================================
        //  Single-precision AAP primitives
        // ===================================================================

        /// <summary>AAP2,ADD in single precision: A + B.</summary>
        public static uint SingleAdd(uint a, uint b, out bool overflow)
            => SingleAdd(a, b, out overflow, out _);

        /// <summary>AAP2,ADD in single precision with floating overflow and underflow.</summary>
        public static uint SingleAdd(uint a, uint b, out bool overflow, out bool underflow)
            => (uint)ExactAdd(a, b, false, S_MB, out overflow, out underflow);

        /// <summary>AAP2,SUBBA in single precision: B - A (the microcode's subtract order).</summary>
        public static uint SingleSubBA(uint a, uint b, out bool overflow)
            => SingleSubBA(a, b, out overflow, out _);

        /// <summary>AAP2,SUBBA in single precision with floating overflow and underflow.</summary>
        public static uint SingleSubBA(uint a, uint b, out bool overflow, out bool underflow)
            => (uint)ExactAdd(b, a, true, S_MB, out overflow, out underflow);

        /// <summary>AAP2,MUL in single precision: A * B.</summary>
        public static uint SingleMul(uint a, uint b, out bool overflow)
            => SingleMul(a, b, out overflow, out _);

        /// <summary>AAP2,MUL in single precision with floating overflow and underflow.</summary>
        public static uint SingleMul(uint a, uint b, out bool overflow, out bool underflow)
            => (uint)ExactMul(a, b, S_MB, out overflow, out underflow);

        /// <summary>Single-precision divide (B / A) - used by the reciprocal-multiply DIVF path,
        /// modeled directly at the value level. A==0 reports divide-by-zero.</summary>
        public static uint SingleDivBA(uint a, uint b, out bool overflow, out bool divByZero)
            => (uint)ExactDiv(b, a, S_MB, out overflow, out _, out divByZero);

        // ===================================================================
        //  Double-precision AAP primitives
        // ===================================================================

        /// <summary>AAP2,ADD in double precision: A + B.</summary>
        public static ulong DoubleAdd(ulong a, ulong b, out bool overflow)
            => DoubleAdd(a, b, out overflow, out _);

        /// <summary>AAP2,ADD in double precision with floating overflow and underflow.</summary>
        public static ulong DoubleAdd(ulong a, ulong b, out bool overflow, out bool underflow)
            => ExactAdd(a, b, false, D_MB, out overflow, out underflow);

        /// <summary>AAP2,SUBBA in double precision: B - A.</summary>
        public static ulong DoubleSubBA(ulong a, ulong b, out bool overflow)
            => DoubleSubBA(a, b, out overflow, out _);

        /// <summary>AAP2,SUBBA in double precision with floating overflow and underflow.</summary>
        public static ulong DoubleSubBA(ulong a, ulong b, out bool overflow, out bool underflow)
            => ExactAdd(b, a, true, D_MB, out overflow, out underflow);

        /// <summary>AAP2,MUL in double precision: A * B.</summary>
        public static ulong DoubleMul(ulong a, ulong b, out bool overflow)
            => DoubleMul(a, b, out overflow, out _);

        /// <summary>AAP2,MUL in double precision with floating overflow and underflow.</summary>
        public static ulong DoubleMul(ulong a, ulong b, out bool overflow, out bool underflow)
            => ExactMul(a, b, D_MB, out overflow, out underflow);

        /// <summary>Double-precision divide (B / A). A==0 reports divide-by-zero.</summary>
        public static ulong DoubleDivBA(ulong a, ulong b, out bool overflow, out bool divByZero)
            => ExactDiv(b, a, D_MB, out overflow, out _, out divByZero);
    }
}
