//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Numerics;
using RetroCore.Common.SoftFloat;

namespace RetroCore.CPU.Intelx86.MathUnit
{
    /// <summary>
    /// The x87 transcendental instructions (FSIN, FCOS, FSINCOS, FPTAN, FPATAN, F2XM1, FYL2X,
    /// FYL2XP1) and the constants of FLDL2T, FLDL2E, FLDPI, FLDLG2 and FLDLN2.
    /// </summary>
    /// <remarks>
    /// <para>What is Intel's and what is ours. Intel documents the operand ranges, the special
    /// values, the condition codes, and that FSIN, FCOS, FSINCOS and FPTAN reduce their operand
    /// with an internal pi of 66 significant bits, leaving an operand of 2^63 or more alone with
    /// C2 = 1. That part is done as described: the reduction below is exact against that 66-bit
    /// pi, so the result near a multiple of pi drifts from the true function the way the real
    /// unit's does.</para>
    /// <para>Intel does NOT publish the algorithm the 486 then runs (its microcode and tables), so
    /// it cannot be run here. These methods compute the function in <see cref="WideFloat"/> (about
    /// 126 good bits) from series, and round once to 64 bits with the rounding control. The answer
    /// is therefore the correctly rounded value in almost every case, where a real 486 can be one
    /// unit in the last place away. Recorded as a known difference: Nuget/BUGS.md, "Intel x87
    /// transcendental instructions do not run Intel's algorithm".</para>
    /// <para>The 66-bit pi value C90FDAA22168C234C (times 2^-66) is the one Intel's description
    /// implies; it is Intel 64 and IA-32 Software Developer's Manual vol. 1 material (section on
    /// transcendental instruction accuracy) as quoted in public write-ups, NOT YET read in a 486
    /// document here.</para>
    /// </remarks>
    internal static class X87Transcendentals
    {
        /// <summary>
        /// The 66 significant bits of the unit's internal pi, as a 68-bit whole number:
        /// pi66 = this times 2^-66.
        /// </summary>
        private static readonly BigInteger Pi66 = BigInteger.Parse("0C90FDAA22168C234C", System.Globalization.NumberStyles.HexNumber);

        /// <summary>
        /// Pi in 128 bits (Machin's formula).
        /// </summary>
        private static readonly WideFloat Pi = ComputePi();

        /// <summary>
        /// The natural logarithm of 2 in 128 bits.
        /// </summary>
        private static readonly WideFloat Ln2 = ComputeLn2();

        /// <summary>
        /// The natural logarithm of 10 in 128 bits: 3 ln 2 + ln 1.25.
        /// </summary>
        private static readonly WideFloat Ln10 = WideFloat.Add(
            WideFloat.Mul(WideFloat.FromInt(3), ComputeLn2()),
            WideFloat.Mul(WideFloat.FromInt(2), AtanhOfInverse(9)));

        /// <summary>
        /// Which result FSIN, FCOS or FSINCOS gives.
        /// </summary>
        internal enum SinCosKind
        {
            /// <summary>
            /// FSIN.
            /// </summary>
            Sin,

            /// <summary>
            /// FCOS.
            /// </summary>
            Cos,

            /// <summary>
            /// FSINCOS.
            /// </summary>
            SinCos,
        }

        /// <summary>
        /// The value of FLDL2T (1), FLDL2E (2), FLDPI (3), FLDLG2 (4) or FLDLN2 (5), rounded
        /// with the rounding control.
        /// </summary>
        /// <param name="which">
        /// 1 to 5, the low bits of the opcode E9 to ED minus E8.
        /// </param>
        /// <param name="mode">
        /// The rounding control.
        /// </param>
        /// <returns>
        /// The constant.
        /// </returns>
        /// <remarks>
        /// The constants are rounded from their exact value with the rounding control, the way
        /// the 387 and later do it (the 8087 and 80287 did not round). OUR READING of the exact
        /// rule; the values for round-to-nearest are pinned by tests against their well-known
        /// bit patterns.
        /// </remarks>
        internal static Float80 Constant(int which, RoundingMode mode)
        {
            WideFloat value;
            switch (which)
            {
                case 1:
                    value = WideFloat.Div(Ln10, Ln2);   // log2(10)
                    break;
                case 2:
                    value = WideFloat.Div(WideFloat.One, Ln2);   // log2(e)
                    break;
                case 3:
                    value = Pi;
                    break;
                case 4:
                    value = WideFloat.Div(Ln2, Ln10);   // log10(2)
                    break;
                default:
                    value = Ln2;
                    break;
            }
            return Round(value, mode, ExceptionFlags.None, out _, out _);
        }

