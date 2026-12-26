//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Numerics;
using NUnit.Framework;

namespace RetroCore.CPU.S370.Tests
{
    /// <summary>
    /// <see cref="S370BinaryFloat"/> against a first-principles oracle built here: the exact
    /// result of each operation as a rational number (BigInteger numerator and denominator
    /// times a power of two), rounded by the rules of SA22-7832-13 "IEEE Rounding" (page 9-13)
    /// and figure 19-9 written out again in a different way (scale the value to its quantum,
    /// take the integer part and the remainder, choose a candidate). No host floating point is
    /// used anywhere, so the extended format is checked the same way as short and long.
    /// Operands are random bit patterns from a fixed seed, weighted toward the ends of the
    /// exponent range so that overflow, tiny results and subnormal operands come up often.
    /// All IEEE masks are zero here (non-trap results and flags); the trap actions are checked
    /// by hand in <see cref="S370BinaryFloatTests"/>.
    /// </summary>
    [TestFixture]
    public class S370BinaryFloatOracleTests
    {
        /// <summary>Cases per operation, format and rounding mode.</summary>
        private const int Cases = 250;

        /// <summary>The five FPC rounding modes (BRM 0, 1, 2, 3, 7).</summary>
        private static readonly uint[] FpcModes = { 0, 1, 2, 3, 7 };

        /// <summary>The three formats.</summary>
        private static readonly S370BfpFormat[] Formats = { S370BfpFormat.Short, S370BfpFormat.Long, S370BfpFormat.Extended };

        [Test]
        public void Add_and_subtract_match_the_exact_oracle_in_every_format_and_mode() => RunBinary(Op.Add);

        [Test]
        public void Multiply_matches_the_exact_oracle_in_every_format_and_mode() => RunBinary(Op.Multiply);

        [Test]
        public void Divide_matches_the_exact_oracle_in_every_format_and_mode() => RunBinary(Op.Divide);

        [Test]
        public void Square_root_matches_the_exact_oracle_in_every_format_and_mode() => RunBinary(Op.SquareRoot);

        [Test]
        public void Multiply_and_add_matches_the_exact_oracle_short_and_long() => RunBinary(Op.MultiplyAdd);

        [Test]
        public void Load_rounded_matches_the_exact_oracle_in_all_six_methods()
        {
            Random rnd = new Random(1234);
            S370BfpRounding[] methods =
            {
                S370BfpRounding.NearestEven, S370BfpRounding.TowardZero, S370BfpRounding.TowardPlus,
                S370BfpRounding.TowardMinus, S370BfpRounding.NearestAway, S370BfpRounding.PrepareShorter,
            };
            (S370BfpFormat From, S370BfpFormat To)[] pairs =
            {
                (S370BfpFormat.Long, S370BfpFormat.Short), (S370BfpFormat.Extended, S370BfpFormat.Long), (S370BfpFormat.Extended, S370BfpFormat.Short),
            };
            for (int pi = 0; pi < pairs.Length; pi++)
            {
                for (int mi = 0; mi < methods.Length; mi++)
                {
                    for (int n = 0; n < Cases; n++)
                    {
                        UInt128 a = RandomNear(rnd, pairs[pi].From, pairs[pi].To);
                        S370BfpStatus st = default;
                        UInt128 got = S370BinaryFloat.Round(a, pairs[pi].From, pairs[pi].To, methods[mi], false, 0, ref st);
                        Exact ea = ExactOf(a, pairs[pi].From);
                        Expected exp = OracleRound(ea.Negative, ea.Num, BigInteger.One, ea.E2, pairs[pi].To, methods[mi]);
                        string what = $"LOAD ROUNDED {pairs[pi].From}->{pairs[pi].To} {methods[mi]} a={Hex(a, pairs[pi].From)}";
                        Assert.That(Hex(got, pairs[pi].To), Is.EqualTo(Hex(exp.Bits, pairs[pi].To)), what);
                        Assert.That(st.Flags, Is.EqualTo(exp.Flags), what + " flags");
                    }
                }
            }
        }

