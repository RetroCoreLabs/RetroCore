//
// SPDX-License-Identifier: MIT AND BSD-2-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// The 48-bit routines come from Open SIMH, ND100/nd100_cpu.c:
//   https://github.com/open-simh/simh
//   Copyright (c) 2023 Anders Magnusson, BSD-2-Clause licence
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

namespace RetroCore.CPU.ND100
{
    /// <summary>
    /// Pure-INTEGER floating point math for the ND-100/110, for BOTH the 48-bit
    /// standard format and the optional 32-bit single-precision format.
    /// <para>
    /// There is deliberately NO host <c>double</c> anywhere in this file: the ND
    /// FP unit does floating point as integer bit manipulation (shift/add), and so
    /// does the RASK/DELILAH microcode. This class mirrors that so RetroCore's FP
    /// results are bit-exact.
    /// </para>
    /// <para>
    /// The 48-bit routines are a 1:1 port of the nd100x reference emulator
    /// (<c>~/repos/nd100x/src/cpu/float.c</c>: <c>mkfp48</c>/<c>add48</c>/<c>sub48</c>/
    /// <c>NDFloat_*</c>/<c>DoNLZ</c>/<c>DoDNZ</c>), which is itself ported from the SIMH
    /// ND100 simulator. That is the reference for 48-bit (there is no 48-bit microcode
    /// oracle available).
    /// </para>
    /// <para>
    /// The 32-bit routines are validated against the LIVE ND-110 RASK microcode oracle
    /// (a genuine 32-bit-FPP machine: NLZ 007514 / DNZ 007520 leave T untouched — ND-100
    /// manual §3.1.2.6). The 32-bit packed format is:
    /// sign in bit 15 of the A-word; a 9-bit exponent biased by 256 in A bits 14..6;
    /// and a hidden-bit 23-bit mantissa (the top 6 fraction bits in A bits 5..0, the low
    /// 16 fraction bits in the D-word). value = (mantissa23 / 2^23) * 2^(Ebiased - 256),
    /// with mantissa23 normalized into [2^22, 2^23) i.e. [0.5, 1). Floating zero = all bits 0.
    /// So +1 encodes as A=040100, +3 as A=040240 (matching the ND-100 manual's examples).
    /// </para>
    /// <para>
    /// CAUTION on the internal exponent: <see cref="Bias32"/> below is 257, NOT 256. That is a
    /// deliberate INTERNAL parameterization - the <c>Fp.e</c> carried through pack/unpack is one
    /// LESS than the true power-of-two exponent. Every routine here is written consistently in that
    /// parameterization (which is why <see cref="Mul32"/> uses e1+e2+1 and <see cref="Div32"/> uses
    /// e1-e2-1 - in true exponents those are the clean e1+e2 and e1-e2). Do NOT "fix" Bias32 to 256
    /// in isolation; it would shift every mul/div result by a binade. The one place a TRUE exponent
    /// enters is <see cref="NLZ32"/>, which converts with an explicit -1.
    /// </para>
    /// <para>
    /// Both widths share ONE arithmetic core operating on a normalized 32-bit mantissa
    /// with the MSB at bit 31 (exactly nd100x's <c>struct fp</c> shape). Only pack/unpack
    /// (bias + field layout + mantissa width) differs between 48- and 32-bit.
    /// </para>
    /// </summary>
    internal static class Nd100FloatMath
    {
        // Internal unpacked floating value. Mantissa <c>m</c> is a 32-bit magnitude with the
        // MSB (bit 31) set when normalized — identical to nd100x's struct fp.m for 48-bit.
        private struct Fp
        {
            public int s;      // sign: 0 = positive, 1 = negative
            public int e;      // exponent, UNbiased
            public ulong m;    // 32-bit mantissa, normalized MSB at bit 31 (held in a ulong for headroom)
        }

        // ================================================================================
        //  Shared arithmetic core (operates on the normalized 32-bit mantissa)
        //  add48/sub48 in nd100x are reproduced here verbatim; mul/div likewise.
        // ================================================================================