        /// <summary>
        /// FSIN, FCOS and FSINCOS.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="kind">
        /// Which instruction.
        /// </param>
        /// <returns>
        /// The extra clocks for an operand above pi/4 (X87Clocks.ReductionExtra).
        /// </returns>
        internal static int SinCos(X87MathUnit fpu, SinCosKind kind)
        {
            bool pushes = kind == SinCosKind.SinCos;
            if (fpu.IsEmpty(0))
            {
                if (X87Instructions.StackUnderflow(fpu))
                {
                    return 0;
                }
                fpu.WriteStack(0, X87Instructions.Indefinite);
                if (pushes)
                {
                    PushOrOverflow(fpu, X87Instructions.Indefinite);
                }
                return 0;
            }
            if (pushes && !fpu.IsEmpty(7))
            {
                X87Instructions.StackOverflowOnPush(fpu);
                return 0;
            }
            Float80 x = fpu.ReadStack(0);
            if (!PrepareUnary(fpu, x, pushes, allowInfinity: false, out ushort flags))
            {
                return 0;
            }
            if (TooLargeForReduction(fpu, x))
            {
                return 0;
            }
            if (X87Instructions.IsZero(x))
            {
                // sin(+-0) = +-0 and cos(+-0) = 1, both exact.
                Float80 one = new Float80(0x3FFF, 0x8000000000000000UL);
                X87Instructions.Finish(fpu, flags, false, true);
                if (kind == SinCosKind.Cos)
                {
                    fpu.WriteStack(0, one);
                }
                else if (pushes)
                {
                    fpu.WriteStack(0, x);
                    fpu.Top = (fpu.Top - 1) & 7;
                    fpu.WriteStack(0, one);
                }
                ClearC2(fpu);
                return 0;
            }
            WideFloat r = Reduce(x, out int quadrant, out long eighthTurns);
            Series(r, out WideFloat s, out WideFloat c);
            WideFloat sin = SinOfQuadrant(s, c, quadrant);
            WideFloat cos = SinOfQuadrant(s, c, quadrant + 1);
            RoundingMode mode = X87Instructions.RoundingControl(fpu);
            if (kind == SinCosKind.SinCos)
            {
                Float80 sinValue = Round(sin, mode, X87Instructions.UnmaskedRangeExceptions(fpu), out ushort f1, out bool up1);
                Float80 cosValue = Round(cos, mode, X87Instructions.UnmaskedRangeExceptions(fpu), out ushort f2, out bool up2);
                if (!X87Instructions.Finish(fpu, (ushort)(flags | f1 | f2), up1 || up2, true))
                {
                    return 0;
                }
                fpu.WriteStack(0, sinValue);
                fpu.Top = (fpu.Top - 1) & 7;
                fpu.WriteStack(0, cosValue);
            }
            else
            {
                Float80 value = Round(kind == SinCosKind.Sin ? sin : cos, mode, X87Instructions.UnmaskedRangeExceptions(fpu), out ushort f, out bool up);
                if (!X87Instructions.Finish(fpu, (ushort)(flags | f), up, true))
                {
                    return 0;
                }
                fpu.WriteStack(0, value);
            }
            ClearC2(fpu);
            return X87Clocks.ReductionExtra(eighthTurns);
        }

        /// <summary>
        /// FPTAN: ST(0) = tan(ST(0)), then pushes 1.0.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <returns>
        /// The extra clocks for an operand above pi/4 (X87Clocks.ReductionExtra).
        /// </returns>
        internal static int Fptan(X87MathUnit fpu)
        {
            if (fpu.IsEmpty(0))
            {
                if (X87Instructions.StackUnderflow(fpu))
                {
                    return 0;
                }
                fpu.WriteStack(0, X87Instructions.Indefinite);
                PushOrOverflow(fpu, X87Instructions.Indefinite);
                return 0;
            }
            if (!fpu.IsEmpty(7))
            {
                X87Instructions.StackOverflowOnPush(fpu);
                return 0;
            }
            Float80 x = fpu.ReadStack(0);
            if (!PrepareUnary(fpu, x, pushes: true, allowInfinity: false, out ushort flags))
            {
                return 0;
            }
            if (TooLargeForReduction(fpu, x))
            {
                return 0;
            }
            Float80 one = new Float80(0x3FFF, 0x8000000000000000UL);
            if (X87Instructions.IsZero(x))
            {
                X87Instructions.Finish(fpu, flags, false, true);
                fpu.Top = (fpu.Top - 1) & 7;
                fpu.WriteStack(0, one);
                ClearC2(fpu);
                return 0;
            }
            WideFloat r = Reduce(x, out int quadrant, out long eighthTurns);
            Series(r, out WideFloat s, out WideFloat c);
            WideFloat tan = (quadrant & 1) == 0 ? WideFloat.Div(s, c) : WideFloat.Div(c, s).Negate();
            Float80 value = Round(tan, X87Instructions.RoundingControl(fpu), X87Instructions.UnmaskedRangeExceptions(fpu), out ushort f, out bool up);
            if (!X87Instructions.Finish(fpu, (ushort)(flags | f), up, true))
            {
                return 0;
            }
            fpu.WriteStack(0, value);
            fpu.Top = (fpu.Top - 1) & 7;
            fpu.WriteStack(0, one);
            ClearC2(fpu);
            return X87Clocks.ReductionExtra(eighthTurns);
        }