        [Test]
        public void Convert_from_fixed_matches_the_exact_oracle()
        {
            Random rnd = new Random(99);
            S370BfpRounding[] methods =
            {
                S370BfpRounding.NearestEven, S370BfpRounding.TowardZero, S370BfpRounding.TowardPlus,
                S370BfpRounding.TowardMinus, S370BfpRounding.NearestAway, S370BfpRounding.PrepareShorter,
            };
            for (int mi = 0; mi < methods.Length; mi++)
            {
                for (int n = 0; n < Cases; n++)
                {
                    int bits = 1 + rnd.Next(32);
                    long v = (long)((ulong)rnd.NextInt64() >> (64 - bits));
                    bool negative = rnd.Next(2) == 0;
                    if (v == 0) continue;
                    S370BfpStatus st = default;
                    UInt128 got = S370BinaryFloat.FromInteger((ulong)v, negative, S370BfpFormat.Short, methods[mi], false, 0, ref st);
                    Expected exp = OracleRound(negative, v, BigInteger.One, 0, S370BfpFormat.Short, methods[mi]);
                    Assert.That(Hex(got, S370BfpFormat.Short), Is.EqualTo(Hex(exp.Bits, S370BfpFormat.Short)), $"{methods[mi]} {(negative ? "-" : "")}{v}");
                    Assert.That(st.Flags, Is.EqualTo(exp.Flags));
                }
            }
        }

        // ================================================================== driver

        /// <summary>The operations the oracle checks.</summary>
        private enum Op
        {
            Add,
            Multiply,
            Divide,
            SquareRoot,
            MultiplyAdd,
        }

        /// <summary>Run one operation over every format and FPC rounding mode.</summary>
        /// <param name="op">The operation.</param>
        private static void RunBinary(Op op)
        {
            Random rnd = new Random(20261202 + (int)op);
            for (int fi = 0; fi < Formats.Length; fi++)
            {
                S370BfpFormat f = Formats[fi];
                if (op == Op.MultiplyAdd && f == S370BfpFormat.Extended) continue;
                for (int mi = 0; mi < FpcModes.Length; mi++)
                {
                    uint fpc = FpcModes[mi];
                    S370BfpRounding mode = S370BinaryFloat.FpcRounding(fpc);
                    for (int n = 0; n < Cases; n++)
                    {
                        UInt128 a = RandomFinite(rnd, f);
                        UInt128 b = RandomFinite(rnd, f);
                        UInt128 c = RandomFinite(rnd, f);
                        if (op == Op.Add && rnd.Next(8) == 0) b = a ^ S370BinaryFloat.SignBit(f); // exact zero difference
                        if (op == Op.Add && rnd.Next(4) == 0) b = Near(rnd, a, f);                 // heavy cancellation
                        if (op == Op.SquareRoot) a &= ~S370BinaryFloat.SignBit(f);
                        Check(op, f, mode, fpc, a, b, c);
                    }
                }
            }
        }