        /// <summary>Add two same-sign values. Result sign is f1.s (== f2.s). Ported from nd100x add48().</summary>
        private static void CoreAdd(Fp f1, Fp f2, out int s, out int e, out ulong m3)
        {
            // Ensure f1 has the larger exponent
            if (f2.e > f1.e) { Fp ft = f1; f1 = f2; f2 = ft; }

            int scale = f1.e - f2.e;
            if (scale > 31)
            {
                m3 = f1.m;
            }
            else
            {
                // sticky "guard" bit: 1 if any bit shifted out of f2's mantissa was set
                int gbit = scale != 0 ? ((((1UL << scale) - 1) & f2.m) != 0 ? 1 : 0) : 0;
                f2.m >>= scale;
                m3 = (f1.m + f2.m) | (ulong)gbit;
                if (m3 > 0xffffffffUL)
                {
                    m3 >>= 1;
                    f1.e++;
                }
            }
            s = f1.s;
            e = f1.e;
        }

        /// <summary>Subtract two opposite-sign values (i.e. add magnitudes of differing sign). Ported from nd100x sub48().</summary>
        private static void CoreSub(Fp f1, Fp f2, out int s, out int e, out ulong m3, out bool isZero)
        {
            isZero = false;

            // Ensure f1 has the larger exponent
            if (f2.e > f1.e) { Fp ft = f1; f1 = f2; f2 = ft; }

            int scale = f1.e - f2.e;
            if (scale > 31)
            {
                m3 = f1.m;
                s = f1.s;
                e = f1.e;
                return;
            }

            // sticky bit shifted out of the smaller operand
            int gbit = scale != 0 ? ((((1UL << scale) - 1) & f2.m) != 0 ? 1 : 0) : 0;
            f2.m >>= scale;
            f2.e = f1.e;

            // check for swap of mantissa (subtract the smaller magnitude from the larger)
            if (f2.m > f1.m) { Fp ft = f1; f1 = f2; f2 = ft; }

            m3 = (f1.m - f2.m) | (ulong)gbit;

            if (m3 == 0)
            {
                s = 0; e = 0; isZero = true;
                return;
            }

            // normalize: shift the MSB back up to bit 31
            while ((m3 & 0x80000000UL) == 0)
            {
                m3 <<= 1;
                f1.e--;
            }

            s = f1.s;
            e = f1.e;
        }

        // ================================================================================
        //  48-bit format (1:1 with nd100x float.c)
        // ================================================================================

        private static Fp MkFp48(ushort w1, ushort w2, ushort w3)
        {
            Fp fp;
            fp.s = (w1 >> 15) & 1;
            fp.e = (w1 & 0x7FFF) - 16384;
            fp.m = ((ulong)w2 << 16) + w3;   // 32-bit mantissa, MSB explicit at bit 31
            return fp;
        }

        private static void Pack48(int s, int e, ulong m, out ushort t, out ushort a, out ushort d)
        {
            t = (ushort)((e + 16384) | (s << 15));
            a = (ushort)(m >> 16);
            d = (ushort)m;
        }

        /// <summary>NDFloat_Add: (T,A,D) reg + (t,a,d) mem -> result words. 1:1 with nd100x NDFloat_Add.</summary>
        public static void Add48(ushort rt, ushort ra, ushort rd, ushort mt, ushort ma, ushort md,
                                 out ushort ot, out ushort oa, out ushort od)
        {
            Fp f1 = MkFp48(rt, ra, rd);
            Fp f2 = MkFp48(mt, ma, md);
            int s, e; ulong m3;
            if ((f1.s ^ f2.s) != 0)
            {
                CoreSub(f1, f2, out s, out e, out m3, out bool isZero);
                if (isZero) { ot = oa = od = 0; return; }
            }
            else
            {
                CoreAdd(f1, f2, out s, out e, out m3);
            }
            Pack48(s, e, m3, out ot, out oa, out od);
        }

        /// <summary>NDFloat_Sub: reg - mem. 1:1 with nd100x NDFloat_Sub (flip mem sign, then add/sub).</summary>
        public static void Sub48(ushort rt, ushort ra, ushort rd, ushort mt, ushort ma, ushort md,
                                 out ushort ot, out ushort oa, out ushort od)
        {
            Fp f1 = MkFp48(rt, ra, rd);
            Fp f2 = MkFp48(mt, ma, md);
            f2.s ^= 1; // subtract == add the negation of the second operand
            int s, e; ulong m3;
            if ((f1.s ^ f2.s) != 0)
            {
                CoreSub(f1, f2, out s, out e, out m3, out bool isZero);
                if (isZero) { ot = oa = od = 0; return; }
            }
            else
            {
                CoreAdd(f1, f2, out s, out e, out m3);
            }
            Pack48(s, e, m3, out ot, out oa, out od);
        }