        /// <summary>
        /// FPATAN: ST(1) = arctan(ST(1) / ST(0)) in the quadrant of the pair, then pops.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        internal static void Fpatan(X87MathUnit fpu)
        {
            if (!ReadPair(fpu, out Float80 x, out Float80 y, out ushort flags))
            {
                return;
            }
            bool yNeg = (y.SignExp & 0x8000) != 0;
            bool xNeg = (x.SignExp & 0x8000) != 0;
            RoundingMode mode = X87Instructions.RoundingControl(fpu);
            Float80 result;
            ushort f = 0;
            bool up = false;
            bool yZero = X87Instructions.IsZero(y);
            bool xZero = X87Instructions.IsZero(x);
            bool yInf = X87Instructions.IsInfinity(y);
            bool xInf = X87Instructions.IsInfinity(x);
            if (yZero)
            {
                // +-0 for x positive or +0; +-pi for x negative or -0.
                result = xNeg ? Signed(Round(Pi, mode, ExceptionFlags.None, out f, out up), yNeg) : y;
            }
            else if (yInf)
            {
                WideFloat angle = xInf
                    ? (xNeg ? WideFloat.Mul(Pi, WideFloat.FromInt(3)).Scale(-2) : Pi.Scale(-2))
                    : Pi.Scale(-1);
                result = Signed(Round(angle, mode, X87Instructions.UnmaskedRangeExceptions(fpu), out f, out up), yNeg);
            }
            else if (xZero)
            {
                result = Signed(Round(Pi.Scale(-1), mode, ExceptionFlags.None, out f, out up), yNeg);
            }
            else if (xInf)
            {
                result = xNeg ? Signed(Round(Pi, mode, ExceptionFlags.None, out f, out up), yNeg) : new Float80((ushort)(yNeg ? 0x8000 : 0), 0);
            }
            else
            {
                WideFloat a = WideFloat.FromExtended((ushort)(y.SignExp & 0x7FFF), y.Significand);
                WideFloat b = WideFloat.FromExtended((ushort)(x.SignExp & 0x7FFF), x.Significand);
                WideFloat t;
                if (WideFloat.CompareMagnitude(a, b) <= 0)
                {
                    t = AtanUnit(WideFloat.Div(a, b));
                }
                else
                {
                    t = WideFloat.Sub(Pi.Scale(-1), AtanUnit(WideFloat.Div(b, a)));
                }
                if (xNeg)
                {
                    t = WideFloat.Sub(Pi, t);
                }
                if (yNeg)
                {
                    t = t.Negate();
                }
                result = Round(t, mode, X87Instructions.UnmaskedRangeExceptions(fpu), out f, out up);
            }
            if (!X87Instructions.Finish(fpu, (ushort)(flags | f), up, true))
            {
                return;
            }
            fpu.WriteStack(1, result);
            PopOne(fpu);
        }

        /// <summary>
        /// F2XM1: ST(0) = 2^ST(0) - 1. Intel defines it for -1 to +1; outside that range the
        /// result here is the same formula (Intel leaves it undefined).
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        internal static void F2xm1(X87MathUnit fpu)
        {
            if (!X87Instructions.ReadForUnary(fpu, out Float80 x))
            {
                return;
            }
            if (!PrepareUnary(fpu, x, pushes: false, allowInfinity: true, out ushort flags))
            {
                return;
            }
            bool negative = (x.SignExp & 0x8000) != 0;
            Float80 result;
            ushort f = 0;
            bool up = false;
            if (X87Instructions.IsZero(x))
            {
                result = x;
            }
            else if (X87Instructions.IsInfinity(x))
            {
                result = negative ? new Float80(0xBFFF, 0x8000000000000000UL) : x;
            }
            else
            {
                X87Instructions.NormalizeFinite(x, out int exponent, out _);
                WideFloat value = WideFloat.FromExtended(x.SignExp, x.Significand);
                WideFloat r;
                if (exponent < 0)
                {
                    // |x| < 1: the series for exp(t) - 1 with t = x ln 2.
                    r = ExpMinusOne(WideFloat.Mul(value, Ln2));
                }
                else
                {
                    // Outside Intel's range: split x into a whole part n and a fraction.
                    SoftFloatState chop = default;
                    long n = ExtF80.ToI64(x, RoundingMode.MinMag, false, ref chop);
                    if (n > 20000)
                    {
                        n = 20000;
                    }
                    if (n < -20000)
                    {
                        n = -20000;
                    }
                    WideFloat frac = WideFloat.Sub(value, WideFloat.FromInt(n));
                    WideFloat power = WideFloat.Add(ExpMinusOne(WideFloat.Mul(frac, Ln2)), WideFloat.One).Scale((int)n);
                    r = WideFloat.Sub(power, WideFloat.One);
                }
                result = Round(r, X87Instructions.RoundingControl(fpu), X87Instructions.UnmaskedRangeExceptions(fpu), out f, out up);
            }
            if (!X87Instructions.Finish(fpu, (ushort)(flags | f), up, true))
            {
                return;
            }
            fpu.WriteStack(0, result);
        }

