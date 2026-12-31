//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Numerics;

namespace RetroCore.CPU.Microcode.ND500UC
{
    /// <summary>
    /// The ND-500 native single-precision float codec (milestone 7). Format:
    /// sign bit 31, 9-bit exponent bits 30-22 excess-400B (bias 256),
    /// hidden-leading-bit mantissa bits 21-0 with M in [0.5, 1.0); exponent
    /// field 0 = exactly zero, no denormals (ND-05.009.4 ch.7.2.5).
    /// </summary>
    /// <remarks>
    /// PINNED in-engine by the init-path constants (+1.0 = 0x40400000 written
    /// at CS 000636, -1.0 = 0xC0400000 at 000633) and EX,UCTF (milestone 5).
    /// The codec is a port of the ND-5000 package's <c>Aap.cs</c> (:44-179),
    /// which itself mirrors the functional <c>ND500Float</c> byte-for-byte -
    /// the survey doc (ND500UC-LEARNINGS-FROM-ND5000-AND-FUNCTIONAL-2026-08-11
    /// §1.1) proved the two generations share the format bit-identically.
    /// Encoder policy (Aap.cs:84-90): exponent field &gt; 511 -&gt; overflow,
    /// saturate to max magnitude; &lt; 1 -&gt; underflow, signed zero.
    /// </remarks>
    public static class Float500
    {
        /// <summary>Sign bit.</summary>
        public const uint Sign = 0x80000000;

        /// <summary>9-bit exponent field, bits 30-22.</summary>
        public const uint Exp = 0x7FC00000;

        /// <summary>22-bit mantissa field, bits 21-0.</summary>
        public const uint Mant = 0x003FFFFF;

        private const int ExpShift = 22;
        internal const int ExpBias = 256;

        /// <summary>
        /// Refuses a host NaN reaching an ND encoder.
        /// </summary>
        /// <remarks>
        /// <para><b>The ND formats have no NaN</b></para>
        /// Exponent field 0 means exactly zero and there is no reserved pattern
        /// (ND-05.009.4 ch.7.2.5), so a NaN is a value the machine cannot represent and there is
        /// nothing correct to encode it as.
        /// <para><b>What it used to do, measured 2026-09-28</b></para>
        /// <c>Math.ILogB(NaN)</c> is <c>int.MaxValue</c>, so <c>e</c> wrapped to <c>int.MinValue</c>,
        /// the exponent field fell out of the bottom of the range, and the encoders answered
        /// <b>NEGATIVE ZERO with <c>underflow = true</c></b> - bits <c>0x80000000</c>. Negative even
        /// for <c>+NaN</c>, because .NET's <c>double.NaN</c> carries a set sign bit so
        /// <c>double.IsNegative</c> reports true. A guest would have seen a zero and an underflow
        /// rather than any sign of an error, which is the exact shape RULE #M0 bans: a plausible
        /// value nothing ever catches.
        /// <para><b>Why a throw is safe here</b></para>
        /// The usual NaN routes are closed in this unit, measured: <c>max * max</c> and
        /// <c>max + max</c> saturate and report FO, the divide arm guards a zero divisor, and
        /// <c>PairToDouble</c> cannot return an infinity because the ND maximum decodes to
        /// <c>2^255</c>. So this should never fire, and if it does it has found a real path worth
        /// knowing about - most likely through <c>Sa</c>/<c>Sp</c>, which travel between pipeline
        /// steps as bare host doubles without being re-encoded.
        /// </remarks>
        /// <param name="value">
        /// The host value about to be encoded.
        /// </param>
        /// <param name="where">
        /// Name of the calling encoder, for the message.
        /// </param>
        /// <exception cref="NotImplementedException">
        /// When <paramref name="value"/> is NaN.
        /// </exception>
        private static void RejectNan(double value, string where)
        {
            if (double.IsNaN(value))
            {
                throw new NotImplementedException(
                    $"{where} was handed a NaN. The ND single and double formats have no NaN encoding, "
                    + "and this used to answer NEGATIVE ZERO with underflow set. Find what produced the "
                    + "NaN - Sa/Sp cross pipeline steps as bare host doubles - and decide what the "
                    + "hardware does there.");
            }
        }

        /// <summary>ND-500 native single bits -&gt; host double (exact - a 22-bit
        /// mantissa always fits a host double).</summary>
        public static double ToDouble(uint bits)
        {
            uint eField = (bits & Exp) >> ExpShift;
            if (eField == 0)
            {
                return 0.0;                     // exponent field 0 == exactly zero
            }
            uint mant = bits & Mant;
            double m = 0.5 + (double)mant / 8388608.0;      // 2^23
            double v = Math.ScaleB(m, (int)eField - ExpBias);
            return (bits & Sign) != 0 ? -v : v;
        }

        /// <summary>Host double -&gt; ND-500 native single bits. Overflow (exponent
        /// field &gt; 511) saturates to max magnitude, underflow (&lt; 1) gives a
        /// SIGNED zero - the Aap.cs / ND500Float policy.</summary>
        public static uint FromDouble(double value, out bool overflow, out bool underflow)
        {
            overflow = false;
            underflow = false;
            RejectNan(value, "FromDouble");
            if (value == 0.0)
            {
                return 0;
            }
            if (double.IsInfinity(value))
            {
                // A host-float intermediate can overflow to infinity before the
                // ND range check sees the magnitude - that IS the FO case.
                overflow = true;
                return (double.IsNegative(value) ? Sign : 0u) | Exp | Mant;
            }
            bool sign = double.IsNegative(value);
            uint signBit = sign ? Sign : 0u;
            double a = Math.Abs(value);
            int e = Math.ILogB(a) + 1;                      // v = m * 2^e, m in [0.5,1)
            double m = Math.ScaleB(a, -e);
            long mant = (long)Math.Round((m - 0.5) * 8388608.0, MidpointRounding.AwayFromZero);
            if (mant > Mant)
            {
                mant = 0;
                e += 1;
            }
            int eField = e + ExpBias;
            if (eField > 511)
            {
                overflow = true;
                return signBit | Exp | Mant;
            }
            if (eField < 1)
            {
                underflow = true;
                return signBit;
            }
            return signBit | ((uint)eField << ExpShift) | (uint)mant;
        }

        /// <summary>Signed 32-bit integer -&gt; native single bits (EX,CTF).
        /// Verbatim port of Aap.SingleFromInt32 / ND500Float.FromInt32 - the
        /// shift-based codec whose mantissa-boundary rounding differs from the
        /// double-roundtrip codec (Aap.cs:124-131: do NOT reroute through
        /// FromDouble, it breaks the oracle).</summary>
        public static uint FromInt32(int value)
        {
            if (value == 0)
            {
                return 0;
            }
            bool sign = value < 0;
            uint absValue = sign ? (uint)(-value) : (uint)value;
            int highestBit = 31 - BitOperations.LeadingZeroCount(absValue);
            int exponent = highestBit + ExpBias + 1;        // M in [0.5,1)
            uint mant = highestBit <= 22
                ? (absValue << (22 - highestBit)) & Mant
                : (absValue >> (highestBit - 22)) & Mant;
            return (sign ? Sign : 0u) | ((uint)exponent << ExpShift) | mant;
        }

