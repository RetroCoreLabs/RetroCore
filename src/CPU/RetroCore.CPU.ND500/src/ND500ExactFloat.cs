//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
using System;
using System.Numerics;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// Exact ND-500 floating point add, subtract, multiply and divide on the raw register
    /// bits, for computing corpus expectations without host IEEE arithmetic.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Formats (ND-05.009.4 7.2.5 and 7.2.6): sign, 9-bit exponent with bias 256, and a
    /// mantissa of 22 (single) or 54 (double) stored bits plus one implicit bit. The value is
    /// S * 2**(e-256) * M with 0.5 &lt;= M &lt; 1. "An operand with exponent = 0 is treated as
    /// exactly zero, with no respect to the sign nor the mantissa."
    /// </para>
    /// <para>
    /// Rounding (7.2.7, Figure 20): with L the last kept mantissa bit, G the next bit and St the
    /// OR of all bits below G, "if G=1 and (St=1 or L=1) then add one to the least significant
    /// bit of mantissa".
    /// </para>
    /// <para>
    /// Host arithmetic cannot produce these results: IEEE single rounds at 24 bits before the
    /// value is cut to the ND-500's 23, and IEEE double keeps 53 bits against the ND-500's 55.
    /// Both errors reached the corpus (FloatDiv_F_2_40800000, DoubleDiv_D_2_4080000000000000).
    /// </para>
    /// <para>
    /// A result outside the exponent range throws: these helpers compute ordinary results only,
    /// and an overflow or underflow scenario must state its trap explicitly.
    /// </para>
    /// </remarks>
    public static class ND500ExactFloat
    {
        private const int SingleMantissaBits = 22;
        private const int DoubleMantissaBits = 54;

        /// <summary>ND-500 single 1.0 (exponent field 257, mantissa 0).</summary>
        public const uint SingleOne = 0x40400000u;

        /// <summary>ND-500 double 1.0 (exponent field 257, mantissa 0).</summary>
        public const ulong DoubleOne = 0x4040000000000000ul;

        /// <summary>
        /// The largest possible float or double with the given sign: exponent field all ones
        /// (511), mantissa all ones. Manual 6.5.1: floating overflow stores "the largest possible
        /// floating point value ... with the sign of the result", and divide by zero leaves "the
        /// largest possible value in the destination with the sign of the dividend". The value is
        /// 2**255 * (1 - 2**-23), "approximately 5.8E+76" (7.2.5), for the float.
        /// </summary>
        /// <param name="negative">True for the negative value (sign bit set).</param>
        /// <param name="isDouble">True for the 64-bit double, false for the 32-bit float.</param>
        public static ulong Largest(bool negative, bool isDouble)
        {
            int mb = isDouble ? DoubleMantissaBits : SingleMantissaBits;
            ulong signBit = (negative ? 1ul : 0ul) << (mb + 9);
            return signBit | (511ul << mb) | ((1ul << mb) - 1);
        }

        public static uint Add(uint a, uint b) => (uint)Compute('+', a, b, SingleMantissaBits);
        public static uint Sub(uint a, uint b) => (uint)Compute('-', a, b, SingleMantissaBits);
        public static uint Mul(uint a, uint b) => (uint)Compute('*', a, b, SingleMantissaBits);
        public static uint Div(uint a, uint b) => (uint)Compute('/', a, b, SingleMantissaBits);

        public static ulong AddD(ulong a, ulong b) => Compute('+', a, b, DoubleMantissaBits);
        public static ulong SubD(ulong a, ulong b) => Compute('-', a, b, DoubleMantissaBits);
        public static ulong MulD(ulong a, ulong b) => Compute('*', a, b, DoubleMantissaBits);
        public static ulong DivD(ulong a, ulong b) => Compute('/', a, b, DoubleMantissaBits);

        /// <summary>Floating overflow and underflow reported by <see cref="Op"/>.</summary>
        public const uint ExcFo = 1, ExcFu = 2;

        /// <summary>
        /// One operation ('+', '-', '*', '/') that also computes the out-of-range results: "The
        /// largest possible floating point value will be stored in the destination, with the sign
        /// of the result" on floating overflow, and "A value of zero will be stored in the
        /// destination, with the sign of the result" on floating underflow (6.5.1).
        /// </summary>
        public static ulong Op(char op, ulong a, ulong b, bool isDouble, out uint exc)
        {
            uint e = 0;
            ulong r = Compute(op, a, b, isDouble ? DoubleMantissaBits : SingleMantissaBits, ref e, true);
            exc = e;
            return r;
        }

        /// <summary>
        /// Add or subtract as the adder of the ND-500 does it with a number that has exponent 0 and other bits set: the exponent only takes the leading 1 away, and the
        /// other bits count. The sum of 0 and such a number is then too small: a zero with the sign, and <see cref="ExcFu"/>.
        /// </summary>
        /// <remarks>
        /// This is not what the manual says (ND-05.009.4, 7.2.5: "exactly zero, with no respect to the sign nor the mantissa"). It is right after the microprogram of the
        /// ND-500, which hands both numbers to the adder in one word (<c>EX,SUM</c> 000050B and 000052B, <c>EX,DIFF</c> 000054B and 000056B), after the drawing of the adder (5008
        /// sheet 1), and after Norsk Data's test program N500-VERIFY, module FLOAT-CONR: D FCONR of 0000000000000001 gives status 2000 on the ND-500 and 0020 on the ND-5000.
        /// </remarks>
        /// <param name="op">
        /// '+' or '-'.
        /// </param>
        /// <param name="a">
        /// The first number.
        /// </param>
        /// <param name="b">
        /// The second number.
        /// </param>
        /// <param name="isDouble">
        /// True for D.
        /// </param>
        /// <param name="exc">
        /// <see cref="ExcFo"/>, <see cref="ExcFu"/> or 0.
        /// </param>
        /// <returns>
        /// The result.
        /// </returns>
        public static ulong AdderOfTheNd500(char op, ulong a, ulong b, bool isDouble, out uint exc)
        {
            uint e = 0;
            ulong r = Compute(op, a, b, isDouble ? DoubleMantissaBits : SingleMantissaBits, ref e, true, bitsCountAtExponentZero: true);
            exc = e;
            return r;
        }

        /// <summary>
        /// Square root rounded once by 7.2.7; a negative nonzero operand gives 0 (the microcode's
        /// IVOZRO exit, which also raises the invalid operation trap).
        /// </summary>
        public static ulong Sqrt(ulong a, bool isDouble)
        {
            int mb = isDouble ? DoubleMantissaBits : SingleMantissaBits;
            Decode(a, mb, out bool neg, out BigInteger sig, out int scale);
            if (sig.IsZero || neg) return 0;
            int k = mb + 6;
            if (((scale - k) & 1) != 0) k++;
            BigInteger n = sig << k;
            BigInteger r = ISqrt(n);
            uint unused = 0;
            return Round(r, (scale - k) / 2, r * r != n, mb, ref unused, true);
        }

        private static BigInteger ISqrt(BigInteger n)
        {
            if (n.IsZero) return n;
            BigInteger x = BigInteger.One << (int)((n.GetBitLength() + 1) / 2);
            while (true)
            {
                BigInteger y = (x + n / x) >> 1;
                if (y >= x) return x;
                x = y;
            }
        }

        /// <summary>Round +-magnitude * 2**scale (an exact value) to the format.</summary>
        public static ulong FromExact(bool negative, BigInteger magnitude, int scale, bool isDouble)
        {
            uint unused = 0;
            return Round(negative ? -magnitude : magnitude, scale, false, isDouble ? DoubleMantissaBits : SingleMantissaBits, ref unused, true);
        }

        /// <summary>
        /// Round the exact value <paramref name="n"/> * 2**<paramref name="scale"/> to the format by
        /// 7.2.7, with the 6.5.1 out-of-range results: <see cref="ExcFo"/> and the largest value with
        /// the sign above the range, <see cref="ExcFu"/> and zero below it. 0 gives 0.
        /// </summary>
        public static ulong RoundExact(BigInteger n, int scale, bool isDouble, out uint exc)
        {
            uint e = 0;
            ulong r = Round(n, scale, false, isDouble ? DoubleMantissaBits : SingleMantissaBits, ref e, true);
            exc = e;
            return r;
        }

        /// <summary>
        /// The exact value of a float or double: (negative ? -1 : 1) * significand * 2**scale
        /// (7.2.5 / 7.2.6). Exponent field 0 gives significand 0 ("treated as exactly zero").
        /// </summary>
        public static void DecodeExact(ulong bits, bool isDouble, out bool negative, out BigInteger significand, out int scale)
            => Decode(bits, isDouble ? DoubleMantissaBits : SingleMantissaBits, out negative, out significand, out scale);

        /// <summary>
        /// Round a float or double to a whole number, for INTR (10.35) and WCONR, BYCONR, HCONR (15.3), "The result is rounded". A number exactly halfway goes away
        /// from zero: 0.5 gives 1, 2.5 gives 3, -2.5 gives -3.
        /// <para>
        /// The ND-500 adds one at the bit below the last one and cuts off (ND-500 binder with drawings, pages 121 and 137 to 141). The ND-5000 does the same in its
        /// microprogram: INTR adds the bit below the integer part (017363B, 017364B; D 017404B, 017405B), the conversions make the number with one bit too many and add that
        /// bit (026141B, 026164B, 026205B). The tables of Norsk Data's test program for both machines have 0.5 -> 1, -0.5 -> -1 and 12.5 -> 13 (N500-VERIFY, modules
        /// FLOAT-CONR and FLOAT-FUNC). Until 2027-01-02 the ND-5000 went to the even neighbour here.
        /// </para>
        /// <para>
        /// The rule of 7.2.7 for the last bit of a float is another one: L is the units bit, G the first bit after the binary point, St the OR of all
        /// bits below G; "if G=1 and (St=1 or L=1) then add one". That one goes to the even neighbour and is not used here. The format is sign and
        /// magnitude (7.2.5), so the rule here works on the magnitude and the sign is put back after.
        /// </para>
        /// </summary>
        /// <param name="bits">The F (low 32 bits) or D operand.</param>
        /// <param name="isDouble">True for D.</param>
        /// <param name="negative">The operand's sign bit (false for an operand of exponent field 0).</param>
        /// <returns>The rounded magnitude.</returns>
        public static BigInteger RoundToInteger(ulong bits, bool isDouble, out bool negative)
        {
            Decode(bits, isDouble ? DoubleMantissaBits : SingleMantissaBits, out negative, out BigInteger sig, out int scale);
            if (sig.IsZero)
            {
                negative = false;
                return BigInteger.Zero;
            }
            if (scale >= 0)
            {
                return sig << scale;
            }
            int drop = -scale;
            BigInteger kept = sig >> drop;
            bool g = !((sig >> (drop - 1)) & 1).IsZero;
            if (g)
            {
                kept += 1;
            }
            return kept;
        }

        /// <summary>
        /// The low 32 bits of the whole number in a float or double, for the conversions to BY, H and W (15.2, 15.3).
        /// </summary>
        /// <remarks>
        /// Both microprograms store the low part of the whole number, a negative one in two's complement, and set O when the number does not fit. ND-500: EX,CTI and
        /// EX,CTIR, then 002726B, 002732B, 002736B. ND-5000: FL_INT 023636B-023674B, DFL_INT 023675B-023736B, and CTBY, CTHW, CTW 027542B-027616B.
        /// <para>
        /// Two things in a D number on the ND-500 are not as the manual says (15.2, "truncation of the most significant bits" and "not rounded"), but are right after the
        /// microprogram and after Norsk Data's test program N500-VERIFY, modules FLOAT-CONV-F and FLOAT-CONR:
        ///  - From 2 to the power 63 on, the converter has no place left to move the number to and gives its low bits as they are: D WCONR of 5FDCE0E9A53831E4 is 3831E400, not 0.
        ///    The ND-5000 gives 0.
        ///  - BYCONV, HCONV and WCONV add 1 to the last bit of the 64-bit number first (002744B, 002746B, 002750B, with the carry at 002760B): D WCONV of that number is 3831E500, and
        ///    D HCONV of the last number below 32768 is 32768, with overflow.
        /// </para>
        /// </remarks>
        /// <param name="bits">
        /// The F (low 32 bits) or D operand.
        /// </param>
        /// <param name="isDouble">
        /// True for D.
        /// </param>
        /// <param name="rounded">
        /// True for the nearest whole number, as <see cref="RoundToInteger"/>; false for the one towards zero.
        /// </param>
        /// <param name="width">
        /// The number of bits of the target: 8, 16 or 32.
        /// </param>
        /// <param name="generation">
        /// The machine.
        /// </param>
        /// <param name="fits">
        /// False when the whole number is outside the range of the target.
        /// </param>
        /// <returns>
        /// The low 32 bits.
        /// </returns>
        public static uint ToInteger(ulong bits, bool isDouble, bool rounded, int width, Servicer.Nd500Generation generation, out bool fits)
        {
            ulong operand = isDouble ? bits : bits & 0xFFFFFFFF;
            if (isDouble && generation == Servicer.Nd500Generation.ND500)
            {
                if (!rounded)
                {
                    operand = unchecked(operand + 1);
                }

                // Exponent 319 puts the last of the 64 places at the units. A larger one moves nothing.
                if (((operand >> DoubleMantissaBits) & 0x1FF) > 319)
                {
                    uint low = (uint)(operand << 8);
                    fits = false;
                    return (operand >> 63) != 0 ? unchecked(0u - low) : low;
                }
            }

            BigInteger whole;
            bool negative;
            if (rounded)
            {
                whole = RoundToInteger(operand, isDouble, out negative);
            }
            else
            {
                DecodeExact(operand, isDouble, out negative, out BigInteger significand, out int scale);
                whole = scale >= 0 ? significand << scale : significand >> -scale;
            }
            if (negative)
            {
                whole = -whole;
            }

            BigInteger limit = BigInteger.One << (width - 1);
            fits = whole >= -limit && whole < limit;
            return (uint)(whole & uint.MaxValue);
        }

        /// <summary>
        /// Double to single with rounding: the FPU step EX,DTOFR "double to single convert with
        /// rounding" that the control store CONT-STORE-10611 runs for D FCONR (441B, 2767B) and at
        /// the end of F AXI (1603B) (Micro Program Guide ND-05.012.01).
        /// </summary>
        /// <remarks>
        /// <para>The ND-500 course NEC-01 page 69: "Rounding is performed in accordance with the
        /// IEEE proposed standard for Floating Point Arithmetic concerning addition, subtraction
        /// and conversion instructions." ND-05.009.4 7.2.7 gives the rule: L the last kept mantissa
        /// bit, G the next, St the OR of all below; "if G=1 and (St=1 or L=1) then add one".</para>
        /// <para>Both formats have the same sign and 9-bit exponent field (7.2.5/7.2.6), so the
        /// single keeps the top 22 of the double's 54 stored mantissa bits: L is bit 32 of the
        /// double, G bit 31, St bits 0-30. A carry out of the 22 bits steps the exponent; a carry
        /// out of exponent 511 is a floating overflow and gives the largest single with the sign
        /// (6.5.1) and <see cref="ExcFo"/>. Exponent field 0 is exactly zero (7.2.6) and gives 0.
        /// Nothing else can overflow or underflow, since the exponent fields are the same.</para>
        /// <para>Worked on the bit fields with integers only: a host double holds 53 bits of the
        /// 55, and a host float rounds at the 24th significant bit where the ND-500 keeps 23.</para>
        /// </remarks>
        /// <param name="d">The ND-500 double bits.</param>
        /// <param name="exc"><see cref="ExcFo"/> when the rounding carried out of the format, else 0.</param>
        /// <returns>The ND-500 single bits.</returns>
        public static uint DoubleToSingleRounded(ulong d, out uint exc)
        {
            exc = 0;
            uint exponent = (uint)((d >> 54) & 0x1FF);
            if (exponent == 0)
            {
                return 0;   // 7.2.6: exponent 0 is exactly zero, whatever sign and mantissa hold
            }

            bool negative = (d >> 63) != 0;
            ulong mantissa = d & ((1ul << 54) - 1);
            uint kept = (uint)(mantissa >> 32);                 // top 22 of the 54 mantissa bits
            bool l = (kept & 1u) != 0;                          // last kept bit
            bool g = ((mantissa >> 31) & 1ul) != 0;             // the bit after it
            bool st = (mantissa & 0x7FFFFFFFul) != 0;           // OR of all bits below G
            if (g && (st || l))
            {
                kept++;
                if (kept == (1u << 22))
                {
                    // The mantissa carried out: 0.111..1 + 2**-23 = 1.0 = 0.5 * 2**1.
                    kept = 0;
                    exponent++;
                    if (exponent > 511)
                    {
                        exc = ExcFo;
                        return (uint)Largest(negative, false);
                    }
                }
            }

            return ((negative ? 1u : 0u) << 31) | (exponent << 22) | kept;
        }

        /// <summary>
        /// True for a number with exponent 0 and other bits set, which the ND-500 takes for too small and not for zero; see <see cref="AdderOfTheNd500"/>. The sign does not count.
        /// </summary>
        /// <param name="bits">
        /// The number.
        /// </param>
        /// <param name="isDouble">
        /// True for D.
        /// </param>
        /// <returns>
        /// True when the exponent is 0 and the mantissa is not.
        /// </returns>
        public static bool HasBitsAtExponentZero(ulong bits, bool isDouble)
        {
            int mb = isDouble ? DoubleMantissaBits : SingleMantissaBits;
            return ((bits >> mb) & 0x1FF) == 0 && (bits & ((1ul << mb) - 1)) != 0;
        }

        /// <summary>
        /// Single to double, exact: the same sign and exponent field, and 32 more zero bits of
        /// mantissa (7.2.5/7.2.6). Exponent field 0 gives 0.
        /// </summary>
        /// <param name="f">The ND-500 single bits.</param>
        /// <returns>The ND-500 double bits.</returns>
        public static ulong SingleToDouble(uint f)
        {
            if (((f >> 22) & 0x1FFu) == 0)
            {
                return 0;
            }

            return (ulong)f << 32;
        }

        /// <summary>
        /// Split raw bits into value = (negative ? -1 : 1) * significand * 2**scale.
        /// A zero exponent field gives significand 0.
        /// </summary>
        private static void Decode(ulong bits, int mb, out bool negative, out BigInteger significand, out int scale, bool bitsCountAtExponentZero = false)
        {
            negative = ((bits >> (mb + 9)) & 1) != 0;
            int exponent = (int)((bits >> mb) & 0x1FF);
            ulong mantissa = bits & ((1ul << mb) - 1);
            if (exponent == 0)
            {
                significand = bitsCountAtExponentZero ? new BigInteger(mantissa) : BigInteger.Zero;
                scale = significand.IsZero ? 0 : -256 - (mb + 1);
                return;
            }
            significand = new BigInteger((1ul << mb) | mantissa);
            scale = exponent - 256 - (mb + 1);
        }

        private static ulong Compute(char op, ulong a, ulong b, int mb)
        {
            uint unused = 0;
            return Compute(op, a, b, mb, ref unused, false);
        }

        private static ulong Compute(char op, ulong a, ulong b, int mb, ref uint exc, bool saturate, bool bitsCountAtExponentZero = false)
        {
            Decode(a, mb, out bool na, out BigInteger sa, out int xa, bitsCountAtExponentZero);
            Decode(b, mb, out bool nb, out BigInteger sb, out int xb, bitsCountAtExponentZero);
            if (op == '-')
            {
                nb = !nb;
                op = '+';
            }

            BigInteger n;
            int x;
            bool sticky = false;
            switch (op)
            {
                case '+':
                {
                    if (sa.IsZero) { sa = sb; na = nb; xa = xb; sb = BigInteger.Zero; }
                    if (sb.IsZero) { n = na ? -sa : sa; x = xa; break; }
                    x = Math.Min(xa, xb);
                    BigInteger va = sa << (xa - x);
                    BigInteger vb = sb << (xb - x);
                    n = (na ? -va : va) + (nb ? -vb : vb);
                    break;
                }
                case '*':
                    n = sa * sb;
                    if (na != nb) n = -n;
                    x = xa + xb;
                    break;
                case '/':
                {
                    if (sb.IsZero) throw new DivideByZeroException("ND500ExactFloat: divisor is zero");
                    int k = 2 * (mb + 3);
                    n = BigInteger.DivRem(sa << k, sb, out BigInteger remainder);
                    sticky = !remainder.IsZero;
                    if (na != nb) n = -n;
                    x = xa - xb - k;
                    break;
                }
                default:
                    throw new ArgumentException($"ND500ExactFloat: unknown operation '{op}'");
            }
            return Round(n, x, sticky, mb, ref exc, saturate);
        }

        /// <summary>Round value = n * 2**x (plus a sticky remainder) to the ND-500 format.</summary>
        private static ulong Round(BigInteger n, int x, bool sticky, int mb, ref uint exc, bool saturate)
        {
            if (n.IsZero) return 0;
            bool negative = n.Sign < 0;
            BigInteger magnitude = BigInteger.Abs(n);

            int keep = mb + 1;
            int length = (int)magnitude.GetBitLength();
            int shift = length - keep;
            BigInteger q;
            bool g = false;
            bool st = sticky;
            if (shift > 0)
            {
                q = magnitude >> shift;
                g = !((magnitude >> (shift - 1)) & 1).IsZero;
                st |= !(magnitude & ((BigInteger.One << (shift - 1)) - 1)).IsZero;
            }
            else
            {
                q = magnitude << -shift;
            }
            if (g && (st || !(q & 1).IsZero))
            {
                q += 1;
                if (q.GetBitLength() > keep)
                {
                    q >>= 1;
                    shift++;
                }
            }

            int exponent = x + shift + keep + 256;
            ulong signBit = (negative ? 1ul : 0ul) << (mb + 9);
            if (saturate && exponent > 511)
            {
                exc |= ExcFo;
                return Largest(negative, mb == DoubleMantissaBits);
            }
            if (saturate && exponent < 1)
            {
                exc |= ExcFu;
                return signBit;
            }
            if (exponent < 1 || exponent > 511)
            {
                throw new OverflowException($"ND500ExactFloat: exponent field {exponent} is out of range");
            }
            ulong mantissa = (ulong)(q - (BigInteger.One << mb));
            ulong sign = negative ? 1ul : 0ul;
            return (sign << (mb + 9)) | ((ulong)exponent << mb) | mantissa;
        }
    }
}
