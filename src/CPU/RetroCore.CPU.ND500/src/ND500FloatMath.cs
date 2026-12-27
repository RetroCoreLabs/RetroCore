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
    /// The ND-500 mathematical functions, single and double: SIN COS TAN ASIN ACOS ATAN ATAN2 EXP
    /// ALOG ALOG2 ALOG10. Each result is the true value of the function rounded once to the format
    /// by the 7.2.7 rule.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Source: ND-05.009.4 chapter 12 names each function ("the trigonometric sine", "the natural
    /// logarithm", ...) and gives no algorithm and no rounding rule for it. Owner decision
    /// 2026-11-24: the result is the true value rounded by 7.2.7 ("if G=1 and (St=1 or L=1) then
    /// add one to the least significant bit of mantissa"), for F (23 significant bits) and D (55).
    /// Before that decision this file followed the ND-5000 B30 microcode polynomials, which are
    /// one last bit off the true value in some cases (docs/CORPUS-FAILURES.md R4, sixth pass).
    /// </para>
    /// <para>
    /// Precision: no host float or double is used anywhere. Every value is a fixed-point
    /// <see cref="BigInteger"/> with P bits after the binary point, carried together with a bound
    /// on its error in units of 2**-P. The bound is worked out at every step (add: the sum of the
    /// two bounds; multiply and divide: the first-order terms plus the cut-off; a series: the slope
    /// of the function times the argument's error plus the cut-off of every term). The result is
    /// accepted only when the low end (value - bound) and the high end (value + bound) round to the
    /// same ND-500 word: rounding is monotone, so the true value, which lies between them, rounds
    /// to that word too. If they differ, the whole computation runs again with P doubled (128,
    /// 256, ... 4096). This gives the correctly rounded value for every operand, F and D alike,
    /// without trusting any single fixed precision. A function value that is exactly zero (for
    /// example ASIN 0, ALOG 1) can never be bracketed away from zero, so those values are given
    /// directly from the identity (asin 0 = 0, acos 1 = 0, atan2(0, x>0) = 0, log 1 = 0, sin 0 =
    /// tan 0 = 0); they are mathematical facts about the function, not chosen inputs.
    /// </para>
    /// <para>
    /// Kept from the earlier code, unchanged: the operand checks and the values the manual gives for
    /// an invalid operand (SIN/COS/TAN above the argument limit, ASIN/ACOS outside -1..+1, ATAN2 of
    /// 0, 0, EXP above the limit, ALOG of zero or a negative number). The same algorithm is in
    /// nd500x src/cpu/float_math.c.
    /// </para>
    /// <para>
    /// Each function takes and returns raw bits (an F value in the low 32 bits) and sets
    /// <c>ivo</c> when the invalid operation trap condition arises.
    /// </para>
    /// </remarks>
    public static class ND500FloatMath
    {
        private const ulong Sign = 0x8000000000000000ul, Mag = 0x7FFFFFFFFFFFFFFFul;

        // Argument limits in the register pair layout (high word first; an F value is the high word).
        private const ulong TrigLimit = 0x4440000000000000ul;                        // 65536: SIN/COS/TAN above it give IVO and 0
        private static readonly ulong[] ExpLimit = { 0x4218605300000000ul, 0x42186052EF911CF3ul };   // about 176.75 = 255 ln 2 (12.12)

        private const int FirstPrecision = 128, LastPrecision = 4096;

        /// <summary>A fixed-point value V * 2**-P with |true - V| &lt;= E (units of 2**-P).</summary>
        private readonly struct Fx
        {
            public readonly BigInteger V, E;
            public Fx(BigInteger v, BigInteger e) { V = v; E = e; }
        }

        /// <summary>Thrown inside one attempt when the precision P is too small; the caller doubles P.</summary>
        private sealed class NeedMorePrecision : Exception { }

        /// <summary>x / 2**p cut toward zero, so a series term of either sign reaches 0 (an arithmetic shift of a negative value stops at -1).</summary>
        private static BigInteger Shr(BigInteger x, int p) => x.Sign >= 0 ? x >> p : -((-x) >> p);

        private static Fx Add(Fx a, Fx b) => new Fx(a.V + b.V, a.E + b.E);
        private static Fx Sub(Fx a, Fx b) => new Fx(a.V - b.V, a.E + b.E);
        private static Fx Neg(Fx a) => new Fx(-a.V, a.E);

        /// <summary>a * b: |a| eb + |b| ea + ea eb, plus 1 for the cut-off (floor).</summary>
        private static Fx Mul(Fx a, Fx b, int p)
        {
            BigInteger v = (a.V * b.V) >> p;
            BigInteger e = ((BigInteger.Abs(a.V) * b.E + BigInteger.Abs(b.V) * a.E + a.E * b.E) >> p) + 2;
            return new Fx(v, e);
        }

        /// <summary>a * k for a whole number k, exact apart from the error, which grows by |k|.</summary>
        private static Fx MulInt(Fx a, BigInteger k) => new Fx(a.V * k, a.E * BigInteger.Abs(k));

        /// <summary>a / b: the error of a quotient is (ea + |q| eb) / (|b| - eb), plus 2 for the cut-off.</summary>
        private static Fx Div(Fx a, Fx b, int p)
        {
            BigInteger bl = BigInteger.Abs(b.V) - b.E;
            if (bl.Sign <= 0) throw new NeedMorePrecision();
            BigInteger q = (a.V << p) / b.V;
            BigInteger e = ((a.E << p) + BigInteger.Abs(q) * b.E) / bl + 2;
            return new Fx(q, e);
        }

        /// <summary>
        /// Square root of a value that is &gt;= 0: |sqrt(a) - sqrt(b)| &lt;= |a - b| / sqrt(a - ea), and
        /// also &lt;= sqrt|a - b|; the smaller bound is used.
        /// </summary>
        private static Fx Sqrt(Fx a, int p)
        {
            BigInteger va = a.V.Sign < 0 ? BigInteger.Zero : a.V;
            BigInteger v = ISqrt(va << p);
            BigInteger e = ISqrt(a.E << p) + 2;
            BigInteger low = va - a.E;
            if (low.Sign > 0)
            {
                BigInteger e2 = (a.E << p) / ISqrt(low << p) + 2;
                if (e2 < e) e = e2;
            }
            return new Fx(v, e);
        }

        private static BigInteger ISqrt(BigInteger n)
        {
            if (n.Sign <= 0) return BigInteger.Zero;
            BigInteger x = BigInteger.One << (int)((n.GetBitLength() + 1) / 2);
            while (true)
            {
                BigInteger y = (x + n / x) >> 1;
                if (y >= x) return x;
                x = y;
            }
        }

        /// <summary>An exact operand significand * 2**scale as a fixed-point value (cut-off error 1).</summary>
        private static Fx Exact(bool negative, BigInteger sig, int scale, int p)
        {
            int sh = scale + p;
            BigInteger v = sh >= 0 ? sig << sh : sig >> -sh;
            if (negative) v = -v;
            return new Fx(v, sh >= 0 ? BigInteger.Zero : BigInteger.One);
        }

        /// <summary>The exact quotient (sa * 2**xa) / (sb * 2**xb) of two positive values (error 1).</summary>
        private static Fx Ratio(BigInteger sa, int xa, BigInteger sb, int xb, int p)
        {
            int sh = xa - xb + p;
            BigInteger q = sh >= 0 ? (sa << sh) / sb : sa / (sb << -sh);
            return new Fx(q, BigInteger.One);
        }

        private static Fx OneFx(int p) => new Fx(BigInteger.One << p, BigInteger.Zero);

        /// <summary>atan(1/n) = sum (-1)**k / ((2k+1) n**(2k+1)); each term costs 2 units, the tail under one term.</summary>
        private static Fx AtanInv(int n, int p)
        {
            BigInteger nn = (BigInteger)n * n, t = (BigInteger.One << p) / n, s = t;
            int k = 1, terms = 1;
            bool minus = true;
            while (!t.IsZero)
            {
                t /= nn;
                k += 2;
                BigInteger term = t / k;
                s = minus ? s - term : s + term;
                minus = !minus;
                terms++;
            }
            return new Fx(s, 2 * terms + 2);
        }

        /// <summary>atanh(1/n) = sum 1 / ((2k+1) n**(2k+1)); the tail of a series of ratio 1/n**2 is under two terms.</summary>
        private static Fx AtanhInv(int n, int p)
        {
            BigInteger nn = (BigInteger)n * n, t = (BigInteger.One << p) / n, s = t;
            int k = 1, terms = 1;
            while (!t.IsZero)
            {
                t /= nn;
                k += 2;
                s += t / k;
                terms++;
            }
            return new Fx(s, 2 * terms + 4);
        }

        /// <summary>Machin: pi = 16 atan(1/5) - 4 atan(1/239).</summary>
        private static Fx Pi(int p) => Sub(MulInt(AtanInv(5, p), 16), MulInt(AtanInv(239, p), 4));

        /// <summary>ln 2 = 2 atanh(1/3).</summary>
        private static Fx Ln2(int p) => MulInt(AtanhInv(3, p), 2);

        /// <summary>ln 10 = 3 ln 2 + ln 1.25, and ln 1.25 = 2 atanh(1/9).</summary>
        private static Fx Ln10(int p) => Add(MulInt(Ln2(p), 3), MulInt(AtanhInv(9, p), 2));

        /// <summary>
        /// Taylor series of atan for |z| &lt;= 0.42: slope at most 1, so the error is ez plus 3 units a
        /// term (multiply, divide) and the alternating tail, under one term.
        /// </summary>
        private static Fx AtanSeries(Fx z, int p)
        {
            BigInteger z2 = (z.V * z.V) >> p, t = z.V, s = z.V;
            int k = 1, terms = 1;
            bool minus = true;
            while (!t.IsZero)
            {
                t = Shr(t * z2, p);
                k += 2;
                BigInteger term = t / k;
                s = minus ? s - term : s + term;
                minus = !minus;
                terms++;
            }
            return new Fx(s, z.E + 3 * terms + 4);
        }

        /// <summary>atanh for |z| &lt;= 1/3: slope 1/(1-z**2) &lt;= 1.125 (2 is used), tail under two terms.</summary>
        private static Fx AtanhSeries(Fx z, int p)
        {
            BigInteger z2 = (z.V * z.V) >> p, t = z.V, s = z.V;
            int k = 1, terms = 1;
            while (!t.IsZero)
            {
                t = Shr(t * z2, p);
                k += 2;
                s += t / k;
                terms++;
            }
            return new Fx(s, 2 * z.E + 3 * terms + 6);
        }

        /// <summary>exp(r) for |r| &lt;= 0.75: slope e**0.75 &lt; 3, tail under two terms.</summary>
        private static Fx ExpSeries(Fx r, int p)
        {
            BigInteger t = BigInteger.One << p, s = t;
            int n = 0, terms = 1;
            while (!t.IsZero)
            {
                n++;
                t = Shr(t * r.V, p) / n;
                s += t;
                terms++;
            }
            return new Fx(s, 3 * r.E + 3 * terms + 6);
        }

        /// <summary>sin(r) and cos(r) for |r| &lt;= 0.8: slope at most 1, alternating tail under one term.</summary>
        private static void SinCosSeries(Fx r, int p, out Fx sin, out Fx cos)
        {
            BigInteger r2 = (r.V * r.V) >> p;
            BigInteger ts = r.V, ss = ts, tc = BigInteger.One << p, sc = tc;
            int n = 0, terms = 1;
            bool minus = true;
            while (!ts.IsZero || !tc.IsZero)
            {
                n += 2;
                tc = ((tc * r2) >> p) / ((long)(n - 1) * n);
                ts = Shr(ts * r2, p) / ((long)n * (n + 1));
                if (minus) { sc -= tc; ss -= ts; } else { sc += tc; ss += ts; }
                minus = !minus;
                terms++;
            }
            sin = new Fx(ss, r.E + 3 * terms + 4);
            cos = new Fx(sc, r.E + 3 * terms + 4);
        }

        /// <summary>The whole number nearest to a fixed-point value (any nearby whole number is valid for a reduction).</summary>
        private static BigInteger Nearest(BigInteger v, int p) => (v + (BigInteger.One << (p - 1))) >> p;

        /// <summary>
        /// atan(z) for 0 &lt;= z &lt;= about 1.01: above tan(pi/8) = 0.4142 it uses atan z = pi/4 +
        /// atan((z-1)/(z+1)), whose argument is then within -0.42..0.42.
        /// </summary>
        private static Fx AtanUnit(Fx z, int p)
        {
            BigInteger tanPi8 = (BigInteger.One << p) * 4142 / 10000;
            if (z.V <= tanPi8) return AtanSeries(z, p);
            Fx one = OneFx(p);
            Fx w = Div(Sub(z, one), Add(z, one), p);
            Fx pi4 = Pi(p);
            pi4 = new Fx(pi4.V >> 2, (pi4.E >> 2) + 1);
            return Add(pi4, AtanSeries(w, p));
        }

        /// <summary>
        /// atan2(y, x) of two fixed-point values, the angle of the point (x, y) in -pi..pi: the ratio
        /// of the smaller to the larger magnitude, atan of it, then the octant.
        /// </summary>
        private static Fx Atan2Fx(Fx y, Fx x, int p)
        {
            Fx ay = new Fx(BigInteger.Abs(y.V), y.E), ax = new Fx(BigInteger.Abs(x.V), x.E);
            Fx t;
            Fx pi = Pi(p);
            Fx pi2 = new Fx(pi.V >> 1, (pi.E >> 1) + 1);
            if (ay.V <= ax.V) t = AtanUnit(Div(ay, ax, p), p);
            else t = Sub(pi2, AtanUnit(Div(ax, ay, p), p));
            if (x.V.Sign < 0) t = Sub(pi, t);
            return y.V.Sign < 0 ? Neg(t) : t;
        }

        /// <summary>
        /// Round value * 2**(extraScale - P) by 7.2.7 if the two ends of its error bound round to the
        /// same word; otherwise ask for more precision.
        /// </summary>
        private static ulong Resolve(Fx f, int extraScale, int p, bool d, out uint exc)
        {
            BigInteger lo = f.V - f.E, hi = f.V + f.E;
            if (lo.Sign != hi.Sign || lo.IsZero) throw new NeedMorePrecision();
            ulong rl = ND500ExactFloat.RoundExact(lo, extraScale - p, d, out uint el);
            ulong rh = ND500ExactFloat.RoundExact(hi, extraScale - p, d, out uint eh);
            if (rl != rh || el != eh) throw new NeedMorePrecision();
            exc = el;
            return rl;
        }

        /// <summary>Run one attempt at P = 128, 256, ... until the result is settled (see the class remarks).</summary>
        private static ulong Settle(Func<int, ulong> attempt, string name)
        {
            for (int p = FirstPrecision; p <= LastPrecision; p *= 2)
            {
                try
                {
                    return attempt(p);
                }
                catch (NeedMorePrecision)
                {
                }
            }
            throw new InvalidOperationException($"ND500FloatMath {name}: result not settled at {LastPrecision} bits");
        }

        private static ulong SinCosTan(ulong x, int which, bool d, out bool ivo)
        {
            ivo = false;
            ulong pair = d ? x : x << 32;
            if ((pair & Mag) > TrigLimit) { ivo = true; return 0; }
            ND500ExactFloat.DecodeExact(x, d, out bool neg, out BigInteger sig, out int scale);
            if (sig.IsZero && which != 1) return 0;                      // sin 0 = tan 0 = 0
            return Settle(p =>
            {
                Fx xf = Exact(neg, sig, scale, p);
                Fx pi = Pi(p);
                Fx hp = new Fx(pi.V >> 1, (pi.E >> 1) + 1);
                BigInteger k = Nearest(Div(xf, hp, p).V, p);
                Fx r = Sub(xf, MulInt(hp, k));
                SinCosSeries(r, p, out Fx s, out Fx c);
                int q = (int)(((k % 4) + 4) % 4);
                Fx sinx = q == 0 ? s : q == 1 ? c : q == 2 ? Neg(s) : Neg(c);
                Fx cosx = q == 0 ? c : q == 1 ? Neg(s) : q == 2 ? Neg(c) : s;
                Fx v = which == 0 ? sinx : which == 1 ? cosx : Div(sinx, cosx, p);
                return Resolve(v, 0, p, d, out _);
            }, "SIN/COS/TAN");
        }

        private static ulong AsinAcosCore(ulong x, bool acos, bool d, out bool ivo)
        {
            ivo = false;
            ND500ExactFloat.DecodeExact(x, d, out bool neg, out BigInteger sig, out int scale);
            if (sig.IsZero && !acos) return 0;                           // asin 0 = 0
            // |x| compared with 1 exactly: sig * 2**scale against 1.
            int cmp = sig.IsZero ? -1 : scale >= 0 ? 1 : sig.CompareTo(BigInteger.One << -scale);
            if (cmp > 0) { ivo = true; return 0; }                       // 12.6 / 12.8: outside -1..+1, IVO, register 0
            if (cmp == 0 && acos && !neg) return 0;                      // acos 1 = 0
            return Settle(p =>
            {
                Fx xf = Exact(neg, sig, scale, p);
                // 1 - x**2 from the exact operand: (2**(2s') - sig**2) / 2**(2s'), cut-off error 1.
                int s2 = -2 * scale;
                BigInteger num = (BigInteger.One << s2) - sig * sig;
                Fx om = Exact(false, num, -s2, p);
                Fx root = Sqrt(om, p);
                Fx v = acos ? Atan2Fx(root, xf, p) : Atan2Fx(xf, root, p);
                return Resolve(v, 0, p, d, out _);
            }, acos ? "ACOS" : "ASIN");
        }

        private static ulong Atan2Core(ulong y, ulong x, bool d, out bool ivo)
        {
            ivo = false;
            ND500ExactFloat.DecodeExact(y, d, out bool ny, out BigInteger sy, out int ey);
            ND500ExactFloat.DecodeExact(x, d, out bool nx, out BigInteger sx, out int ex);
            if (sy.IsZero && sx.IsZero) { ivo = true; return 0; }        // both zero: invalid operation, as the earlier code did
            if (sy.IsZero && !nx) return 0;                              // atan2(0, x > 0) = 0
            return Settle(p =>
            {
                Fx yf = Exact(ny, sy, ey, p), xf = Exact(nx, sx, ex, p);
                Fx v;
                if (!sy.IsZero && !sx.IsZero)
                {
                    // The ratio straight from the exact operands, so that a huge or tiny operand loses nothing.
                    bool yBig = (sy << Math.Max(0, ey - ex)) > (sx << Math.Max(0, ex - ey));
                    Fx pi = Pi(p);
                    Fx pi2 = new Fx(pi.V >> 1, (pi.E >> 1) + 1);
                    Fx t = yBig ? Sub(pi2, AtanUnit(Ratio(sx, ex, sy, ey, p), p)) : AtanUnit(Ratio(sy, ey, sx, ex, p), p);
                    if (nx) t = Sub(pi, t);
                    v = ny ? Neg(t) : t;
                }
                else
                {
                    v = Atan2Fx(yf, xf, p);
                }
                return Resolve(v, 0, p, d, out _);
            }, "ATAN2");
        }

        private static ulong ExpCore(ulong x, bool d, out bool ivo)
        {
            ivo = false;
            ulong pair = d ? x : x << 32;
            if ((pair & Mag) > ExpLimit[d ? 1 : 0])
            {
                if ((pair & Sign) != 0) return 0;                        // 12.12: below -255 ln 2 the result is 0
                ivo = true;
                return d ? Mag : Mag >> 32;
            }
            ND500ExactFloat.DecodeExact(x, d, out bool neg, out BigInteger sig, out int scale);
            uint exc = 0;
            ulong r = Settle(p =>
            {
                Fx xf = Exact(neg, sig, scale, p);
                Fx ln2 = Ln2(p);
                BigInteger k = Nearest(Div(xf, ln2, p).V, p);
                Fx rr = Sub(xf, MulInt(ln2, k));
                return Resolve(ExpSeries(rr, p), (int)k, p, d, out exc);
            }, "EXP");
            if ((exc & ND500ExactFloat.ExcFo) != 0) { ivo = true; return d ? Mag : Mag >> 32; }
            if ((exc & ND500ExactFloat.ExcFu) != 0) return 0;
            return r;
        }

        private static ulong AlogCore(ulong x, int logBase, bool d, out bool ivo)
        {
            ivo = false;
            ND500ExactFloat.DecodeExact(x, d, out bool neg, out BigInteger sig, out int scale);
            if (sig.IsZero || neg) { ivo = true; return d ? ulong.MaxValue : uint.MaxValue; }   // 12.13-12.15
            int mb1 = d ? 55 : 23;                                       // significant bits, hidden bit included
            long e2 = scale + mb1;                                       // x = m * 2**e2, 0.5 <= m < 1, m = sig / 2**mb1
            if (e2 == 1 && sig == (BigInteger.One << (mb1 - 1))) return 0;   // log 1 = 0
            BigInteger den = BigInteger.One << mb1;
            BigInteger m = sig;
            if (2 * m * m < den * den) { m <<= 1; e2--; }                 // m < sqrt(1/2): use 2m, so m is in sqrt(1/2)..sqrt(2)
            return Settle(p =>
            {
                Fx z = Ratio(BigInteger.Abs(m - den), 0, m + den, 0, p);
                if (m < den) z = Neg(z);
                Fx lnm = MulInt(AtanhSeries(z, p), 2);                   // ln m = 2 atanh((m-1)/(m+1))
                Fx ln = Add(MulInt(Ln2(p), e2), lnm);
                Fx v = logBase == 2 ? Div(ln, Ln2(p), p) : logBase == 10 ? Div(ln, Ln10(p), p) : ln;
                return Resolve(v, 0, p, d, out _);
            }, "ALOG");
        }

        /// <summary>1.0 as raw bits, the second operand that makes ATAN out of ATAN2.</summary>
        public static ulong OneBits(bool isDouble) => isDouble ? ND500ExactFloat.DoubleOne : ND500ExactFloat.SingleOne;

        /// <summary>SIN or COS.</summary>
        public static ulong SinCos(ulong x, bool cos, bool isDouble, out bool ivo) => SinCosTan(x, cos ? 1 : 0, isDouble, out ivo);

        /// <summary>TAN.</summary>
        public static ulong Tan(ulong x, bool isDouble, out bool ivo) => SinCosTan(x, 2, isDouble, out ivo);

        /// <summary>ASIN (12.6) or ACOS (12.8).</summary>
        public static ulong AsinAcos(ulong x, bool acos, bool isDouble, out bool ivo) => AsinAcosCore(x, acos, isDouble, out ivo);

        /// <summary>ATAN2; ATAN (12.10) is Atan2(x, 1.0).</summary>
        public static ulong Atan2(ulong y, ulong x, bool isDouble, out bool ivo) => Atan2Core(y, x, isDouble, out ivo);

        /// <summary>EXP (12.12).</summary>
        public static ulong Exp(ulong x, bool isDouble, out bool ivo) => ExpCore(x, isDouble, out ivo);

        /// <summary>ALOG (12.13), ALOG2 (12.15), ALOG10 (12.14); logBase 0 = e, 2, 10.</summary>
        public static ulong Alog(ulong x, int logBase, bool isDouble, out bool ivo) => AlogCore(x, logBase, isDouble, out ivo);

        // The single precision forms.
        public static uint SinCos(uint x, bool cos, out bool ivo) => (uint)SinCos(x, cos, false, out ivo);
        public static uint Tan(uint x, out bool ivo) => (uint)Tan(x, false, out ivo);
        public static uint AsinAcos(uint x, bool acos, out bool ivo) => (uint)AsinAcos(x, acos, false, out ivo);
        public static uint Atan2(uint y, uint x, out bool ivo) => (uint)Atan2(y, x, false, out ivo);
        public static uint Exp(uint x, out bool ivo) => (uint)Exp(x, false, out ivo);
        public static uint Alog(uint x, int logBase, out bool ivo) => (uint)Alog(x, logBase, false, out ivo);
    }
}