        /// <summary>
        /// FYL2X (ST(1) = ST(1) * log2(ST(0))) and FYL2XP1 (ST(1) = ST(1) * log2(ST(0) + 1)),
        /// then a pop.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="plusOne">
        /// True for FYL2XP1.
        /// </param>
        internal static void Fyl2x(X87MathUnit fpu, bool plusOne)
        {
            if (!ReadPair(fpu, out Float80 x, out Float80 y, out ushort flags))
            {
                return;
            }
            bool yNeg = (y.SignExp & 0x8000) != 0;
            bool xNeg = (x.SignExp & 0x8000) != 0;
            bool xZero = X87Instructions.IsZero(x);
            bool yZero = X87Instructions.IsZero(y);
            bool xInf = X87Instructions.IsInfinity(x);
            bool yInf = X87Instructions.IsInfinity(y);
            Float80 positiveInfinity = new Float80(0x7FFF, 0x8000000000000000UL);
            Float80 negativeInfinity = new Float80(0xFFFF, 0x8000000000000000UL);
            Float80 result;
            ushort f = 0;
            bool up = false;

            if (!plusOne)
            {
                // log2 of a value below zero (other than -0) is invalid.
                if (xNeg && !xZero)
                {
                    StoreInvalid(fpu, flags);
                    return;
                }
                if (xZero)
                {
                    if (yZero)
                    {
                        StoreInvalid(fpu, flags);
                        return;
                    }
                    // log2(0) = -infinity, times y.
                    if (!yInf)
                    {
                        flags |= X87MathUnit.SwZeroDivide;
                    }
                    result = yNeg ? positiveInfinity : negativeInfinity;
                    StoreResult(fpu, flags, false, result);
                    return;
                }
                if (xInf)
                {
                    if (yZero)
                    {
                        StoreInvalid(fpu, flags);
                        return;
                    }
                    StoreResult(fpu, flags, false, yNeg ? negativeInfinity : positiveInfinity);
                    return;
                }
                bool xIsOne = x.SignExp == 0x3FFF && x.Significand == 0x8000000000000000UL;
                if (xIsOne)
                {
                    if (yInf)
                    {
                        StoreInvalid(fpu, flags);
                        return;
                    }
                    StoreResult(fpu, flags, false, new Float80((ushort)(yNeg ? 0x8000 : 0), 0));
                    return;
                }
                WideFloat log2x = Log2(x);
                if (yInf || yZero)
                {
                    bool negative = yNeg != log2x.Negative;
                    result = yInf
                        ? (negative ? negativeInfinity : positiveInfinity)
                        : new Float80((ushort)(negative ? 0x8000 : 0), 0);
                    StoreResult(fpu, flags, false, result);
                    return;
                }
                WideFloat product = WideFloat.Mul(WideFloat.FromExtended(y.SignExp, y.Significand), log2x);
                result = Round(product, X87Instructions.RoundingControl(fpu), X87Instructions.UnmaskedRangeExceptions(fpu), out f, out up);
                StoreResult(fpu, (ushort)(flags | f), up, result);
                return;
            }

            // FYL2XP1.
            if (xInf)
            {
                // Outside Intel's range; log2(1 + x) of +inf is +inf, of -inf invalid.
                if (xNeg || yZero)
                {
                    StoreInvalid(fpu, flags);
                    return;
                }
                StoreResult(fpu, flags, false, yNeg ? negativeInfinity : positiveInfinity);
                return;
            }
            if (xZero)
            {
                if (yInf)
                {
                    StoreInvalid(fpu, flags);
                    return;
                }
                bool negative = yNeg != xNeg;
                StoreResult(fpu, flags, false, new Float80((ushort)(negative ? 0x8000 : 0), 0));
                return;
            }
            WideFloat xw = WideFloat.FromExtended(x.SignExp, x.Significand);
            WideFloat onePlusX = WideFloat.Add(WideFloat.One, xw);
            if (onePlusX.Negative || onePlusX.IsZero)
            {
                // Outside Intel's range (1 + x not above zero): no logarithm.
                StoreInvalid(fpu, flags);
                return;
            }
            // ln(1 + x) = 2 atanh(x / (2 + x)): keeps the relative accuracy for x near 0.
            WideFloat u = WideFloat.Div(xw, WideFloat.Add(WideFloat.FromInt(2), xw));
            WideFloat log2p = WideFloat.Div(WideFloat.Mul(WideFloat.FromInt(2), Atanh(u)), Ln2);
            if (yInf || yZero)
            {
                bool negative = yNeg != log2p.Negative;
                result = yInf ? (negative ? negativeInfinity : positiveInfinity) : new Float80((ushort)(negative ? 0x8000 : 0), 0);
                StoreResult(fpu, flags, false, result);
                return;
            }
            WideFloat p = WideFloat.Mul(WideFloat.FromExtended(y.SignExp, y.Significand), log2p);
            result = Round(p, X87Instructions.RoundingControl(fpu), X87Instructions.UnmaskedRangeExceptions(fpu), out f, out up);
            StoreResult(fpu, (ushort)(flags | f), up, result);
        }