        // ------------------------------------------------------------------
        // Milestone 12: the DOUBLE (64-bit) pair codec - the integer-divide
        // path (Wn / entries 000063B-000065B) converts both integers to
        // DOUBLE floats (EX,CTF DOUBLE), divides through the DOUBLE
        // reciprocal pipeline and converts back (EX,CTI DOUBLE = EXFUNC 5
        // at 001224B/001260B). Format: same sign/9-bit-excess-400B exponent
        // as the single, mantissa extended to 54 bits - 22 in the MOST word
        // + 32 in the LEAST word (ND-05.009.4 ch.7.2.5 double format). A
        // host double's 53-bit mantissa carries every 32-bit integer and
        // every 32-bit-integer quotient exactly; the 54th ND bit only
        // matters below the integer-divide precision (documented limit).
        // ------------------------------------------------------------------

        /// <summary>Signed 32-bit integer -&gt; ND double pair (EX,CTF DOUBLE).</summary>
        public static void PairFromInt32(int value, out uint most, out uint least)
        {
            if (value == 0)
            {
                most = 0;
                least = 0;
                return;
            }
            bool sign = value < 0;
            ulong abs = sign ? (ulong)(-(long)value) : (ulong)value;
            int highestBit = 63 - BitOperations.LeadingZeroCount(abs);
            int exponent = highestBit + ExpBias + 1;        // M in [0.5,1)
            // 54-bit mantissa below the hidden 0.5: (abs - 2^h) << (54 - h) -
            // the shift parks the leading bit at position 54 and the mask
            // strips it (the single codec's `& Mant` idiom widened).
            ulong mant54 = (abs << (54 - highestBit)) & ((1UL << 54) - 1);
            most = (sign ? Sign : 0u) | ((uint)exponent << ExpShift) | (uint)(mant54 >> 32);
            least = (uint)mant54;
        }

        /// <summary>UNSIGNED integer -&gt; ND double pair (milestone 13: the
        /// UDIV chain's 001403B/001404B <c>EX,UCTF DOUBLE</c> converts - the
        /// unsigned twin of <see cref="PairFromInt32"/>; a 32-bit unsigned
        /// value always fits the 54-bit mantissa exactly).</summary>
        public static void PairFromUInt32(uint value, out uint most, out uint least)
        {
            if (value == 0)
            {
                most = 0;
                least = 0;
                return;
            }
            int highestBit = 31 - BitOperations.LeadingZeroCount(value);
            int exponent = highestBit + ExpBias + 1;        // M in [0.5,1)
            ulong mant54 = ((ulong)value << (54 - highestBit)) & ((1UL << 54) - 1);
            most = ((uint)exponent << ExpShift) | (uint)(mant54 >> 32);
            least = (uint)mant54;
        }

        /// <summary>ND double pair -&gt; host double (54-bit mantissa narrowed to
        /// the host's 53 - exact for the integer-divide range).</summary>
        public static double PairToDouble(uint most, uint least)
        {
            uint eField = (most & Exp) >> ExpShift;
            if (eField == 0)
            {
                return 0.0;
            }
            ulong mant54 = ((ulong)(most & Mant) << 32) | least;
            double m = 0.5 + mant54 / 36028797018963968.0;   // 2^55
            double v = Math.ScaleB(m, (int)eField - ExpBias);
            return (most & Sign) != 0 ? -v : v;
        }

        /// <summary>Host double -&gt; ND double pair (overflow saturates, underflow
        /// gives a signed zero - the single codec's policy widened).</summary>
        public static void PairFromDouble(double value, out uint most, out uint least,
            out bool overflow, out bool underflow)
        {
            overflow = false;
            underflow = false;
            RejectNan(value, "PairFromDouble");
            if (value == 0.0)
            {
                most = 0;
                least = 0;
                return;
            }
            bool sign = double.IsNegative(value);
            uint signBit = sign ? Sign : 0u;
            if (double.IsInfinity(value))
            {
                overflow = true;
                most = signBit | Exp | Mant;
                least = 0xFFFFFFFFu;
                return;
            }
            double a = Math.Abs(value);
            int e = Math.ILogB(a) + 1;                      // v = m * 2^e, m in [0.5,1)
            double m = Math.ScaleB(a, -e);
            ulong mant54 = (ulong)Math.Round((m - 0.5) * 36028797018963968.0, MidpointRounding.AwayFromZero);
            if (mant54 >= 1UL << 54)
            {
                mant54 = 0;
                e += 1;
            }
            int eField = e + ExpBias;
            if (eField > 511)
            {
                // ── The LARGEST ND double does not fit in a host double, and that
                // is a limitation of our intermediate, not an overflow of the
                // machine. ──
                // An ND double carries a 54-bit mantissa; a host double carries 53.
                // So the maximum magnitude, (1 - 2^-54) * 2^255, rounds to exactly
                // 2^255 on the way through - which reads back as one binade too
                // high and trips the range check.
                //
                // That is not hypothetical: it is what ALOG's invalid-operation
                // path does. ND-05.009.4 says a zero or negative argument gives
                // -5.8*10**76, and 006505B/006506B build exactly that as
                // LARG 37777777777 in both halves, then 006507B adds it to zero
                // (`A,AM#5/A,ZRO B,AM#20 ... DOUBLE XRES EX,SUM ST,SAVA`). Adding
                // zero to a representable value must not raise FO, and the manual
                // gives ALOG only Z and S - no overflow bit at all. The single-
                // precision arm (005515B-005521B) builds its sentinel with bit
                // operations and never touches the float unit, which is why only
                // the D form was wrong.
                //
                // The tell is precise. The ND maximum round-trips to EXACTLY 2^255,
                // so it arrives here as eField 512 with a ZERO mantissa - the bottom
                // of the next binade, one representable step above the largest ND
                // value and nowhere else. A real overflow lands further out or with
                // mantissa bits set, and still reports. (The rounding that loses the
                // 54th bit happens inside PairToDouble, not in the mant54 step
                // above, which is why detecting it there did not work.)
                if (eField == 512 && mant54 == 0)
                {
                    most = signBit | Exp | Mant;
                    least = 0xFFFFFFFFu;
                    return;
                }
                overflow = true;
                most = signBit | Exp | Mant;
                least = 0xFFFFFFFFu;
                return;
            }
            if (eField < 1)
            {
                underflow = true;
                most = signBit;
                least = 0;
                return;
            }
            most = signBit | ((uint)eField << ExpShift) | (uint)(mant54 >> 32);
            least = (uint)mant54;
        }