        /// <summary>Compare one case with the oracle.</summary>
        /// <param name="op">Operation.</param>
        /// <param name="f">Format.</param>
        /// <param name="mode">Rounding method.</param>
        /// <param name="fpc">FPC value (mode only, masks zero).</param>
        /// <param name="a">First operand.</param>
        /// <param name="b">Second operand.</param>
        /// <param name="c">Addend (multiply and add).</param>
        private static void Check(Op op, S370BfpFormat f, S370BfpRounding mode, uint fpc, UInt128 a, UInt128 b, UInt128 c)
        {
            S370BfpStatus st = default;
            UInt128 got;
            Exact ea = ExactOf(a, f), eb = ExactOf(b, f), ec = ExactOf(c, f);
            Expected exp;
            switch (op)
            {
                case Op.Add:
                    got = S370BinaryFloat.Add(a, b, f, false, fpc, ref st);
                    exp = OracleSum(ea, eb, f, mode);
                    break;
                case Op.Multiply:
                    got = S370BinaryFloat.Multiply(a, b, f, f, fpc, ref st);
                    exp = OracleRound(ea.Negative != eb.Negative, ea.Num * eb.Num, BigInteger.One, ea.E2 + eb.E2, f, mode);
                    break;
                case Op.Divide:
                    got = S370BinaryFloat.Divide(a, b, f, fpc, ref st);
                    exp = OracleRound(ea.Negative != eb.Negative, ea.Num, eb.Num, ea.E2 - eb.E2, f, mode);
                    break;
                case Op.SquareRoot:
                    got = S370BinaryFloat.SquareRoot(a, f, fpc, ref st);
                    exp = OracleSquareRoot(ea, f, mode);
                    break;
                default:
                    got = S370BinaryFloat.MultiplyAdd(c, a, b, f, false, fpc, ref st);
                    Exact p = new Exact { Negative = ea.Negative != eb.Negative, Num = ea.Num * eb.Num, E2 = ea.E2 + eb.E2 };
                    exp = OracleSum(p, ec, f, mode);
                    break;
            }

            string what = $"{op} {f} {mode} a={Hex(a, f)} b={Hex(b, f)} c={Hex(c, f)}";
            Assert.That(Hex(got, f), Is.EqualTo(Hex(exp.Bits, f)), what);
            Assert.That(st.Flags, Is.EqualTo(exp.Flags), what + " flags");
            Assert.That(st.Dxc, Is.EqualTo(0), what + " no trap with the masks zero");
        }

        // ================================================================== the oracle

        /// <summary>An exact finite value: (-1)^Negative x Num x 2^E2.</summary>
        private struct Exact
        {
            public bool Negative;
            public BigInteger Num;
            public int E2;
        }

        /// <summary>The oracle's answer.</summary>
        private struct Expected
        {
            public UInt128 Bits;
            public byte Flags;
        }

        /// <summary>Format constants, written out from figure 19-5.</summary>
        /// <param name="f">Format.</param>
        /// <param name="fb">Fraction bits.</param>
        /// <param name="ebits">Exponent bits.</param>
        /// <param name="bias">Bias (= Emax).</param>
        private static void Constants(S370BfpFormat f, out int fb, out int ebits, out int bias)
        {
            if (f == S370BfpFormat.Short) { fb = 23; ebits = 8; bias = 127; }
            else if (f == S370BfpFormat.Long) { fb = 52; ebits = 11; bias = 1023; }
            else { fb = 112; ebits = 15; bias = 16383; }
        }

        /// <summary>Decode finite bits straight from figure 19-6 (normal 2^(e-bias) x 1.f, subnormal 2^Emin x 0.f).</summary>
        /// <param name="raw">Bits.</param>
        /// <param name="f">Format.</param>
        /// <returns>The exact value.</returns>
        private static Exact ExactOf(UInt128 raw, S370BfpFormat f)
        {
            Constants(f, out int fb, out int ebits, out int bias);
            int width = 1 + ebits + fb;
            BigInteger bits = (BigInteger)raw;
            BigInteger frac = bits & ((BigInteger.One << fb) - 1);
            int e = (int)((bits >> fb) & ((BigInteger.One << ebits) - 1));
            Exact x = new Exact { Negative = !(bits >> (width - 1)).IsZero };
            if (e == 0)
            {
                x.Num = frac;
                x.E2 = 1 - bias - fb;
            }
            else
            {
                x.Num = frac + (BigInteger.One << fb);
                x.E2 = e - bias - fb;
            }

            return x;
        }