        /// <summary>
        /// Rounds a <see cref="WideFloat"/> to the 80-bit format with a 64-bit significand,
        /// giving the status flags (PE, UE, OE) and the rounding direction.
        /// </summary>
        /// <param name="w">
        /// The value.
        /// </param>
        /// <param name="mode">
        /// The rounding mode.
        /// </param>
        /// <param name="unmasked">
        /// The range exceptions unmasked in the control word
        /// (<see cref="X87Instructions.UnmaskedRangeExceptions"/>): for those the result, which
        /// always goes to a register here, gets the unmasked response, its exponent biased by
        /// 24576 (i486 PRM 1992, sections 16.2.5.1 and 16.2.5.2).
        /// </param>
        /// <param name="flags">
        /// The status flags raised.
        /// </param>
        /// <param name="roundedUp">
        /// True when the magnitude was rounded up.
        /// </param>
        /// <returns>
        /// The rounded value.
        /// </returns>
        internal static Float80 Round(WideFloat w, RoundingMode mode, ExceptionFlags unmasked, out ushort flags, out bool roundedUp)
        {
            flags = 0;
            roundedUp = false;
            ushort sign = w.Negative ? (ushort)0x8000 : (ushort)0;
            if (w.IsZero)
            {
                return new Float80(sign, 0);
            }
            int biased = w.Exponent + 16383;
            ushort wrapFlags = 0;
            if (biased < 1 && (unmasked & ExceptionFlags.Underflow) != 0)
            {
                // Unmasked underflow: signalled on a tiny result, exact or not; the true result
                // times 2^24576 is rounded as a normal value.
                wrapFlags = X87MathUnit.SwUnderflow;
                biased += 0x6000;
                if (biased < 1)
                {
                    flags = (ushort)(X87MathUnit.SwUnderflow | X87MathUnit.SwPrecision);
                    return new Float80(sign, 0);
                }
            }
            int shift = 64 + (biased < 1 ? 1 - biased : 0);
            ulong mantissa;
            bool inexact;
            bool increment;
            if (shift >= 128)
            {
                mantissa = 0;
                inexact = true;
                bool halfOrMore = shift == 128;   // the top bit is the half bit
                bool aboveHalf = halfOrMore && (w.Significand << 1) != UInt128.Zero;
                increment = RoundUp(mode, w.Negative, false, halfOrMore && aboveHalf, halfOrMore && !aboveHalf, inexact);
            }
            else
            {
                mantissa = (ulong)(w.Significand >> shift);
                UInt128 restMask = (UInt128.One << shift) - 1;
                UInt128 rest = w.Significand & restMask;
                UInt128 half = UInt128.One << (shift - 1);
                inexact = rest != UInt128.Zero;
                increment = RoundUp(mode, w.Negative, (mantissa & 1) != 0, rest > half, rest == half, inexact);
            }
            int exponentField = biased < 1 ? 0 : biased;
            if (increment)
            {
                roundedUp = true;
                mantissa++;
                if (mantissa == 0)
                {
                    mantissa = 0x8000000000000000UL;
                    exponentField++;
                }
                else if (exponentField == 0 && (mantissa & 0x8000000000000000UL) != 0)
                {
                    exponentField = 1;   // a denormal rounded up into the smallest normal
                }
            }
            if (exponentField >= 0x7FFF && (unmasked & ExceptionFlags.Overflow) != 0)
            {
                // Unmasked overflow: the true result divided by 2^24576. The significand was
                // rounded at full width above, which the bias does not change.
                exponentField -= 0x6000;
                wrapFlags = X87MathUnit.SwOverflow;
                if (exponentField >= 0x7FFF)
                {
                    flags = X87MathUnit.SwOverflow | X87MathUnit.SwPrecision;
                    roundedUp = true;
                    return new Float80((ushort)(sign | 0x7FFF), 0x8000000000000000UL);
                }
            }
            if (exponentField >= 0x7FFF)
            {
                flags = X87MathUnit.SwOverflow | X87MathUnit.SwPrecision;
                bool toInfinity = mode == RoundingMode.NearEven
                    || (mode == RoundingMode.Max && !w.Negative)
                    || (mode == RoundingMode.Min && w.Negative);
                roundedUp = toInfinity;
                return toInfinity
                    ? new Float80((ushort)(sign | 0x7FFF), 0x8000000000000000UL)
                    : new Float80((ushort)(sign | 0x7FFE), 0xFFFFFFFFFFFFFFFFUL);
            }
            flags |= wrapFlags;
            if (inexact)
            {
                flags |= X87MathUnit.SwPrecision;
                if (exponentField == 0 || (biased < 1))
                {
                    flags |= X87MathUnit.SwUnderflow;
                }
            }
            return new Float80((ushort)(sign | exponentField), mantissa);
        }

        /// <summary>
        /// Decides whether the kept bits are incremented.
        /// </summary>
        /// <param name="mode">
        /// The rounding mode.
        /// </param>
        /// <param name="negative">
        /// The sign of the value.
        /// </param>
        /// <param name="odd">
        /// True when the last kept bit is 1.
        /// </param>
        /// <param name="aboveHalf">
        /// True when the dropped bits are above one half unit.
        /// </param>
        /// <param name="exactlyHalf">
        /// True when the dropped bits are exactly one half unit.
        /// </param>
        /// <param name="inexact">
        /// True when any dropped bit is set.
        /// </param>
        /// <returns>
        /// True to increment.
        /// </returns>
        private static bool RoundUp(RoundingMode mode, bool negative, bool odd, bool aboveHalf, bool exactlyHalf, bool inexact)
        {
            switch (mode)
            {
                case RoundingMode.NearEven:
                    return aboveHalf || (exactlyHalf && odd);
                case RoundingMode.Max:
                    return !negative && inexact;
                case RoundingMode.Min:
                    return negative && inexact;
                default:
                    return false;
            }
        }