        /// <summary>ND double pair -&gt; signed 32-bit integer, truncated toward
        /// zero (EX,CTI DOUBLE); saturates on overflow like the single form.</summary>
        public static int PairToInt32(uint most, uint least, out bool overflow)
        {
            overflow = false;
            uint eField = (most & Exp) >> ExpShift;
            if (eField == 0)
            {
                return 0;
            }
            bool sign = (most & Sign) != 0;
            int actualExp = (int)eField - ExpBias;
            if (actualExp <= 0)
            {
                return 0;                                   // |value| < 1 truncates to 0
            }
            if (actualExp > 32)
            {
                overflow = true;
                return sign ? -(int)0x7FFFFFFF : 0x7FFFFFFF;
            }
            ulong significand = (1UL << 54) | (((ulong)(most & Mant) << 32) | least);   // hidden 0.5 -> bit 54
            ulong intValue = significand >> (55 - actualExp);
            // With actualExp <= 32 the truncated value always fits 32 BITS
            // (significand is 55 bits, shifted right by at least 23). The
            // shift port delivers those raw 32 bits WITHOUT signed
            // saturation: exactly 2^31 WRAPS to INT_MIN (golden vector
            // `W1 / -1 [MIN overflow]`: result 0x80000000, S set), and the
            // UNSIGNED consumers (milestone 13: UDIV's 001415B EX,CTI DOUBLE
            // truncates quotients up to 0xFFFFFFFF) read the same raw bits
            // back as unsigned - a saturation here made 0xFFFFFFFF/1 deliver
            // 0x7FFFFFFF. Signed quotients cannot exceed 2^31, so nothing
            // signed ever sees the (2^31, 2^32) range.
            return sign ? -(int)(uint)intValue : (int)(uint)intValue;
        }

        /// <summary>Native single bits -&gt; signed 32-bit integer, truncated
        /// toward zero (EX,CTI). Verbatim port of Aap.SingleToInt32 /
        /// ND500Float.ToInt32; out-of-range saturates to 0x7FFFFFFF magnitude
        /// and reports overflow.</summary>
        public static int ToInt32(uint bits, out bool overflow)
        {
            overflow = false;
            uint eField = (bits & Exp) >> ExpShift;
            if (eField == 0)
            {
                return 0;
            }
            bool sign = (bits & Sign) != 0;
            uint mantissa = bits & Mant;
            int actualExp = (int)eField - ExpBias;

            // ── 2026-09-28: SILENT WRAP FIXED. The shift arm below computes
            // `significand << (actualExp - 23)` in 32-BIT arithmetic on a 23-bit
            // significand, and its `shift > -32` guard let actualExp reach 54. So every
            // value from about 2^31 up to 2^54 wrapped, with `overflow` left FALSE - a
            // wrong number reported as a good one, which is the one outcome nothing
            // catches. The XML doc above has always promised the opposite ("out-of-range
            // saturates to 0x7FFFFFFF magnitude and reports overflow").
            //
            // The bound is 32, taken from the DOUBLE twin PairToInt32, which has had this
            // check all along. Below it the raw-bits behaviour is DELIBERATE and pinned:
            // the shift port delivers 32 raw bits without signed saturation, exactly 2^31
            // wraps to INT_MIN (golden vector `W1 / -1 [MIN overflow]` records 0x80000000
            // with S set), and the unsigned consumers - UDIV's 001415B EX,CTI truncating
            // quotients up to 0xFFFFFFFF - read those same bits back unsigned. So this
            // must NOT saturate at 2^31; it saturates where the arithmetic stops being
            // representable at all.
            if (actualExp > 32)
            {
                overflow = true;
                return sign ? -(int)0x7FFFFFFF : 0x7FFFFFFF;
            }

            const int MantissaBits = 22;
            uint significand = (1U << MantissaBits) | mantissa;     // hidden 0.1 -> bit 22
            int shift = (MantissaBits + 1) - actualExp;
            uint intValue;
            if (shift >= 32)
            {
                return 0;                                   // |value| < 1 truncates to 0
            }
            if (shift > 0)
            {
                intValue = significand >> shift;
            }
            else if (shift > -32)
            {
                intValue = significand << (-shift);
            }
            else
            {
                overflow = true;
                intValue = 0x7FFFFFFFu;                     // saturate
            }
            return sign ? -(int)intValue : (int)intValue;
        }
    }

    /// <summary>
    /// The external ARITH unit (the classic ND-500's float/shift/convert
    /// boards behind the EXACT/EXUNIT/EXFUNC/XRES microword fields) - milestone
    /// 7. Value-level model per the ND-5000 precedent (survey §1.1): decode ND
    /// bits to host doubles, do host math, re-encode - never simulate
    /// align/normalize/round hardware word by word.
    /// </summary>
    /// <remarks>
    /// <para><b>The EXFUNC op inventory</b> comes from Appendix A (F7 halfword
    /// values, all carrying the EXACT bit 002000B): EX,CTF 002000B (fn 0),
    /// EX,UCTF 002001B, EX,CTIR/CTI 002004/005B, EX,INTR/INT 002006/007B,
    /// EX,SHA 002010B, EX,SHL/SHR 002012/013B, EX,DTOFR 002017B, EX,SUM
    /// 002021B, EX,ASUM/ASUMA 002022/023B, EX,DIFF 002024B, EX,COMPARE
    /// 002025B, EX,ARMULA 002026B, EX,TORMULA 002027B, EX,MUL 002030B,
    /// EX,UMUL 002031B, EX,MULA 002032B, EX,BRMULP 002033B, EX,APMULA
    /// 002034B, EX,PPIMULP 002035B, EX,APIMULA/APIMUL 002036/037B. The
    /// disassembler prints composite fns as EX,CTF + an F,* overlay token
    /// (e.g. entry 000050B `EX,CTF F,NAND` = 002000|000021 = EX,SUM) - the
    /// lossless-decomposition artifact, not two operations.</para>
    /// <para><b>Issue/collect</b>: single-word float ops (F+ entry 000050B)
    /// carry EXACT and XRES together; multi-word ops (F* 000060B has both too,
    /// but W* 000057B and F/ 000066B issue only) leave the result in
    /// <see cref="Result"/> for a later word's XRES or BSEL 700B read (the
    /// collect words 001104B/001105B/001110B). The unit is SYNCHRONOUS here -
    /// the ND-5000 ran the same zero-latency model and the microcode's own
    /// word spacing provides the hardware's delay (survey §1.1 caveat).</para>
    /// <para><b>The divide pipeline</b> (F/ = entries 000066B -&gt; 001261-
    /// 001262 -&gt; collect 001105B): EX,ARMULA "FRST FL DIV STEP A*1/B TO SA",
    /// EX,BRMULP "SEC FL DIV STEP B*1/B TO SP", EX,APIMUL "LAST FL. DIV. STEP
    /// SA*SP(INV)". The hardware seeds 1/B from a reciprocal ROM and refines;
    /// this model computes the quotient host-exactly at ARMULA, which makes
    /// every refinement step an identity (Sp = 1.0, INV(Sp) = 2-Sp = 1.0).
    /// INFERRED value-level equivalence - the differential oracle pins the
    /// delivered result against the functional CpuND500.</para>
    /// <para><b>Intermediate widths - CORRECTED 2026-09-28</b></para>
    /// <para>This paragraph used to read: "Intermediate widths (survey §1.1, matching the
    /// functional CPU bit-for-bit): ADD/SUB/COMPARE and DIV use a host FLOAT intermediate
    /// (functional Add/Subtract/Divide go through ToIeee754Single); MUL uses a host DOUBLE".
    /// <b>That was false for all four of the named operations</b>, and it is kept quoted here
    /// because the rationale is the part that mattered: it asserted a bit-for-bit
    /// justification the code did not implement, so anyone reasoning from it reasoned from
    /// nothing.</para>
    /// <para>Sums and differences use <see cref="FloatAdder"/> and products <see cref="FloatMultiplier"/>, whole numbers of the machine's own
    /// width, and SA holds such a number. The next paragraph holds for the divide, the compare and the conversions.</para>
    /// <para>What the code actually does: <c>Sum</c>, <c>Diff</c>, <c>Compare</c> and
    /// <c>ArMulA</c> all use a plain host <c>double</c>. The narrowing was removed in two
    /// steps - the FTest work took it out of add/subtract/divide/compare after measuring that
    /// it FLUSHED tiny ND operands (an ND single reaches about 2^-256, an IEEE single stops
    /// near 1.2e-38, so a nonzero operand read as zero), and T4.2 took the last casts out of
    /// the divide. Removing it IMPROVED the corpus rather than trading against it: 23313 to
    /// 23330 matches. The only <c>(float)</c> left in this file is inside a comment describing
    /// what used to be there.</para>
    /// <para><b>And the authority named here was the wrong one.</b> "Matching the functional
    /// CPU bit-for-bit" is not a fidelity argument - the functional CpuND500 is an
    /// approximation too, so agreeing with it establishes only that two approximations agree
    /// (global RULE #0c, project RULE #M0). A differential oracle against that lane catches
    /// REGRESSIONS, which is worth having; it never establishes correctness. The microcode and
    /// the manuals are the authority.</para>
    /// </remarks>
    public sealed class ExtArith
    {
        /// <summary>The result register the XRES bit (and the BSEL 700B read -
        /// INFERRED external-result B source, see CpuND500UC.ReadB) delivers to
        /// the result bus: the most significant half, or a 32-bit result.</summary>
        public uint Result;