        /// <summary>The exact sum of two values, then rounded; an exact zero sum is +0 (-0 toward minus), or the common zero.</summary>
        /// <param name="a">First.</param>
        /// <param name="b">Second.</param>
        /// <param name="f">Format.</param>
        /// <param name="mode">Method.</param>
        /// <returns>Expected result.</returns>
        private static Expected OracleSum(Exact a, Exact b, S370BfpFormat f, S370BfpRounding mode)
        {
            int m = Math.Min(a.E2, b.E2);
            BigInteger sa = (a.Negative ? -a.Num : a.Num) << (a.E2 - m);
            BigInteger sb = (b.Negative ? -b.Num : b.Num) << (b.E2 - m);
            BigInteger sum = sa + sb;
            if (sum.IsZero)
            {
                bool bothZeroSameSign = a.Num.IsZero && b.Num.IsZero && a.Negative == b.Negative;
                bool neg = bothZeroSameSign ? a.Negative : mode == S370BfpRounding.TowardMinus;
                return new Expected { Bits = neg ? SignOf(f) : UInt128.Zero };
            }

            return OracleRound(sum.Sign < 0, BigInteger.Abs(sum), BigInteger.One, m, f, mode);
        }

        /// <summary>The square root: integer root of the value scaled to the result's quantum.</summary>
        /// <param name="a">Operand (not negative).</param>
        /// <param name="f">Format.</param>
        /// <param name="mode">Method.</param>
        /// <returns>Expected result.</returns>
        private static Expected OracleSquareRoot(Exact a, S370BfpFormat f, S370BfpRounding mode)
        {
            Constants(f, out int fb, out _, out int bias);
            if (a.Num.IsZero) return new Expected { Bits = UInt128.Zero };

            // floor(log2 a) and of its root.
            int ea = (int)a.Num.GetBitLength() - 1 + a.E2;
            int er = ea >= 0 ? ea / 2 : -((-ea + 1) / 2);
            int q = Math.Max(er, 1 - bias) - fb;
            int shift = a.E2 - 2 * q;
            Assert.That(shift, Is.GreaterThanOrEqualTo(0), "oracle: radicand must be an integer at this quantum");
            BigInteger n = a.Num << shift;
            BigInteger root = ISqrt(n);
            BigInteger rem = n - root * root;
            bool inexact = !rem.IsZero;

            // (root + 1/2)^2 = root^2 + root + 1/4: the remainder is above half when rem > root.
            bool above = rem > root;
            BigInteger r = Choose(root, inexact, above, false, false, mode);
            return Pack(false, r, q, f, inexact, false, mode);
        }

        /// <summary>
        /// Round num/den x 2^e2 (positive) into the format: quantum q = max(E, Emin) - fb, the
        /// integer part at that quantum, the remainder decides the candidate.
        /// </summary>
        /// <param name="negative">Sign.</param>
        /// <param name="num">Numerator.</param>
        /// <param name="den">Denominator.</param>
        /// <param name="e2">Power of two.</param>
        /// <param name="f">Format.</param>
        /// <param name="mode">Method.</param>
        /// <returns>Expected result.</returns>
        private static Expected OracleRound(bool negative, BigInteger num, BigInteger den, int e2, S370BfpFormat f, S370BfpRounding mode)
        {
            Constants(f, out int fb, out _, out int bias);
            int emin = 1 - bias;

            // E = floor(log2 value).
            int e = (int)num.GetBitLength() - (int)den.GetBitLength() + e2;
            if (CompareToPower(num, den, e2, e) < 0) e--;
            bool tiny = e < emin;
            int q = Math.Max(e, emin) - fb;
            BigInteger nn = e2 >= q ? num << (e2 - q) : num;
            BigInteger dd = e2 >= q ? den : den << (q - e2);
            BigInteger ip = BigInteger.DivRem(nn, dd, out BigInteger rem);
            bool inexact = !rem.IsZero;
            BigInteger twice = rem * 2;
            BigInteger r = Choose(ip, inexact, twice > dd, twice == dd, negative, mode);
            return Pack(negative, r, q, f, inexact, tiny, mode);
        }