        /// <summary>
        /// The checks shared by the one-operand instructions on ST(0): unsupported formats and
        /// NaNs (which give their result directly), infinity (invalid for the trigonometric
        /// ones), and the denormal flag.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="x">
        /// ST(0).
        /// </param>
        /// <param name="pushes">
        /// True when the instruction pushes a second result (FSINCOS, FPTAN), which then gets the
        /// same NaN.
        /// </param>
        /// <param name="allowInfinity">
        /// True when an infinity is a normal operand (F2XM1).
        /// </param>
        /// <param name="flags">
        /// The denormal flag when ST(0) is denormal.
        /// </param>
        /// <returns>
        /// True when the instruction goes on to compute.
        /// </returns>
        private static bool PrepareUnary(X87MathUnit fpu, Float80 x, bool pushes, bool allowInfinity, out ushort flags)
        {
            flags = 0;
            Float80 nanResult;
            if (X87Instructions.IsUnsupported(x) || (!allowInfinity && X87Instructions.IsInfinity(x)))
            {
                if (!X87Instructions.Finish(fpu, X87MathUnit.SwInvalid, false, true))
                {
                    return false;
                }
                nanResult = X87Instructions.Indefinite;
            }
            else if (X87Instructions.IsNaN(x))
            {
                if (X87Instructions.IsSignalingNaN(x) && !X87Instructions.Finish(fpu, X87MathUnit.SwInvalid, false, true))
                {
                    return false;
                }
                nanResult = X87Instructions.Quiet(x);
            }
            else
            {
                if (X87Instructions.IsDenormal(x))
                {
                    flags = X87MathUnit.SwDenormal;
                    if (X87Instructions.IsUnmasked(fpu, flags))
                    {
                        X87Instructions.Finish(fpu, flags, false, true);
                        return false;
                    }
                }
                return true;
            }
            fpu.WriteStack(0, nanResult);
            if (pushes)
            {
                fpu.Top = (fpu.Top - 1) & 7;
                fpu.WriteStack(0, nanResult);
            }
            ClearC2(fpu);
            return false;
        }

        /// <summary>
        /// FSIN, FCOS, FSINCOS and FPTAN leave an operand of magnitude 2^63 or more as it is and
        /// set C2.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="x">
        /// ST(0), finite.
        /// </param>
        /// <returns>
        /// True when the operand is out of range (C2 set, nothing else done).
        /// </returns>
        private static bool TooLargeForReduction(X87MathUnit fpu, Float80 x)
        {
            if ((x.SignExp & 0x7FFF) - 16383 < 63)
            {
                return false;
            }
            fpu.Status |= X87MathUnit.SwC2;
            return true;
        }