        /// <summary>NDFloat_Mul. 1:1 with nd100x NDFloat_Mul.</summary>
        public static void Mul48(ushort rt, ushort ra, ushort rd, ushort mt, ushort ma, ushort md,
                                 out ushort ot, out ushort oa, out ushort od)
        {
            Fp f1 = MkFp48(rt, ra, rd);
            Fp f2 = MkFp48(mt, ma, md);

            ulong m3 = f1.m * f2.m;          // 32 x 32 -> 64-bit product
            int e3 = f1.e + f2.e;
            int s3 = f1.s ^ f2.s;

            // normalize (product MSB may be at bit 63 or bit 62)
            if ((m3 & (1UL << 63)) == 0)
            {
                m3 <<= 1;
                e3--;
            }

            oa = (ushort)(m3 >> 48);
            od = (ushort)(m3 >> 32);
            ot = (ushort)((e3 + 16384) | (s3 << 15));
            if (m3 == 0 || e3 < -16383)
                ot = oa = od = 0;
        }

        /// <summary>NDFloat_Div. 1:1 with nd100x NDFloat_Div. Returns true on divide-by-zero (Z should be set).</summary>
        public static bool Div48(ushort rt, ushort ra, ushort rd, ushort mt, ushort ma, ushort md,
                                 out ushort ot, out ushort oa, out ushort od)
        {
            // f1 = divisor (from memory), f2 = dividend (from registers)
            Fp f1 = MkFp48(mt, ma, md);
            Fp f2 = MkFp48(rt, ra, rd);
            f2.m <<= 32;

            // Division by zero
            if (f1.m == 0)
            {
                ot = (ushort)(rt | 0x7FFF);   // nd100x preserves the dividend's sign bit
                oa = 0xFFFF;
                od = 0xFFFF;
                return true;
            }

            int s3 = f1.s ^ f2.s;
            int e3 = f2.e - f1.e;
            ulong m3 = f2.m / f1.m;
            if (f2.m % f1.m != 0)  // guard bit
                m3++;

            if (m3 >= (1UL << 32))
            {
                m3 >>= 1;
                e3++;
            }

            oa = (ushort)(m3 >> 16);
            od = (ushort)m3;
            ot = (ushort)((e3 + 16384) | (s3 << 15));
            if (f2.m == 0 || e3 < -16383)
                ot = oa = od = 0;
            return false;
        }

        /// <summary>
        /// DoNLZ (48-bit): normalize the signed 16-bit integer in gA to a 48-bit float in (T,A,D)
        /// using the scaling factor. D is cleared. 1:1 with nd100x DoNLZ.
        /// </summary>
        public static void NLZ48(sbyte scaling, ref ushort gT, ref ushort gA, ref ushort gD)
        {
            int s = 0;
            gD = 0;
            if (gA == 0) { gT = 0; return; }   // zero special case

            int val = (short)gA;
            int sh = 16384 + scaling;
            if (val < 0) { val = -val; s = 0x8000; }
            if (val > 32767) { val >>= 1; sh++; }
            while ((val & 0x8000) == 0) { val <<= 1; sh--; }
            gT = (ushort)(sh + s);
            gA = (ushort)val;
        }

        /// <summary>
        /// DoDNZ (48-bit): convert the (T,A,D) float to a signed 16-bit integer in gA using the
        /// scaling factor. T and D are cleared. Returns true on overflow (Z should be set).
        /// 1:1 with nd100x DoDNZ, INCLUDING the underflow guard for shift counts >= 32
        /// (a raw C/C# shift by >= the width is undefined / masked; ND hardware underflows to 0).
        /// </summary>
        public static bool DNZ48(sbyte scaling, ref ushort gT, ref ushort gA, ref ushort gD)
        {
            int val = 0;
            bool overflow = false;
            int sh = (gT & 0x7FFF) - 16384 + scaling;

            if (sh < 0)
            {
                if (-sh >= 32)
                {
                    val = 0; // deep underflow -> 0 (guards the shift-by->=32 UB)
                }
                else
                {
                    val = gA;
                    val >>= -sh;
                }
            }
            else if (sh > 0)
            {
                val = gA;
                val <<= sh;
                if (val > 32767)
                    overflow = true;
            }

            if ((gT & 0x8000) != 0)
                val = -val;
            gT = 0;
            gD = 0;
            gA = (ushort)val;
            return overflow;
        }