        /// <summary>
        /// SA, most significant half. SA is the operand latch A of 5008 filled from the floating bus, and the only thing that gives a result to
        /// that bus is the round adder of 5014. So it holds a rounded number of 64 bits.
        /// </summary>
        public uint SaMost;

        /// <summary>
        /// SA, least significant half. A SINGLE function does not use it.
        /// </summary>
        public uint SaLeast;

        /// <summary>
        /// The quotient that the divide steps work on, a host <c>double</c>. A known fault: the machine has rounded numbers in SA and SP here too.
        /// </summary>
        private double _quotient;

        /// <summary>SP - the divide pipeline's reciprocal-product register.</summary>
        public double Sp;

        /// <summary>Float status: last delivered result was zero (COND,MFZ
        /// vocabulary; ST,SAVF Z source).</summary>
        public bool FZ;

        /// <summary>Float status: last delivered result was negative (ST,SAVF
        /// S source; COND,MFS).</summary>
        public bool FS;

        /// <summary>Float status: overflow on the last delivering op (ST,SAVF
        /// O source + the sticky S1 FO bit 14; COND,MFO).</summary>
        public bool FO;

        /// <summary>Float status: underflow on the last delivering op (the
        /// sticky S1 FU bit 13; COND,MFU).</summary>
        public bool FU;

        /// <summary>Divide-by-zero latch, set by EX,ARMULA when the divisor is
        /// zero (COND,MDZ - the F/ entry 000066B `COND,MDZ SET` tests it at
        /// 001261B).</summary>
        public bool Dz;

        /// <summary>Sets the delivered result + its float status from a host
        /// value and the encoder's range flags.</summary>
        private void Deliver(double value, bool overflow, bool underflow, uint bits)
        {
            Result = bits;
            ResultLeastValid = false;           // this function has no least significant half in the model
            FZ = value == 0.0 || underflow;     // an underflowed result IS zero
            FS = value < 0.0;
            FO = overflow;
            FU = underflow;
        }

        /// <summary>Encodes and delivers a host value as a native single.</summary>
        private void DeliverEncoded(double value)
        {
            uint bits = Float500.FromDouble(value, out bool fo, out bool fu);
            Deliver(value, fo, fu, bits);
        }

        private void Deliver(in FloatResult result)
        {
            Result = result.Most;
            ResultLeast = result.Least;
            ResultLeastValid = true;
            SetStatus(in result);
        }

        // A result that goes to SA. The bus of the CPU gets nothing, and the status is the same as for one that goes there.
        private void Save(in FloatResult result)
        {
            SaMost = result.Most;
            SaLeast = result.Least;
            SetStatus(in result);
        }

        private void SetStatus(in FloatResult result)
        {
            FZ = result.Zero;
            FS = result.Negative;
            FO = result.Overflow;
            FU = result.Underflow;
        }

        /// <summary>EX,SUM (fn 21B): float add A + B to CPU.</summary>
        public void Sum(uint a, uint b)
        {
            Deliver(FloatAdder.Add(a, 0, b, 0, false, true));
        }

        /// <summary>EX,ASUM (fn 22B): float add SA + B to CPU.</summary>
        public void ASum(uint b)
        {
            Deliver(FloatAdder.Add(SaMost, 0, b, 0, false, true));
        }

        /// <summary>EX,ASUMA (fn 23B): float add SA + B to SA.</summary>
        public void ASumA(uint b)
        {
            Save(FloatAdder.Add(SaMost, 0, b, 0, false, true));
        }

        /// <summary>EX,DIFF (fn 24B): float subtract A - B to CPU (also the F
        /// COMP entry 000024B's engine - the status-only compare delivers the
        /// difference nowhere and ST,SAVF reads Z/S off it).</summary>
        public void Diff(uint a, uint b)
        {
            Deliver(FloatAdder.Add(a, 0, b, 0, true, true));
        }

        /// <summary>EX,COMPARE (fn 25B): compare A and B - status only, the
        /// difference is computed but the result register keeps its value.
        /// NATIVE-range (host double) comparison: a compare delivers no
        /// encoded result, so there is no functional-match reason to narrow
        /// to host float - and narrowing would flush tiny ND values (below
        /// ~1.2e-38) to zero and call them EQUAL, which the native hardware
        /// would not (a host double carries the full ND 9-bit-exponent range
        /// exactly).</summary>
        public void Compare(uint a, uint b)
        {
            double diff = Float500.ToDouble(a) - Float500.ToDouble(b);
            FZ = diff == 0.0;
            FS = diff < 0.0;
            FO = false;
            FU = false;
        }

        /// <summary>
        /// EX,MUL (fn 30B) with a FLOAT type: A * B to CPU.
        /// </summary>
        public void MulFloat(uint a, uint b)
        {
            Deliver(FloatMultiplier.Multiply(a, 0, b, 0, true));
        }