        /// <summary>
        /// Reads ST(0) and ST(1) for FPATAN, FYL2X and FYL2XP1, handling empty registers, the
        /// unsupported formats and NaNs (whose result is stored, with the pop, right here).
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="x">
        /// ST(0).
        /// </param>
        /// <param name="y">
        /// ST(1).
        /// </param>
        /// <param name="flags">
        /// The denormal flag when an operand is denormal.
        /// </param>
        /// <returns>
        /// True when the instruction goes on to compute with two numbers.
        /// </returns>
        private static bool ReadPair(X87MathUnit fpu, out Float80 x, out Float80 y, out ushort flags)
        {
            flags = 0;
            x = fpu.ReadStack(0);
            y = fpu.ReadStack(1);
            if (fpu.IsEmpty(0) || fpu.IsEmpty(1))
            {
                if (X87Instructions.StackUnderflow(fpu))
                {
                    return false;
                }
                fpu.WriteStack(1, X87Instructions.Indefinite);
                PopOne(fpu);
                return false;
            }
            if (X87Instructions.IsUnsupported(x) || X87Instructions.IsUnsupported(y))
            {
                StoreInvalid(fpu, 0);
                return false;
            }
            if (X87Instructions.IsNaN(x) || X87Instructions.IsNaN(y))
            {
                SoftFloatState state = default;
                Float80 nan = ExtF80.Add(y, x, ref state);   // the 8086 NaN rule picks between them
                StoreResult(fpu, X87Instructions.ToStatusFlags(state.ExceptionFlags), false, nan);
                return false;
            }
            if (X87Instructions.IsDenormal(x) || X87Instructions.IsDenormal(y))
            {
                flags = X87MathUnit.SwDenormal;
                if (X87Instructions.IsUnmasked(fpu, flags))
                {
                    X87Instructions.Finish(fpu, flags, false, true);
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Stores the indefinite value into ST(1) after an invalid operation (when masked), then
        /// pops.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="flags">
        /// Flags already raised.
        /// </param>
        private static void StoreInvalid(X87MathUnit fpu, ushort flags)
        {
            StoreResult(fpu, (ushort)(flags | X87MathUnit.SwInvalid), false, X87Instructions.Indefinite);
        }

        /// <summary>
        /// Stores a two-operand instruction's result into ST(1) and pops, unless an unmasked
        /// exception stops it.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="flags">
        /// The status flags raised.
        /// </param>
        /// <param name="roundedUp">
        /// The rounding direction.
        /// </param>
        /// <param name="result">
        /// The result.
        /// </param>
        private static void StoreResult(X87MathUnit fpu, ushort flags, bool roundedUp, Float80 result)
        {
            if (!X87Instructions.Finish(fpu, flags, roundedUp, true))
            {
                return;
            }
            fpu.WriteStack(1, result);
            PopOne(fpu);
        }

        /// <summary>
        /// Pops the stack once.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        private static void PopOne(X87MathUnit fpu)
        {
            fpu.Free(0);
            fpu.Top = (fpu.Top + 1) & 7;
        }

        /// <summary>
        /// Pushes a value, or reports a stack overflow.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="value">
        /// The value.
        /// </param>
        private static void PushOrOverflow(X87MathUnit fpu, Float80 value)
        {
            if (!fpu.IsEmpty(7))
            {
                X87Instructions.StackOverflowOnPush(fpu);
                return;
            }
            fpu.Top = (fpu.Top - 1) & 7;
            fpu.WriteStack(0, value);
        }

        /// <summary>
        /// Clears C2 (the operand was in range and the instruction completed).
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        private static void ClearC2(X87MathUnit fpu)
        {
            fpu.Status &= unchecked((ushort)~X87MathUnit.SwC2);
        }

        /// <summary>
        /// Gives a value the sign asked for.
        /// </summary>
        /// <param name="v">
        /// The value.
        /// </param>
        /// <param name="negative">
        /// True for a negative result.
        /// </param>
        /// <returns>
        /// The signed value.
        /// </returns>
        private static Float80 Signed(Float80 v, bool negative)
        {
            return new Float80((ushort)((v.SignExp & 0x7FFF) | (negative ? 0x8000 : 0)), v.Significand);
        }

        /// <summary>
        /// Reduces a finite operand below 2^63 by the unit's 66-bit pi/2, exactly: x = k pi66/2 + r
        /// with k the nearest whole number.
        /// </summary>
        /// <param name="x">
        /// The operand.
        /// </param>
        /// <param name="quadrant">
        /// k mod 4, 0 to 3.
        /// </param>
        /// <param name="eighthTurns">
        /// The whole number of pi/4 in |x|, for the clock count.
        /// </param>
        /// <returns>
        /// The remainder r, |r| at most pi66/4.
        /// </returns>
        private static WideFloat Reduce(Float80 x, out int quadrant, out long eighthTurns)
        {
            X87Instructions.NormalizeFinite(x, out int exponent, out ulong significand);
            bool negative = (x.SignExp & 0x8000) != 0;
            quadrant = 0;
            eighthTurns = 0;
            if (exponent < -1)
            {
                // |x| < 0.5 < pi/4: nothing to reduce.
                return WideFloat.FromExtended(x.SignExp, x.Significand);
            }
            // x = significand * 2^(exponent - 63); pi66/2 = Pi66 * 2^-67. Both as whole numbers of
            // 2^-67: X = significand << (exponent + 4), P = Pi66.
            BigInteger bigX = new BigInteger(significand) << (exponent + 4);
            BigInteger k = (2 * bigX + Pi66) / (2 * Pi66);
            BigInteger r = bigX - k * Pi66;
            // |x| / (pi66/4) = 2X / Pi66, for the clock count (X87Clocks.ReductionExtra).
            BigInteger turns = 2 * bigX / Pi66;
            eighthTurns = turns > long.MaxValue ? long.MaxValue : (long)turns;
            quadrant = (int)(k % 4);
            bool rNegative = r.Sign < 0;
            BigInteger magnitude = BigInteger.Abs(r);
            UInt128 units = (UInt128)(ulong)(magnitude & ulong.MaxValue) | ((UInt128)(ulong)(magnitude >> 64) << 64);
            // r = units * 2^-67: bit 127 of the WideFloat weighs 2^(exponent), so exponent = 127 - 67.
            WideFloat reduced = new WideFloat(rNegative, 127 - 67, units);
            if (negative)
            {
                reduced = reduced.Negate();
                quadrant = (4 - quadrant) & 3;
            }
            return reduced;
        }

        /// <summary>
        /// sin and cos of a reduced argument (|r| at most about pi/4) by their power series.
        /// </summary>
        /// <param name="r">
        /// The argument.
        /// </param>
        /// <param name="sin">
        /// sin(r).
        /// </param>
        /// <param name="cos">
        /// cos(r).
        /// </param>
        private static void Series(WideFloat r, out WideFloat sin, out WideFloat cos)
        {
            WideFloat r2 = WideFloat.Mul(r, r);
            WideFloat term = r;
            WideFloat s = r;
            for (int n = 1; n < 60; n++)
            {
                term = WideFloat.Div(WideFloat.Mul(term, r2), WideFloat.FromInt((2 * n) * (2 * n + 1))).Negate();
                if (term.IsZero || term.Exponent < s.Exponent - 132)
                {
                    break;
                }
                s = WideFloat.Add(s, term);
            }
            term = WideFloat.One;
            WideFloat c = WideFloat.One;
            for (int n = 1; n < 60; n++)
            {
                term = WideFloat.Div(WideFloat.Mul(term, r2), WideFloat.FromInt((2 * n - 1) * (2 * n))).Negate();
                if (term.IsZero || term.Exponent < c.Exponent - 132)
                {
                    break;
                }
                c = WideFloat.Add(c, term);
            }
            sin = s;
            cos = c;
        }

        /// <summary>
        /// sin(x) for x = k pi/2 + r, from sin(r) and cos(r) and k mod 4. cos(x) is this with
        /// k + 1.
        /// </summary>
        /// <param name="s">
        /// sin(r).
        /// </param>
        /// <param name="c">
        /// cos(r).
        /// </param>
        /// <param name="quadrant">
        /// k mod 4 (any whole number; only the low two bits count).
        /// </param>
        /// <returns>
        /// sin(x).
        /// </returns>
        private static WideFloat SinOfQuadrant(WideFloat s, WideFloat c, int quadrant)
        {
            switch (quadrant & 3)
            {
                case 0:
                    return s;
                case 1:
                    return c;
                case 2:
                    return s.Negate();
                default:
                    return c.Negate();
            }
        }

        /// <summary>
        /// arctan(z) for 0 &lt;= z &lt;= 1: two halvings of the angle, then the power series.
        /// </summary>
        /// <param name="z">
        /// The argument.
        /// </param>
        /// <returns>
        /// arctan(z).
        /// </returns>
        private static WideFloat AtanUnit(WideFloat z)
        {
            // arctan(z) = 2 arctan(z / (1 + sqrt(1 + z^2))).
            for (int i = 0; i < 2; i++)
            {
                WideFloat root = WideFloat.Sqrt(WideFloat.Add(WideFloat.One, WideFloat.Mul(z, z)));
                z = WideFloat.Div(z, WideFloat.Add(WideFloat.One, root));
            }
            WideFloat z2 = WideFloat.Mul(z, z);
            WideFloat power = z;
            WideFloat sum = z;
            for (int n = 1; n < 200; n++)
            {
                power = WideFloat.Mul(power, z2).Negate();
                WideFloat term = WideFloat.Div(power, WideFloat.FromInt(2 * n + 1));
                if (term.IsZero || term.Exponent < sum.Exponent - 132)
                {
                    break;
                }
                sum = WideFloat.Add(sum, term);
            }
            return sum.Scale(2);
        }

        /// <summary>
        /// exp(t) - 1 by its power series, which keeps the relative accuracy for t near zero.
        /// </summary>
        /// <param name="t">
        /// The argument, |t| below about 0.7.
        /// </param>
        /// <returns>
        /// exp(t) - 1.
        /// </returns>
        private static WideFloat ExpMinusOne(WideFloat t)
        {
            WideFloat term = t;
            WideFloat sum = t;
            for (int n = 2; n < 200; n++)
            {
                term = WideFloat.Div(WideFloat.Mul(term, t), WideFloat.FromInt(n));
                if (term.IsZero || term.Exponent < sum.Exponent - 132)
                {
                    break;
                }
                sum = WideFloat.Add(sum, term);
            }
            return sum;
        }

        /// <summary>
        /// atanh(u) = u + u^3/3 + u^5/5 + ... for |u| well below 1.
        /// </summary>
        /// <param name="u">
        /// The argument.
        /// </param>
        /// <returns>
        /// atanh(u).
        /// </returns>
        private static WideFloat Atanh(WideFloat u)
        {
            WideFloat u2 = WideFloat.Mul(u, u);
            WideFloat power = u;
            WideFloat sum = u;
            for (int n = 1; n < 400; n++)
            {
                power = WideFloat.Mul(power, u2);
                WideFloat term = WideFloat.Div(power, WideFloat.FromInt(2 * n + 1));
                if (term.IsZero || term.Exponent < sum.Exponent - 132)
                {
                    break;
                }
                sum = WideFloat.Add(sum, term);
            }
            return sum;
        }

        /// <summary>
        /// log2(x) for a finite x above zero.
        /// </summary>
        /// <param name="x">
        /// The value.
        /// </param>
        /// <returns>
        /// log2(x).
        /// </returns>
        private static WideFloat Log2(Float80 x)
        {
            X87Instructions.NormalizeFinite(x, out int exponent, out ulong significand);
            // m = significand / 2^63 in [1, 2); fold it into [sqrt(1/2), sqrt(2)).
            WideFloat m = new WideFloat(false, 0, (UInt128)significand << 64);
            if (significand > 0xB504F333F9DE6484UL)
            {
                m = m.Scale(-1);
                exponent++;
            }
            WideFloat u = WideFloat.Div(WideFloat.Sub(m, WideFloat.One), WideFloat.Add(m, WideFloat.One));
            WideFloat lnM = WideFloat.Mul(WideFloat.FromInt(2), Atanh(u));
            return WideFloat.Add(WideFloat.FromInt(exponent), WideFloat.Div(lnM, Ln2));
        }

        /// <summary>
        /// pi = 16 arctan(1/5) - 4 arctan(1/239) (Machin).
        /// </summary>
        /// <returns>
        /// pi.
        /// </returns>
        private static WideFloat ComputePi()
        {
            return WideFloat.Sub(
                WideFloat.Mul(WideFloat.FromInt(16), AtanOfInverse(5)),
                WideFloat.Mul(WideFloat.FromInt(4), AtanOfInverse(239)));
        }

        /// <summary>
        /// ln 2 = 2 atanh(1/3).
        /// </summary>
        /// <returns>
        /// ln 2.
        /// </returns>
        private static WideFloat ComputeLn2()
        {
            return WideFloat.Mul(WideFloat.FromInt(2), AtanhOfInverse(3));
        }

        /// <summary>
        /// arctan(1/n) by its power series.
        /// </summary>
        /// <param name="n">
        /// The whole number n, 2 or more.
        /// </param>
        /// <returns>
        /// arctan(1/n).
        /// </returns>
        private static WideFloat AtanOfInverse(int n)
        {
            WideFloat x = WideFloat.Div(WideFloat.One, WideFloat.FromInt(n));
            WideFloat x2 = WideFloat.Mul(x, x);
            WideFloat power = x;
            WideFloat sum = x;
            for (int k = 1; k < 400; k++)
            {
                power = WideFloat.Mul(power, x2).Negate();
                WideFloat term = WideFloat.Div(power, WideFloat.FromInt(2 * k + 1));
                if (term.IsZero || term.Exponent < sum.Exponent - 132)
                {
                    break;
                }
                sum = WideFloat.Add(sum, term);
            }
            return sum;
        }

        /// <summary>
        /// atanh(1/n) by its power series.
        /// </summary>
        /// <param name="n">
        /// The whole number n, 2 or more.
        /// </param>
        /// <returns>
        /// atanh(1/n).
        /// </returns>
        private static WideFloat AtanhOfInverse(int n)
        {
            return Atanh(WideFloat.Div(WideFloat.One, WideFloat.FromInt(n)));
        }
    }
}