        // ================================================================================
        //  32-bit format (validated against the live 32-bit RASK microcode oracle)
        // ================================================================================

        // INTERNAL bias, deliberately one MORE than the architectural bias of 256 (0400 - the constant
        // the RASK microcode itself loads at NLZ3, CS 3451, via IDBS,BMG with A,10 => Q = 1<<8). The
        // internal Fp.e is therefore (true power-of-two exponent - 1). See the CAUTION in the class
        // remarks before changing this: pack/unpack/mul/div are all written against it.
        private const int Bias32 = 257;

        // ------------------------------------------------------------------------------------------
        //  NOTE (2026-07-27): there is NO 32-bit-specific subtract routine.
        //
        //  A "CoreSub32" used to live here, identical to CoreSub except that it added one binade back
        //  whenever the result had to be left-renormalized after cancellation. It was reverse-engineered
        //  from an 8-point sweep of the ND110CPU microcode-emulator oracle - but that oracle's NLZ was
        //  one binade high at the time (root cause: a condition-gated LCOUNT decrement in
        //  ND110CPU/Cpu.cs::Execute_4_ConditionControl suppressed the loop-counter decrement on the
        //  condition-true exit pass; NLZ derives its exponent from the final loop counter at
        //  ND-110-RASK.uc CS 003465-003466, so one missing count == exactly one binade). The sweep's
        //  operands were therefore mis-labelled and the rule was fitting a bug.
        //
        //  Re-measured on the FIXED oracle, with both operands produced by the microcode's own NLZ:
        //      4 - 3      (two normalize shifts) -> 040100  (== 1)      CORRECT
        //      3 - 2      (one normalize shift)  -> 040100  (== 1)      CORRECT
        //      4 - 3.875  (deep cancellation)    -> 037600  (== 0.125)  CORRECT
        //  i.e. the plain CoreSub behaviour, with no extra binade.
        //
        //  Static reading of the microcode agrees: FSB is just FAD with a BMG(017) sign-flip mask
        //  (CS 007040) - there is no FSB-specific exponent path - and the post-subtraction renormalize
        //  (NOINV/FAD5, CS 003240-003275) computes the shift count at CS 003271 and applies it at
        //  CS 003262 as "A,R6 B,R2 ALUF,A-B", a pure subtraction with no increment token anywhere.
        //
        //  So both widths share CoreSub. Do not reintroduce a 32-bit variant.
        // ------------------------------------------------------------------------------------------

        private static Fp MkFp32(ushort a, ushort d)
        {
            Fp fp;
            if (a == 0 && d == 0) { fp.s = 0; fp.e = 0; fp.m = 0; return fp; } // floating zero

            fp.s = (a >> 15) & 1;
            int eb = (a >> 6) & 0x1FF;
            fp.e = eb - Bias32;
            // 23-bit mantissa (hidden MSB + 6 bits in A[5:0] + 16 bits in D), left-justified so the
            // hidden MSB lands at bit 31 (matches the arithmetic core's normalized shape).
            uint mant23 = (1u << 22) | (((uint)(a & 0x3F)) << 16) | d;
            fp.m = (ulong)mant23 << 9;
            return fp;
        }

        /// <summary>
        /// Pack a normalized (sign, unbiased-exponent, 32-bit mantissa MSB@31) value into the 32-bit
        /// (A,D) word pair. TRUNCATES the mantissa to 23 bits (hardware keeps 23 significant bits;
        /// the low guard bits already folded a sticky bit into the LSB during add/sub). Underflow of
        /// the exponent yields floating zero.
        /// </summary>
        private static void Pack32(int s, int e, ulong m, out ushort a, out ushort d)
        {
            if (m == 0) { a = 0; d = 0; return; }

            // Re-normalize so the MSB sits at bit 31 (mul/div may leave it at bit 62/63 handled by caller,
            // add/sub already normalize; this is a safety net that also fixes a stray high carry bit).
            for (int i = 0; i < 40 && m > 0xFFFFFFFFUL; i++) { m >>= 1; e++; }
            for (int i = 0; i < 40 && (m & 0x80000000UL) == 0; i++) { m <<= 1; e--; }

            int eb = e + Bias32;
            if (eb <= 0) { a = 0; d = 0; return; }   // exponent underflow -> floating zero
            if (eb > 0x1FF) eb = 0x1FF;               // exponent overflow -> saturate field (rare)

            uint mant23 = (uint)(m >> 9);             // top 23 bits (hidden MSB @ bit22)
            a = (ushort)((s << 15) | ((eb & 0x1FF) << 6) | (int)((mant23 >> 16) & 0x3F));
            d = (ushort)(mant23 & 0xFFFF);
        }