        /// <summary>
        /// The DOUBLE (64-bit pair) forms of SUM/DIFF/MUL (milestone 14 - the
        /// D ADD3/SUB3/MUL3 compute words 001161B/001173B/001205B `A,AM#20
        /// ... EX,CTF DOUBLE F,NAND/NOR/ANDCA`): both operands are ND double
        /// PAIRS (A = the AM#20:AL#20 staging pair, B = the ORB'ed most word
        /// + the MV,DTOXBL least latch), the result pair lands in
        /// <see cref="Result"/>/<see cref="ResultLeast"/> for the 001106B/
        /// 001107B collect. Add and subtract go through <see cref="FloatAdder"/> and multiply through <see cref="FloatMultiplier"/>, which have
        /// the machine's own widths. Divide still uses a host double, which has 53 bits for the 55 of the machine: a known fault.
        /// </summary>
        /// <param name="fn">
        /// 0 = add, 1 = subtract, 2 = multiply, 3 = divide.
        /// </param>
        /// <param name="aMost">A-pair most word.</param>
        /// <param name="aLeast">A-pair least word.</param>
        /// <param name="bMost">B-pair most word.</param>
        /// <param name="bLeast">B-pair least word.</param>
        public void ArithDouble(int fn, uint aMost, uint aLeast, uint bMost, uint bLeast)
        {
            if (fn <= 1)
            {
                FloatResult sum = FloatAdder.Add(aMost, aLeast, bMost, bLeast, fn == 1, false);
                Deliver(in sum);
                return;
            }

            if (fn == 2)
            {
                Deliver(FloatMultiplier.Multiply(aMost, aLeast, bMost, bLeast, false));
                return;
            }

            // fn 3 = DIVIDE (2026-09-04, EX,TORMULA DOUBLE - see TorMulADouble).
            double a = Float500.PairToDouble(aMost, aLeast);
            double b = Float500.PairToDouble(bMost, bLeast);
            Dz = b == 0.0;
            double value = Dz ? 0.0 : a / b;
            Float500.PairFromDouble(value, out uint most, out uint least, out bool fo, out bool fu);
            Result = most;
            ResultLeast = least;
            ResultLeastValid = true;
            FZ = value == 0.0 || fu;
            FS = value < 0.0;
            FO = fo;
            FU = fu;
        }

        /// <summary>EX,MULA (fn 32B): A * B to SA.</summary>
        public void MulAFloat(uint a, uint b)
        {
            Save(FloatMultiplier.Multiply(a, 0, b, 0, true));
        }

        /// <summary>
        /// EX,MULA DOUBLE (milestone 19 - D MULAD's product word 002135B):
        /// SA := A-pair * B-pair. The word carries `SET COND,MFUFO`, and
        /// 002136B branches to the under/overflow arms on the status.
        /// </summary>
        public void MulADouble(uint aMost, uint aLeast, uint bMost, uint bLeast)
        {
            Save(FloatMultiplier.Multiply(aMost, aLeast, bMost, bLeast, false));
        }

        /// <summary>
        /// EX,ASUM DOUBLE (milestone 19 - D MULAD's delivery word 002137B /
        /// the overflow arm 002142B): result pair := SA + B-pair, for the
        /// same-word XRES pair delivery into the Rn register pair.
        /// </summary>
        public void ASumDouble(uint bMost, uint bLeast)
        {
            Deliver(FloatAdder.Add(SaMost, SaLeast, bMost, bLeast, false, false));
        }

        /// <summary>EX,MUL/EX,UMUL with an INTEGER type: width-typed multiply
        /// (the issue words are ORT-typed - 000057B for Wn *, 000256B for the
        /// MULAD family). Milestone 14: the width matters - the signed inputs
        /// sign-extend from the OR'ed width and FO (what COND,MFO latches for
        /// the MULAD overflow arm 002127B) is "the product does not fit the
        /// SIGNED width", which is how the functional Mulad's two-step model
        /// attributes the multiply's excess (BY 33*7 = 231 overflows the
        /// byte). W keeps the milestone-12 32-bit shape byte for byte.</summary>
        /// <param name="a">The A-bus operand.</param>
        /// <param name="b">The B-bus operand.</param>
        /// <param name="signedMul">True for EX,MUL, false for EX,UMUL.</param>
        /// <param name="typ">The OR'ed TYP code (0=W, 2=HW, 3=BY).</param>
        public void MulInt(uint a, uint b, bool signedMul, int typ = 0)
        {
            if (signedMul && typ == 3)
            {
                a = (uint)(sbyte)a;
                b = (uint)(sbyte)b;
            }
            else if (signedMul && typ == 2)
            {
                a = (uint)(short)a;
                b = (uint)(short)b;
            }
            long prod = signedMul
                ? (long)(int)a * (int)b
                : (long)((ulong)a * b);
            uint bits = (uint)prod;
            Result = bits;
            // Z and S at the OR'ed TYPE's width - the manual's rule for every
            // integer multiply ("product = 0 -> Z, product.signbit -> S" at
            // the instruction width; ch.11.3/11.13: MUL4 tests the LOWER PART
            // of the double-length result). MILESTONE-17 CORRECTION: the old
            // full-32-bit test made BY MUL4 0x30*0x20 report Z=0 (low byte
            // 0x600 & 0xFF = 0 - the 001336B `ST,SAVF TYP,BY` collect wants
            // the typed low part); oracle-pinned by Oracle_Mul4.
            switch (typ)
            {
                case 3:
                    FZ = (bits & 0xFFu) == 0;
                    FS = (bits & 0x80u) != 0;
                    break;
                case 2:
                    FZ = (bits & 0xFFFFu) == 0;
                    FS = (bits & 0x8000u) != 0;
                    break;
                default:
                    FZ = bits == 0;
                    FS = (bits & 0x80000000u) != 0;
                    break;
            }
            FO = signedMul
                ? typ switch
                {
                    3 => prod != (sbyte)bits,
                    2 => prod != (short)bits,
                    _ => prod != (int)bits,
                }
                : (ulong)prod > uint.MaxValue;
            FU = false;
        }

        // ------------------------------------------------------------------
        // The WIDE (64-bit) integer multiply of the MUL4-W/UMUL bodies
        // (milestone 17). The W flavors collect the double-length product in
        // TWO EX words: 001345B/001376B `D,AD#23 ... EX,MUL/EX,UMUL 40B`
        // (SHORT ARG 40B = 32 - the wide mode select) delivers the HIGH word,
        // then 001346B/001377B (same function, no arg) delivers the LOW word
        // into AD#22. The unit computes the product ONCE and holds the low
        // half - the second word is a RESULT-HALF READ, not a fresh multiply
        // (its ORB consume has stepped the operand cursor to the DESTINATION
        // operand, whose old value cannot be a multiplicand). INFERRED
        // hold-and-read model (TICK-MODEL item 91), oracle-pinned by
        // Oracle_Mul4 / Oracle_Umul.
        // ------------------------------------------------------------------

        /// <summary>The held LOW product word of a wide multiply (valid while
        /// <see cref="WideLowPending"/>).</summary>
        public uint WideLow;

        /// <summary>True between the wide multiply's HIGH delivery and the
        /// following low-half read.</summary>
        public bool WideLowPending;

        /// <summary>The wide-mode first word (SARG 40B): computes the 64-bit
        /// product, delivers the HIGH word, holds the LOW word. FO = the
        /// standard W overflow test (signed: product does not fit int32;
        /// unsigned: high word nonzero); FZ/FS are rewritten by the low-half
        /// read - the ST,SAVF collect (001347B/001400B) runs after it.</summary>
        public void MulIntWide(uint a, uint b, bool signedMul)
        {
            long prod = signedMul
                ? (long)(int)a * (int)b
                : (long)((ulong)a * b);
            Result = (uint)((ulong)prod >> 32);
            WideLow = (uint)prod;
            WideLowPending = true;
            FO = signedMul ? prod != (int)(uint)prod : (ulong)prod > uint.MaxValue;
            FU = false;
        }