        /// <summary>Choose TZ (the integer part) or AZ (one more) by the method (page 9-14).</summary>
        /// <param name="tz">Candidate toward zero.</param>
        /// <param name="inexact">The value is between the candidates.</param>
        /// <param name="aboveHalf">Nearer to AZ.</param>
        /// <param name="tie">Exactly halfway.</param>
        /// <param name="negative">Sign.</param>
        /// <param name="mode">Method.</param>
        /// <returns>The chosen integer.</returns>
        private static BigInteger Choose(BigInteger tz, bool inexact, bool aboveHalf, bool tie, bool negative, S370BfpRounding mode)
        {
            if (!inexact) return tz;
            bool tzEven = tz.IsEven;
            bool az;
            switch (mode)
            {
                case S370BfpRounding.NearestEven: az = aboveHalf || (tie && !tzEven); break;
                case S370BfpRounding.NearestAway: az = aboveHalf || tie; break;
                case S370BfpRounding.TowardPlus: az = !negative; break;
                case S370BfpRounding.TowardMinus: az = negative; break;
                case S370BfpRounding.PrepareShorter: az = tzEven; break; // the odd voting digit wins
                default: az = false; break;
            }

            return az ? tz + 1 : tz;
        }

        /// <summary>Encode r x 2^q with the overflow rules and the flags of figure 19-9 (masks zero).</summary>
        /// <param name="negative">Sign.</param>
        /// <param name="r">Rounded integer at quantum q.</param>
        /// <param name="q">Quantum exponent.</param>
        /// <param name="f">Format.</param>
        /// <param name="inexact">Rounding dropped something.</param>
        /// <param name="tiny">The exact value was below Nmin.</param>
        /// <param name="mode">Method.</param>
        /// <returns>Expected bits and flags.</returns>
        private static Expected Pack(bool negative, BigInteger r, int q, S370BfpFormat f, bool inexact, bool tiny, S370BfpRounding mode)
        {
            Constants(f, out int fb, out int ebits, out int bias);
            UInt128 sign = negative ? SignOf(f) : UInt128.Zero;
            BigInteger unit = BigInteger.One << fb;
            if (r == unit * 2)
            {
                r = unit;
                q++;
            }

            // Largest exponent of the rightmost bit: Emax - fb with r < 2^(fb+1).
            if (q > bias - fb)
            {
                bool inf = mode == S370BfpRounding.NearestEven || mode == S370BfpRounding.NearestAway
                    || (mode == S370BfpRounding.TowardPlus && !negative) || (mode == S370BfpRounding.TowardMinus && negative);
                UInt128 infBits = sign | ((((UInt128)1 << ebits) - 1) << fb);
                return new Expected { Bits = inf ? infBits : infBits - 1, Flags = 0x20 | 0x08 };
            }

            UInt128 bits;
            if (r >= unit)
            {
                int biased = q + fb + bias;
                bits = sign | ((UInt128)biased << fb) | (UInt128)(r - unit);
            }
            else
            {
                bits = sign | (UInt128)r;
            }

            byte flags = 0;
            if (tiny && inexact) flags |= 0x10;
            if (inexact) flags |= 0x08;
            return new Expected { Bits = bits, Flags = flags };
        }

        /// <summary>Compare num/den x 2^e2 with 2^k.</summary>
        /// <param name="num">Numerator.</param>
        /// <param name="den">Denominator.</param>
        /// <param name="e2">Power of two of the value.</param>
        /// <param name="k">The power to compare with.</param>
        /// <returns>Sign of value - 2^k.</returns>
        private static int CompareToPower(BigInteger num, BigInteger den, int e2, int k)
        {
            BigInteger l = e2 >= k ? num << (e2 - k) : num;
            BigInteger r = e2 >= k ? den : den << (k - e2);
            return l.CompareTo(r);
        }

        /// <summary>Integer square root by Newton steps.</summary>
        /// <param name="n">Not negative.</param>
        /// <returns>floor(sqrt(n)).</returns>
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

        // ================================================================== operands

        /// <summary>The sign bit of a format.</summary>
        /// <param name="f">Format.</param>
        /// <returns>The bit.</returns>
        private static UInt128 SignOf(S370BfpFormat f)
        {
            Constants(f, out int fb, out int ebits, out _);
            return UInt128.One << (fb + ebits);
        }