        /// <summary>NDFloat_Add, 32-bit packed format. reg (ra,rd) + mem (ma,md).</summary>
        public static void Add32(ushort ra, ushort rd, ushort ma, ushort md, out ushort oa, out ushort od)
        {
            Fp f1 = MkFp32(ra, rd);
            Fp f2 = MkFp32(ma, md);

            // Adding to / from zero is exact (normalization core assumes non-zero mantissas).
            if (f1.m == 0) { oa = ma; od = md; return; }
            if (f2.m == 0) { oa = ra; od = rd; return; }

            int s, e; ulong m3;
            if ((f1.s ^ f2.s) != 0)
            {
                CoreSub(f1, f2, out s, out e, out m3, out bool isZero);
                if (isZero) { oa = 0; od = 0; return; }
            }
            else
            {
                CoreAdd(f1, f2, out s, out e, out m3); // same-sign add: carry increments the exponent (verified)
            }
            Pack32(s, e, m3, out oa, out od);
        }

        /// <summary>NDFloat_Sub, 32-bit packed format. reg (ra,rd) - mem (ma,md).</summary>
        public static void Sub32(ushort ra, ushort rd, ushort ma, ushort md, out ushort oa, out ushort od)
        {
            Fp f1 = MkFp32(ra, rd);
            Fp f2 = MkFp32(ma, md);

            if (f2.m == 0) { oa = ra; od = rd; return; }         // x - 0 = x
            if (f1.m == 0)
            {
                // 0 - y = -y (flip the sign bit of the memory operand, unless it is zero)
                oa = (ushort)(ma ^ 0x8000);
                od = md;
                return;
            }

            f2.s ^= 1; // subtract == add negation
            int s, e; ulong m3;
            if ((f1.s ^ f2.s) != 0)
            {
                CoreSub(f1, f2, out s, out e, out m3, out bool isZero);
                if (isZero) { oa = 0; od = 0; return; }
            }
            else
            {
                CoreAdd(f1, f2, out s, out e, out m3);
            }
            Pack32(s, e, m3, out oa, out od);
        }

        /// <summary>NDFloat_Mul, 32-bit packed format.</summary>
        public static void Mul32(ushort ra, ushort rd, ushort ma, ushort md, out ushort oa, out ushort od)
        {
            Fp f1 = MkFp32(ra, rd);
            Fp f2 = MkFp32(ma, md);

            if (f1.m == 0 || f2.m == 0) { oa = 0; od = 0; return; }

            ulong m3 = f1.m * f2.m;      // 32 x 32 -> 64-bit
            int e3 = f1.e + f2.e + 1;    // exponent = e1 + e2 + 1 (verified against the oracle)
            int s3 = f1.s ^ f2.s;

            // Normalize the product mantissa; if the product was subnormal (MSB at bit 62) shift it up
            // and decrement the exponent. Verified against the oracle: FMU(1.5,1.5) -> 040410 (no shift,
            // exponent e1+e2+1) and FMU(2.0,3.0) -> 040540 (shift, exponent e1+e2).
            if ((m3 & (1UL << 63)) == 0)
            {
                m3 <<= 1;
                e3--;
            }

            // bring the 64-bit product back to a 32-bit mantissa (MSB @ bit 31)
            ulong m32 = m3 >> 32;
            Pack32(s3, e3, m32, out oa, out od);
        }

        /// <summary>NDFloat_Div, 32-bit packed format. Returns true on divide-by-zero (Z should be set).</summary>
        public static bool Div32(ushort ra, ushort rd, ushort ma, ushort md, out ushort oa, out ushort od)
        {
            Fp f1 = MkFp32(ma, md);      // divisor (memory)
            Fp f2 = MkFp32(ra, rd);      // dividend (registers)

            if (f1.m == 0)
            {
                // divide by zero: ND returns the largest magnitude with the dividend's sign
                oa = (ushort)((ra & 0x8000) | 0x7FFF);
                od = 0xFFFF;
                return true;
            }
            if (f2.m == 0) { oa = 0; od = 0; return false; } // 0 / x = 0

            f2.m <<= 32;
            int s3 = f1.s ^ f2.s;
            int e3 = f2.e - f1.e - 1;   // exponent = e_dividend - e_divisor - 1 (verified against the oracle)
            ulong m3 = f2.m / f1.m;
            if (f2.m % f1.m != 0)  // guard bit
                m3++;

            // Quotient of two normalized mantissas is in (0.5, 2). If it reached >= 1 (bit 32 set),
            // shift it back into [0.5,1) and increment the exponent. Verified against the oracle:
            // FDV(6,2) -> 040240 (shift) and FDV(-9,-3) -> 040240 (no shift).
            if (m3 >= (1UL << 32))
            {
                m3 >>= 1;
                e3++;
            }

            Pack32(s3, e3, m3, out oa, out od);
            return false;
        }