        /// <summary>The wide-mode second word (no arg, pending held low):
        /// delivers the LOW product word and sets Z/S from it (the manual's
        /// "lower part of double length result" status rule); FO kept from
        /// the wide computation.</summary>
        public void MulIntWideLow()
        {
            Result = WideLow;
            FZ = WideLow == 0;
            FS = (WideLow & 0x80000000u) != 0;
            WideLowPending = false;
        }

        /// <summary>
        /// EX,ARMULA (fn 26B) "FRST FL DIV STEP A*1/B TO SA": latches the divide-by-zero
        /// condition and computes the quotient into SA.
        /// </summary>
        /// <remarks>
        /// With the quotient exact in SA, the BRMULP/APIMUL refinement steps become identities -
        /// the value-level fold of the reciprocal pipeline (INFERRED; oracle-pinned end result).
        /// <para><b>The host float intermediates were removed 2026-09-26 (plan item T4.2)</b></para>
        /// This used to compute the quotient as <c>(float)ToDouble(a) / (float)ToDouble(b)</c>,
        /// copying the functional Divide's path. That is a DOUBLE ROUNDING: an ND-500 single is a
        /// 9-bit exponent with a 22-bit stored mantissa plus the hidden bit, so 23 significant
        /// bits, while IEEE single has 24. The value was rounded to 24 bits here and then rounded
        /// again to 23 by <c>Float500.FromDouble</c>, and two roundings differ from one by exactly
        /// one unit in the last place. The cast also could not carry the ND 9-bit exponent range.
        /// Measured over the golden sweep: matches 32910 -to- 32923, divergences 2014 -to- 2001.
        /// <para><b>Known regression this carries, accepted deliberately</b></para>
        /// Four cases get WORSE, all in one family:
        ///  - <c>ARITHMETIC_div2</c> 27 -to- 24 divergences, better.
        ///  - <c>ARITHMETIC_div3</c> 58 -to- 44 divergences, better.
        ///  - <c>FLOAT_MATH_atan</c> 28 -to- 32 divergences, WORSE by four.
        /// <c>atan</c> moves at all because it divides internally, so an exact quotient changes
        /// what its closing polynomial rounds. Net is 13 fewer divergences; Ronny took the trade
        /// on 2026-09-26 with the atan regression logged rather than hidden. It is an open item -
        /// see T4.2 in the ND500UC plan.
        /// <para><b>Correction: the test suite DOES see this regression</b></para>
        /// On 2026-09-26 this comment claimed the suite could not see it, on the grounds that the
        /// golden gate is only a floor on total matches. That was wrong, and it came from verifying
        /// with the wrong project. <c>GoldenVectorSweepTests</c> carries a PER-FAMILY diverge pin and
        /// it caught this exactly - <c>FLOAT_MATH_atan.json expected 28 but was 32</c> - while
        /// <c>Oracle_FDiv</c> separately failed because the <c>1/3</c> case this change FIXED was still
        /// on its known-divergence whitelist. Both had to be updated deliberately. So the coverage
        /// existed all along; only my verification was incomplete.
        /// <para><b>What this experiment does NOT settle</b></para>
        /// Whether the real ND-500 FPU rounds once or twice. Neither lane's rounding is carved
        /// from microcode, and the golden itself comes from the functional lane, which narrows
        /// through host single in places of its own. So "matches the golden" and "is right" are
        /// still different targets for this method.
        /// </remarks>
        public void ArMulA(uint a, uint b)
        {
            double db = Float500.ToDouble(b);
            Dz = db == 0.0;
            SaveQuotient(Dz ? 0.0 : Float500.ToDouble(a) / db);
        }

        /// <summary>EX,BRMULP (fn 33B) "SEC FL DIV STEP B*1/B TO SP": with the
        /// exact reciprocal folded into ARMULA, SP = 1.0 exactly.</summary>
        public void BrMulP()
        {
            Sp = Dz ? 0.0 : 1.0;
        }

        /// <summary>EX,APMULA (fn 34B): SA * SP to SA (double-divide refinement).</summary>
        public void ApMulA()
        {
            Float500.PairFromDouble(Sp, out uint most, out uint least, out bool _, out bool _);
            Save(FloatMultiplier.Multiply(SaMost, SaLeast, most, least, false));
            _quotient = Float500.PairToDouble(SaMost, SaLeast);
        }

        // A divide step that ends in SA: the number for the next step, and SA as the other functions read it.
        private void SaveQuotient(double value)
        {
            _quotient = value;
            Float500.PairFromDouble(value, out SaMost, out SaLeast, out bool _, out bool _);
        }

        /// <summary>EX,PPIMULP (fn 35B) "4. FL DIV STEP SP*SP(INV)": SP :=
        /// SP * (2 - SP), the Newton reciprocal-refinement step (identity at
        /// SP = 1.0).</summary>
        public void PpiMulP()
        {
            Sp *= 2.0 - Sp;
        }

        /// <summary>EX,APIMULA (fn 36B) "THIRD FL DIV STEP SA*SP(INV)": SA :=
        /// SA * (2 - SP).</summary>
        public void ApiMulA()
        {
            SaveQuotient(_quotient * (2.0 - Sp));
        }

        /// <summary>EX,APIMUL (fn 37B) "LAST FL. DIV. STEP SA*SP(INV)":
        /// deliver SA * (2 - SP) to CPU - the divide's collect value.</summary>
        public void ApiMul()
        {
            DeliverEncoded(_quotient * (2.0 - Sp));
        }

        /// <summary>
        /// EX,TORMULA (fn 27B) in its DOUBLE form: the CPU-delivered quotient
        /// A / B (2026-09-04).
        /// </summary>
        /// <remarks>
        /// <para>Appendix A glosses fn 27B as "A * 1/A TO SA", which reads as a
        /// one-operand identity. The words say otherwise: all twelve float uses
        /// in CONT-STORE-10611 are <c>EXUNIT=1</c> (DOUBLE), carry XRES, and
        /// present TWO DISTINCT registers - 001724B/001725B are
        /// <c>A,AM#20 B,AM#30 D,AD#32 ... DOUBLE XRES EX,TORMULA</c>, where
        /// AM#20 is the argument and AM#30 the current guess. A one-operand
        /// function would have no use for the B select.</para>
        /// <para>What it must produce is fixed by the caller. 001724B jumps to
        /// the shared subroutine 001760B, which is
        /// <c>A,AM#32 B,AM#30 D,AD#30 EX,SUM DOUBLE</c> - the TORMULA result
        /// (AM#32) plus the guess - and 001761B then subtracts a single
        /// exponent unit from AM#30, which halves it. That is Newton's
        /// iteration for a square root, g' = (g + a/g) / 2, so TORMULA is
        /// a / g: a plain divide of the A operand by the B operand.</para>
        /// <para>Before this, the dispatch answered <c>false</c> for every
        /// EXUNIT != 0 case, so all twelve real uses were unhandled and SQRT
        /// returned guess/4 - the measured 0.75 relative error. The single
        /// form below is kept for a caller that has never been observed.</para>
        /// </remarks>
        public void TorMulADouble(uint aMost, uint aLeast, uint bMost, uint bLeast)
        {
            ArithDouble(3, aMost, aLeast, bMost, bLeast);
        }