        /// <summary>A random finite number, often near the ends of the exponent range.</summary>
        /// <param name="rnd">Random source.</param>
        /// <param name="f">Format.</param>
        /// <returns>The bits.</returns>
        private static UInt128 RandomFinite(Random rnd, S370BfpFormat f)
        {
            Constants(f, out int fb, out int ebits, out int bias);
            int maxBiased = (1 << ebits) - 2;
            int e;
            int pick = rnd.Next(10);
            if (pick == 0) e = 0;                                     // subnormal
            else if (pick == 1) e = 1 + rnd.Next(fb + 2);             // just above Nmin
            else if (pick == 2) e = maxBiased - rnd.Next(fb + 2);     // near Nmax
            else if (pick < 6) e = bias - 40 + rnd.Next(80);          // middle
            else e = 1 + rnd.Next(maxBiased);
            UInt128 frac = ((UInt128)(ulong)rnd.NextInt64() << 64) | (ulong)rnd.NextInt64();
            if (rnd.Next(6) == 0) frac &= ~(UInt128)0 << (fb - rnd.Next(4)); // short fractions: exact cases, ties
            frac &= (UInt128.One << fb) - 1;
            if (e == 0 && frac == 0) frac = 1;
            UInt128 sign = rnd.Next(2) == 0 ? UInt128.Zero : SignOf(f);
            return sign | ((UInt128)(uint)e << fb) | frac;
        }

        /// <summary>A value close to <paramref name="a"/> with the opposite sign (cancellation).</summary>
        /// <param name="rnd">Random source.</param>
        /// <param name="a">Operand.</param>
        /// <param name="f">Format.</param>
        /// <returns>The bits.</returns>
        private static UInt128 Near(Random rnd, UInt128 a, S370BfpFormat f)
        {
            UInt128 b = (a ^ SignOf(f)) + (UInt128)(uint)rnd.Next(5) - 2;
            Constants(f, out int fb, out int ebits, out _);
            UInt128 expMask = (((UInt128)1 << ebits) - 1) << fb;
            if ((b & expMask) == expMask) return a ^ SignOf(f);
            return b;
        }

        /// <summary>A wider operand whose value lands near the target's range edges and ties.</summary>
        /// <param name="rnd">Random source.</param>
        /// <param name="from">Source format.</param>
        /// <param name="to">Target format.</param>
        /// <returns>The bits.</returns>
        private static UInt128 RandomNear(Random rnd, S370BfpFormat from, S370BfpFormat to)
        {
            Constants(from, out int fb, out _, out int bias);
            Constants(to, out int tfb, out _, out int tbias);
            int lo = bias - tbias - tfb - 4;
            int hi = bias + tbias + 3;
            int e = rnd.Next(3) == 0 ? lo + rnd.Next(hi - lo) : bias - 30 + rnd.Next(60);
            UInt128 frac = ((UInt128)(ulong)rnd.NextInt64() << 64) | (ulong)rnd.NextInt64();
            frac &= (UInt128.One << fb) - 1;
            if (rnd.Next(3) == 0)
            {
                // Keep only the target's bits plus one (a tie) or plus a few.
                int keep = tfb + 1 + rnd.Next(3);
                frac &= ~((UInt128.One << (fb - keep)) - 1);
            }

            UInt128 sign = rnd.Next(2) == 0 ? UInt128.Zero : SignOf(from);
            return sign | ((UInt128)(uint)e << fb) | frac;
        }

        /// <summary>Hex text of the bits in the format's width.</summary>
        /// <param name="v">Bits.</param>
        /// <param name="f">Format.</param>
        /// <returns>Text.</returns>
        private static string Hex(UInt128 v, S370BfpFormat f)
        {
            int digits = f == S370BfpFormat.Short ? 8 : f == S370BfpFormat.Long ? 16 : 32;
            return v.ToString("X" + digits);
        }
    }
}