        /// <summary>
        /// DoNLZ (32-bit): normalize the signed 16-bit integer in gA into a 32-bit float in (A,D).
        /// The T register is NOT touched (that is the very definition of 32-bit FPP). Same shift-based
        /// normalization as the 48-bit path; the 16-bit normalized mantissa becomes the top of the
        /// 23-bit field (mant23 = val16 &lt;&lt; 7).
        /// </summary>
        public static void NLZ32(sbyte scaling, ref ushort gA, ref ushort gD)
        {
            gD = 0;
            if (gA == 0) { gA = 0; return; }   // integer zero -> floating zero (A,D already 0)

            int s = 0;
            int val = (short)gA;
            int sh = 16384 + scaling;
            if (val < 0) { val = -val; s = 1; }
            if (val > 32767) { val >>= 1; sh++; }
            while ((val & 0x8000) == 0) { val <<= 1; sh--; }

            // The shift loop above tracks the TRUE power-of-two exponent (value = mantissa[0.5,1) * 2^e).
            // Pack32 works in the internal parameterization where e is one LESS than the true exponent
            // (see the Bias32 remarks), so subtract 1 on the way in.
            //
            // BUG HISTORY (2026-07-27): this line used to be "int e = sh - 16384;", which packed every
            // integer one binade too high - NLZ +16 of 1 produced 040200 (== 2.0) instead of 040100, and
            // the NLZ(+16) -> DNZ(-16) round trip returned 2N instead of N. It survived because no offline
            // test asserted NLZ's A output (only that T is untouched), and the arithmetic ops are immune:
            // a uniform binade shift on all operands cancels in add/sub and re-parameterizes cleanly in
            // mul/div. Settled against the ND-110 RASK microcode: the bias constant is 0400 (256), read
            // out of ND-110-RASK.uc NLZ3 (CS 3451, IDBS,BMG with A,10 -> Q = 1<<8) and confirmed because
            // 040100 is that microcode's exact multiplicative identity under FMU.
            int e = sh - 16384 - 1;
            ulong m = ((ulong)(uint)val) << 16; // 16-bit mantissa (MSB@15) -> MSB@31
            Pack32(s, e, m, out gA, out gD);
        }

        /// <summary>
        /// DoDNZ (32-bit): convert the (A,D) 32-bit float to a signed 16-bit integer in gA using the
        /// scaling factor. The T register is NOT touched. Returns true on overflow (Z should be set).
        /// Underflow -> 0.
        /// </summary>
        public static bool DNZ32(sbyte scaling, ref ushort gA, ref ushort gD)
        {
            if (gA == 0 && gD == 0) { return false; } // floating zero -> integer 0

            int s = (gA >> 15) & 1;
            int e = ((gA >> 6) & 0x1FF) - Bias32;
            uint mant23 = (1u << 22) | (((uint)(gA & 0x3F)) << 16) | gD;

            // Extract the fixed-point integer by right-shifting the 23-bit mantissa. The shift amount
            // was derived empirically from the live 32-bit RASK microcode oracle (the NLZ(+16)->DNZ(-16)
            // round trip): for scaling = -16 the shift is (22 - e); each +1 of scaling halves the shift
            // (doubles the result). So shift = 6 - e - scaling.
            int shift = 6 - e - scaling;
            long val;
            if (shift >= 0)
            {
                val = shift >= 32 ? 0 : (mant23 >> shift);   // >= 32 -> deep underflow to 0
            }
            else
            {
                int ls = -shift;
                val = ls >= 41 ? 0x7FFFFFFFL : ((long)mant23 << ls); // large left shift -> overflow anyway
            }

            bool overflow = val > 32767;
            if (s != 0) val = -val;

            gA = (ushort)val;
            gD = 0;
            return overflow;
        }
    }
}