        /// <summary>
        /// EX,TORMULA (fn 27B), single form - NOT MODELLED. Always throws.
        /// </summary>
        /// <remarks>
        /// <para><b>It used to answer 1.0 for every non-zero input</b></para>
        /// The old body read the operand only to test it against zero and then set
        /// <c>Sa = 1.0</c>. That implemented Appendix A's gloss of fn 27B, "A * 1/A TO SA",
        /// read as a one-operand identity.
        /// <para><b>Why that gloss is not good enough to stand on</b></para>
        /// The same gloss is contradicted by the twelve real float uses of this function
        /// number in CONT-STORE-10611: every one is <c>EXUNIT=1</c> and presents TWO
        /// distinct registers, and the caller's Newton iteration fixes the result as
        /// <c>a / g</c> - see <see cref="TorMulADouble"/>. So the one-operand reading is
        /// known to be misleading for fn 27B, and a value derived from it is a guess.
        /// <para><b>Why it throws rather than keeping a plausible number</b></para>
        /// No caller has ever been observed, so nothing regresses - but the old body was
        /// not guarded either, which means a future caller would have silently received
        /// 1.0. Global RULE #0c and the project's RULE #M0 both say an unimplemented path
        /// must fail loudly rather than return a plausible value, because a plausible
        /// number is the one outcome nothing ever catches. The dispatch in
        /// <c>ExecuteExternalOp</c> now returns false for this case, so the engine raises
        /// its standard "not modeled yet" with the control-store address; this throw is
        /// the second line of defence for any other caller.
        /// <para>If a real single-form use is ever found, carve what its caller does with
        /// the result - as was done for the double form - and implement that. Do not
        /// reinstate the identity.</para>
        /// </remarks>
        /// <param name="a">
        /// The A operand, in ND single-precision bits.
        /// </param>
        /// <exception cref="NotImplementedException">
        /// Always. The single form of EX,TORMULA is not modelled.
        /// </exception>
        public void TorMulA(uint a)
        {
            throw new NotImplementedException(
                $"EX,TORMULA 27B single form (EXUNIT 0) is not modeled - operand 0x{a:X8}. "
                + "It previously answered 1.0 for every non-zero input, from Appendix A's "
                + "\"A * 1/A TO SA\" gloss, which the twelve real DOUBLE uses contradict. "
                + "Carve a real caller before implementing it.");
        }

        /// <summary>EX,CTF (fn 0) "CONVERT TO FLOATING": signed integer B
        /// (sign-extended from the word's data-type width) to native single.</summary>
        public void Ctf(uint b, int typ)
        {
            int value = typ switch
            {
                2 => (short)b,                  // TYP,HW
                3 => (sbyte)b,                  // TYP,BY
                _ => (int)b,                    // TYP,W (and F - full width)
            };
            uint bits = Float500.FromInt32(value);
            Deliver(value, false, false, bits);
        }

        /// <summary>EX,CTI (fn 5) "CONVERT TO INTEGER TRUNCATED": native single
        /// B to a signed integer, truncated toward zero.</summary>
        public void Cti(uint b)
        {
            int value = Float500.ToInt32(b, out bool overflow);
            Result = (uint)value;
            FZ = value == 0;
            FS = value < 0;
            FO = overflow;
            FU = false;
        }

        // ------------------------------------------------------------------
        // Milestone 12: the DOUBLE flavor of the divide chain - the INTEGER
        // divide path (Wn / entry 000065B -> 001212B -> sub 001217B ->
        // 001220B-001224B -> collect 001104B; BY/H twins 000063B/000064B).
        // The 64-bit result travels as an ND double PAIR: <see cref="Result"/>
        // holds the MOST word, <see cref="ResultLeast"/> the LEAST - a DOUBLE
        // XRES into a D,AD#n destination writes AM#n := most, AL#n := least
        // (the real float bus's most/least delivery; engine Tick handles it).
        // ------------------------------------------------------------------

        /// <summary>LEAST word of the last DOUBLE delivery (see above).</summary>
        public uint ResultLeast;

        /// <summary>
        /// Whether <see cref="ResultLeast"/> holds a real least half.
        /// </summary>
        /// <remarks>
        /// <para><b>Why this exists</b></para>
        /// Two functions produce a ONE-WORD result and used to fill
        /// <see cref="ResultLeast"/> with a COPY of <see cref="Result"/>: <c>CtiDouble</c> copied
        /// the 32-bit integer and <c>DtofDouble</c> copied the single-precision word. Neither copy
        /// is the least half of anything - the dispatch knows the result is one word and says so at
        /// the EX 20B arm - so any consumer reading the least half got a plausible number that was
        /// never computed as one.
        /// <para>Setting it to zero instead would not help, because zero is a real least half. So
        /// the validity travels beside the value and the readers refuse when it is false, which is
        /// the refusal boundary the float unit otherwise lacks.</para>
        /// </remarks>
        public bool ResultLeastValid;

        /// <summary>
        /// The last function the microprogram started is one that is not built (the decimal arithmetic, or a function code), so there is no result.
        /// The words that take one stop.
        /// </summary>
        public bool ResultMissing;

        /// <summary>EX,CTF DOUBLE: signed integer -&gt; ND double pair (001212B
        /// converts the dividend into AD#20, sub word 001217B the ORB divisor
        /// into AD#21).</summary>
        public void CtfDouble(uint b, int typ)
        {
            int value = typ switch
            {
                2 => (short)b,                  // TYP,HW
                3 => (sbyte)b,                  // TYP,BY
                _ => (int)b,
            };
            Float500.PairFromInt32(value, out uint most, out uint least);
            Result = most;
            ResultLeast = least;
            ResultLeastValid = true;
            FZ = value == 0;
            FS = value < 0;
            FO = false;
            FU = false;
        }

        /// <summary>EX,UCTF DOUBLE (milestone 13): UNSIGNED integer -&gt; ND
        /// double pair - the UDIV chain's operand staging (001403B dividend
        /// AM#30, 001404B divisor AM#31, both <c>D,AD#2x ... EX,CTF DOUBLE
        /// XRES EXFUNC=1</c>). The MOST word is bit-identical to what the
        /// single-form UCTF (ExecuteExternal) delivers for the same value -
        /// which is why the trap sorter's 011262B (a D,AM#20 consumer of the
        /// MOST word only) is unaffected by the pair delivery.</summary>
        public void UctfDouble(uint b)
        {
            Float500.PairFromUInt32(b, out uint most, out uint least);
            Result = most;
            ResultLeast = least;
            ResultLeastValid = true;
            FZ = b == 0;
            FS = false;
            FO = false;
            FU = false;
        }

        /// <summary>EX,ARMULA DOUBLE (001220B `A,AM#20 B,AM#21 ... F,XNOR`):
        /// first divide step over the 64-bit register PAIRS - the quotient is
        /// computed host-exactly into SA (the single-precision fold applied to
        /// the double pipeline; BRMULP/APIMULA/PPIMULP then run as the SAME
        /// identities on SA/SP - no double twins needed for them).</summary>
        public void ArMulADouble(uint aMost, uint aLeast, uint bMost, uint bLeast)
        {
            double db = Float500.PairToDouble(bMost, bLeast);
            Dz = db == 0.0;
            SaveQuotient(Dz ? 0.0 : Float500.PairToDouble(aMost, aLeast) / db);
        }

        /// <summary>EX,APIMUL DOUBLE (sub 001421B `D,AD#20 ... XRES F,ADIR`):
        /// deliver SA * (2 - SP) as an ND double pair.</summary>
        public void ApiMulDouble()
        {
            double value = _quotient * (2.0 - Sp);
            Float500.PairFromDouble(value, out uint most, out uint least, out bool fo, out bool fu);
            Result = most;
            ResultLeast = least;
            ResultLeastValid = true;
            FZ = value == 0.0 || fu;
            FS = value < 0.0;
            FO = fo;
            FU = fu;
        }

        /// <summary>EX,CTI DOUBLE (EXFUNC 5 at 001224B `B,AM#20 ORT`): the
        /// rounded quotient PAIR (AM#20:AL#20 - the microcode's own +epsilon
        /// rounding at 001422B/001423B rides the register file) truncated
        /// toward zero to a signed integer.</summary>
        public void CtiDouble(uint bMost, uint bLeast)
        {
            int value = Float500.PairToInt32(bMost, bLeast, out bool overflow);
            Result = (uint)value;
            // ONE-WORD RESULT. This used to copy the integer into ResultLeast, which is not
            // the least half of anything - see the ResultLeastValid remarks. The value is
            // left as the copy so a diagnostic still shows something recognisable, but the
            // flag is what the readers obey, and they refuse.
            ResultLeast = (uint)value;
            ResultLeastValid = false;
            FZ = value == 0;
            FS = value < 0;
            FO = overflow;
            FU = false;
        }

        // ------------------------------------------------------------------
        // A1 (2026-09-02): the two functions the ALOG2 routines run that the
        // model had no case for. Both were found by RUNNING entry 001064B/
        // 001065B through the oracle and reading the word the run stopped on,
        // not by reading the store for candidates.
        // ------------------------------------------------------------------

        /// <summary>EX,INTR DOUBLE (fn 6B, "INTEGER PART IN FLOATING FORMAT
        /// ROUNDED" - guide table, mnemonic value 2006B): the B pair with its
        /// fraction removed, still a double. The D ALOG2 routine's first step
        /// after scaling (006243B <c>B,AM#33 D,AD#32 ... EX 6B DOUBLE XRES</c>,
        /// then 006244B AD#34 := AM#33 - AM#32 = the fractional part the
        /// polynomial consumes).</summary>
        /// <remarks>
        /// ROUNDING MODE IS NOT ESTABLISHED. "Rounded" is implemented as
        /// round-half-away-from-zero (add 0.5 to the magnitude and truncate -
        /// the shape a hardware rounder takes). Half-to-even would differ only
        /// at exact .5 inputs, which the oracle corpus does not contain; if a
        /// case ever does, the difference is one integer step and this note
        /// is where to look. [I]
        /// </remarks>
        public void IntrDouble(uint bMost, uint bLeast)
        {
            double value = RoundHalfAway(Float500.PairToDouble(bMost, bLeast));
            Float500.PairFromDouble(value, out uint most, out uint least, out bool fo, out bool fu);
            Result = most;
            ResultLeast = least;
            ResultLeastValid = true;
            FZ = value == 0.0;
            FS = value < 0.0;
            FO = fo;
            FU = fu;
        }

        /// <summary>EX 20B DOUBLE: the A pair delivered as a native SINGLE
        /// float - the F ALOG2 delivery word 005500B <c>A,AM#30 B,AM#5(=0.0)
        /// ORD TYP,F ... EX 20B DOUBLE XRES ST,SAVA</c>.</summary>
        /// <remarks>
        /// <para>Code 20B has NO NAME in the assembler's mnemonic table (the
        /// gap after 17B DTOFR, "CONVERT DOUBLE TO SINGLE FLOATING WITH
        /// ROUNDING"). What identifies it is the operand shape: the Micro
        /// Program Guide says conversions use the B operand only, "the
        /// exception to this is the EX,DTOFR command which needs operand
        /// supplied on the A-operand with B-operand equal to zero" - and
        /// 005500B is exactly that shape, delivering into a 32-bit register.
        /// So 20B is read as the double-to-single convert next to DTOFR. [I]
        /// </para>
        /// <para>Rounded or truncated is the last mantissa bit and is NOT
        /// established; the codec used here rounds. The host-math oracle at
        /// 1e-5 cannot tell the two apart - a bit-exact functional match
        /// could, and would settle it.</para>
        /// </remarks>
        public void DtofDouble(uint aMost, uint aLeast)
        {
            double value = Float500.PairToDouble(aMost, aLeast);
            uint bits = Float500.FromDouble(value, out bool fo, out bool fu);
            Result = bits;
            // ONE-WORD RESULT - the dispatch's EX 20B arm says so outright ("the result is
            // ONE 32-bit word for the ORD register, not a pair"). The copy below is not a
            // least half; the flag is, and the readers refuse on it.
            ResultLeast = bits;
            ResultLeastValid = false;
            FZ = value == 0.0 || fu;
            FS = value < 0.0;
            FO = fo;
            FU = fu;
        }

        /// <summary>Round-half-away-from-zero to an integer value (the INTR
        /// convention used here - see <see cref="IntrDouble"/> for why the
        /// exact-.5 behaviour is marked unverified).</summary>
        private static double RoundHalfAway(double v)
        {
            return Math.Sign(v) * Math.Floor(Math.Abs(v) + 0.5);
        }

        /// <summary>EX,INT (fn 7B) SINGLE - "INTEGER PART IN FLOATING FORMAT
        /// TRUNCATED": the B operand with its fraction removed toward zero,
        /// still a float. The one-word entry 000250B (<c>ORB ORD TYP,F ...
        /// EX XRES EXFUNC=7</c>) = Fn INT, the instruction the real CPU-STAT
        /// executes right after ALOG2 (<c>d1 int r4</c>, 2026-09-02).</summary>
        public void Int(uint b)
        {
            double value = Math.Truncate(Float500.ToDouble(b));
            DeliverEncoded(value);
        }

        /// <summary>EX,INT (fn 7B) DOUBLE - the pair form (000252B, reached
        /// through the 000251B least-word fetch).</summary>
        public void IntDouble(uint bMost, uint bLeast)
        {
            double value = Math.Truncate(Float500.PairToDouble(bMost, bLeast));
            Float500.PairFromDouble(value, out uint most, out uint least, out bool fo, out bool fu);
            Result = most;
            ResultLeast = least;
            ResultLeastValid = true;
            FZ = value == 0.0;
            FS = value < 0.0;
            FO = fo;
            FU = fu;
        }

        /// <summary>EX,INTR (fn 6B) SINGLE - integer part rounded, in float
        /// format (entry 000253B <c>ORB ORD TYP,F ... EX XRES F,A-B-1</c> = Fn
        /// INTR). Same rounding caveat as <see cref="IntrDouble"/>.</summary>
        public void Intr(uint b)
        {
            double value = RoundHalfAway(Float500.ToDouble(b));
            DeliverEncoded(value);
        }
    }
}
